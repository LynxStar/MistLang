using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Reports what a pattern over an owned value may not bind (ownership-v3 Requirement 10), once per site: an owned member
/// bound apart from its parent (10.4), and a moving pattern over a value the body does not own (10.3). A move out of a slot
/// is <see cref="SlotMoves"/>' through its pattern use, and a site another rule refuses is left to it.
/// </summary>
internal sealed class PatternOwnershipAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        foreach(var root in context.Bodies)
        {
            var nodes = BodyWalker.DescendantsAndSelf(root.Root).ToList();
            var sites = PatternBindings.Sites(nodes);
            if(sites.Count == 0)
            {
                continue;
            }

            var referents = Referents(nodes);
            Expression? referent(LocalVariable local)
            {
                return referents.GetValueOrDefault(local);
            }

            var rights = Rights(context, root, sites);
            foreach(var site in sites)
            {
                var scrutiny = Temporaries.Of(site.Scrutinee, referent);
                switch(PatternBindings.Role(site, scrutiny, PatternBindings.DeclarationRefused(site)))
                {
                    case PatternRole.Member:
                        context.Report(
                            ProgramAnalysisDiagnostics.OwnedMemberBoundByPattern, site.Pattern.Node, [site.Scrutinee],
                            new NameValue(site.Binding.Name), Spelled(site.Scrutinee));
                        break;
                    case PatternRole.Move when PatternBindings.MoveSource(site, scrutiny, rights) is { Slot: false } fault:
                        context.Report(
                            ProgramAnalysisDiagnostics.MovingPatternSourceNotOwner, site.Pattern.Node, [site.Scrutinee],
                            Spelled(fault.Source ?? site.Scrutinee), new EnumValue(fault.Kind));
                        break;
                }
            }

            JudgeEarlyHandOffs(context, root.Root, nodes, sites, referent);
        }
    }

    /// <summary>
    /// A stand-in for what the C# backend cannot yet lower: a variable that owns a tracked value by its role takes it where its
    /// region is entered, so a change to the variable itself before that, or anywhere after a test outside a branch, would have
    /// to be released on an exit where the C# pattern variable is out of scope.
    /// </summary>
    private static void JudgeEarlyHandOffs(AnalysisContext context, object root, IReadOnlyList<object> nodes, IReadOnlyList<PatternSite> sites, Func<LocalVariable, Expression?> referent)
    {
        var owners = new Dictionary<LocalVariable, PatternSite>(ReferenceEqualityComparer.Instance);
        foreach(var site in sites.Where(site => LocalLifetimes.IsHeld(site.Binding.Type) && PatternBindings.OwnedByRole(site, referent)))
        {
            _ = owners.TryAdd(site.Binding, site);
        }

        if(owners.Count == 0)
        {
            return;
        }

        var parents = OwnershipAnalyzer.Parents(root);
        foreach(var node in nodes)
        {
            foreach(var (use, action) in HandOffs(node))
            {
                if(OwnershipAnalyzer.Unwrapped(use) is not { } leaf || RootOf(leaf) is not { } binding || !owners.TryGetValue(binding, out var site)
                    || (leaf is not LocalReferenceExpression && !ThisTiers.IsValue(binding.Type)) || !PatternBindings.HandsOff(action, binding.Type)
                    || action == OwnershipFlow.Action.Move || PatternBindings.Entered(site, use, parents))
                {
                    continue;
                }

                var reason = new EnumValue("a pattern variable that owns its value takes it only where its branch, loop body or arm is entered");
                context.Report(
                    action is OwnershipFlow.Action.SlotBorrow or OwnershipFlow.Action.Borrow ? ProgramAnalysisDiagnostics.LentLocationUnsupported : ProgramAnalysisDiagnostics.EndingUnsupported,
                    use.Node, [use], new NameValue(binding.Name), reason);
            }
        }
    }

    private static IEnumerable<(Expression Use, OwnershipFlow.Action Action)> HandOffs(object node)
    {
        switch(node)
        {
            case AssignmentExpression assignment:
                yield return (assignment.Target, OwnershipFlow.Action.Write);
                break;
            case CompoundAssignmentExpression compound:
                yield return (compound.Target, OwnershipFlow.Action.Write);
                break;
            case SwapExpression or ReplaceExpression:
                foreach(var written in Exchanges.Written(node))
                {
                    yield return (written, OwnershipFlow.Action.Exchange);
                }

                break;
            default:
                foreach(var (argument, _, taken) in CallArguments.Of(node, OwnedSlots.Clones) ?? [])
                {
                    if(OwnershipFlow.CallAction(argument, taken) is { } action)
                    {
                        yield return (argument, action);
                    }
                }

                break;
        }
    }

    private static LocalVariable? RootOf(Expression leaf)
    {
        return leaf switch
        {
            LocalReferenceExpression { Local: var local } => local,
            MemberAccessExpression { Member: FieldResult, Receiver: var receiver } => RootOf(OwnershipAnalyzer.Unwrapped(receiver)),
            _ => null,
        };
    }

    internal static HashSet<LocalVariable> Moving(AnalysisContext context, SourceRoot root)
    {
        var nodes = BodyWalker.DescendantsAndSelf(root.Root).ToList();
        var sites = PatternBindings.Sites(nodes).Where(site => site.Moves).ToList();
        var moving = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);
        if(sites.Count == 0)
        {
            return moving;
        }

        var referents = Referents(nodes);
        var rights = Rights(context, root, PatternBindings.Sites(nodes));
        foreach(var site in sites)
        {
            var scrutiny = Temporaries.Of(site.Scrutinee, local => referents.GetValueOrDefault(local));
            if(PatternBindings.Role(site, scrutiny, PatternBindings.DeclarationRefused(site), PatternBindings.MoveSource(site, scrutiny, rights)) == PatternRole.Move)
            {
                _ = moving.Add(site.Binding);
            }
        }

        return moving;
    }

    private static Dictionary<LocalVariable, Expression> Referents(IReadOnlyList<object> nodes)
    {
        return nodes.OfType<LocalDeclarationStatement>()
            .Where(declaration => declaration.Local is { IsRef: true, Parameter: null } && declaration.Initializer is not null)
            .DistinctBy(declaration => declaration.Local)
            .ToDictionary(declaration => declaration.Local, declaration => declaration.Initializer!);
    }

    private static MoveRights Rights(AnalysisContext context, SourceRoot root, IReadOnlyList<PatternSite> sites)
    {
        var locals = LocalOwnership.For(root.Root);
        var moving = new HashSet<LocalVariable>(sites.Where(site => site.Moves).Select(site => site.Binding), ReferenceEqualityComparer.Instance);
        var lending = new HashSet<LocalVariable>(sites.Where(site => !site.Moves).Select(site => site.Binding), ReferenceEqualityComparer.Instance);
        var drop = root.Member is Method method && OwnershipAnalyzer.IsOwnDrop(method) && ReferenceEquals(method.Body, root.Root) ? method : null;

        return new MoveRights(
            RefusedLeaves.For(root.Root, context),
            local => !local.IsContextBound && (DeclarationTiers.Honoured(local, context.Model.Clones) == OwnershipKind.Owned || moving.Contains(local)
                || (LocalOwnership.IsCandidate(local, context.Model.Clones) && (locals.Of(local) == ThisTier.Owned || locals.Failed(local)))),
            leaf => drop is not null && SlotMoves.Consumable(leaf, drop),
            lending.Contains,
            locals.IsReceiver);
    }

    private static OptionalValue Spelled(Expression scrutinee)
    {
        return new OptionalValue(SlotKind.Name, OwnershipFlow.Spelled(scrutinee) is { } name ? new NameValue(name) : null);
    }
}