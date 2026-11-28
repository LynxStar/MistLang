using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis;

internal sealed record EarlyHandOff(object At, LocalReferenceExpression Reference, LocalVariable Binding);

/// <summary>
/// Where a binding that owns by its role takes its value ahead of <see cref="PatternBindings.EnterAt"/>: a later conjunct or a
/// guard that writes, exchanges or slot-borrows it, or borrows it where its C# variable is a copy, changes a value only an
/// owner may change (ownership-v3 Requirement 10.3), so the hand-off happens there. A move of it is the holder's own move.
/// </summary>
internal static class PatternHandOffs
{
    public static IReadOnlyList<EarlyHandOff> Early(object root, Func<PatternSite, bool> owns)
    {
        var nodes = BodyWalker.DescendantsAndSelf(root).ToList();
        var sites = PatternBindings.Sites(nodes);
        if(sites.Count == 0)
        {
            return [];
        }

        var parents = OwnershipAnalyzer.Parents(root);
        var owners = new Dictionary<LocalVariable, PatternSite>(ReferenceEqualityComparer.Instance);
        foreach(var site in sites.Where(site => LocalLifetimes.IsHeld(site.Binding.Type) && owns(site) && PatternBindings.EnterAt(site, parents) is not IsPatternExpression))
        {
            _ = owners.TryAdd(site.Binding, site);
        }

        var early = new List<EarlyHandOff>();
        foreach(var node in owners.Count == 0 ? [] : nodes)
        {
            foreach(var (use, action) in Of(node))
            {
                if(OwnershipAnalyzer.Unwrapped(use) is { } leaf && RootOf(leaf) is { } reference && owners.TryGetValue(reference.Local, out var site)
                    && (leaf is LocalReferenceExpression || ThisTiers.IsValue(site.Binding.Type)) && action != OwnershipFlow.Action.Move
                    && PatternBindings.HandsOff(action, site.Binding.Type) && !PatternBindings.Entered(site, use, parents))
                {
                    early.Add(new EarlyHandOff(node, reference, site.Binding));
                }
            }
        }

        return early;
    }

    private static IEnumerable<(Expression Use, OwnershipFlow.Action Action)> Of(object node)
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

    private static LocalReferenceExpression? RootOf(Expression leaf)
    {
        return leaf switch
        {
            LocalReferenceExpression reference => reference,
            MemberAccessExpression { Member: FieldResult, Receiver: var receiver } => RootOf(OwnershipAnalyzer.Unwrapped(receiver)),
            _ => null,
        };
    }
}