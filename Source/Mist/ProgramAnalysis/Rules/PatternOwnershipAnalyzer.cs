using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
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
            var members = nodes.OfType<PropertySubpattern>().ToDictionary<PropertySubpattern, Pattern, LookupResult>(subpattern => subpattern.Pattern, subpattern => subpattern.Member, ReferenceEqualityComparer.Instance);
            foreach(var site in sites)
            {
                var scrutiny = Temporaries.Of(site.Scrutinee, referent);
                switch(PatternBindings.Role(site, scrutiny, PatternBindings.DeclarationRefused(site)))
                {
                    case PatternRole.Member:
                        context.Report(
                            ProgramAnalysisDiagnostics.OwnedMemberBoundByPattern, site.Pattern.Node, [site.Scrutinee],
                            new NameValue(site.Binding.Name), Spelled(site.Scrutinee), new TextValue(MemberRemedy(site.Scrutinee, members.GetValueOrDefault(site.Pattern))));
                        break;
                    case PatternRole.Move when PatternBindings.MoveSource(site, scrutiny, rights) is { Slot: false } fault:
                        context.Report(
                            ProgramAnalysisDiagnostics.MovingPatternSourceNotOwner, site.Pattern.Node, [site.Scrutinee],
                            Spelled(fault.Source ?? site.Scrutinee), new EnumValue(fault.Kind));
                        break;
                }
            }
        }
    }

    internal static string MemberRemedy(Expression scrutinee, LookupResult? member)
    {
        return member is FieldResult { Field: { Modifiers.IsReadonly: false } field } && Exchangeable(scrutinee)
            ? Defaultability.HasDefault(field.Type)
                ? "Bind the whole value and reach the member through it, or take the member out of its slot with ':=' or '=:'."
                : "Bind the whole value and reach the member through it, or take the member out of its slot with '=:', putting another value in its place."
            : "Bind the whole value and reach the member through it.";
    }

    private static bool Exchangeable(Expression scrutinee)
    {
        var current = OwnershipAnalyzer.Unwrapped(scrutinee);
        while(current is MemberAccessExpression { Member: FieldResult { Field: var field }, Receiver: var holder })
        {
            if(field.Modifiers.IsReadonly)
            {
                return false;
            }

            current = OwnershipAnalyzer.Unwrapped(holder);
        }

        return current switch
        {
            LocalReferenceExpression { Local: var root } => (root.Ownership is OwnershipKind.Owned or OwnershipKind.Borrowed && !root.IsReadonly)
                || root.Parameter is { Modifier: { IsRef: true, IsReadonly: false, Ownership: OwnershipKind.Borrowed } },
            ThisExpression { DeclaredTier: var tier } => tier is null or ThisTier.Owned or ThisTier.Borrowed,
            _ => false,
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