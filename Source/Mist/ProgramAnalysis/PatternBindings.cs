using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal sealed record PatternSite(LocalVariable Binding, Pattern Pattern, Expression Scrutinee, object Test, bool Nested, bool Moves)
{
    public bool ThroughFields { get; init; } = true;

    public bool Payload { get; init; }
}

internal enum PatternRole
{
    Unjudged,
    Copy,
    Member,
    Move,
    Owner,
    Lease,
}

internal sealed record MoveFault(bool Slot, string Kind, Expression? Source = null);

internal sealed record MoveRights(
    IReadOnlySet<Expression> Refused,
    Func<LocalVariable, bool> Owns,
    Func<Expression, bool> Consumable,
    Func<LocalVariable, bool> Lends,
    Func<LocalVariable, bool> IsReceiver);

/// <summary>
/// What a pattern over an owned value binds (ownership-v3 Requirement 10). <see cref="Sites"/> is the one enumeration of
/// pattern variables that inference, lease views and the exchange rules read: a site is <c>Nested</c> under a property,
/// tuple or list subpattern, and <c>ThroughFields</c> where every subpattern above it reads an instance field, so that a
/// write through it reaches the scrutinee. A <c>Payload</c> site is the element a Result inspection hands out, which the
/// Result rules judge. A moving pattern takes a field only in its type's own <c>Drop()</c>, which consumes the whole object
/// (9.2). A lease is capped at borrowed, a struct's too: a change through one reaches only its C# copy, which
/// <see cref="ReceiverSites"/> refuses.
/// </summary>
internal static class PatternBindings
{
    public static IReadOnlyList<PatternSite> Sites(IEnumerable<object> nodes)
    {
        var sites = new List<PatternSite>();

        foreach(var node in nodes)
        {
            switch(node)
            {
                case IsPatternExpression test:
                    Walk(sites, test.Pattern, test.Scrutinee, test, nested: false, fields: true);
                    break;
                case SwitchExpression choice:
                    foreach(var arm in choice.Arms)
                    {
                        Walk(sites, arm.Pattern, choice.Scrutinee, arm, nested: false, fields: true);
                    }

                    break;
            }
        }

        return sites;
    }

    private static void Walk(List<PatternSite> sites, Pattern? pattern, Expression scrutinee, object test, bool nested, bool fields, bool payload = false)
    {
        if(pattern is null)
        {
            return;
        }

        if(pattern.Binding is { } binding)
        {
            sites.Add(new PatternSite(binding, pattern, scrutinee, test, nested, pattern is TypeTestPattern { MovesScrutinee: true } or TuplePattern { MovesScrutinee: true })
            {
                ThroughFields = fields,
                Payload = payload,
            });
        }

        switch(pattern)
        {
            case PropertyPattern property:
                Walk(sites, property.TypeTest, scrutinee, test, nested, fields, payload);
                foreach(var subpattern in property.Subpatterns)
                {
                    Walk(sites, subpattern.Pattern, scrutinee, test, nested: true, fields && subpattern.Member is FieldResult { Field.Modifiers.IsStatic: false });
                }

                break;
            case TuplePattern tuple:
                var inspects = !nested && ResultTransfers.Inspection(scrutinee.Type) is not null;
                for(var index = 0; index < tuple.Elements.Count; index++)
                {
                    Walk(sites, tuple.Elements[index], scrutinee, test, nested: true, fields: false, payload: inspects && index > 0);
                }

                break;
            case ListPattern list:
                foreach(var element in list.Elements)
                {
                    Walk(sites, element.Subpattern, scrutinee, test, nested: true, fields: false);
                }

                break;
            case ConjunctionPattern conjunction:
                foreach(var operand in conjunction.Operands)
                {
                    Walk(sites, operand, scrutinee, test, nested, fields, payload);
                }

                break;
            case DisjunctionPattern disjunction:
                foreach(var operand in disjunction.Operands)
                {
                    Walk(sites, operand, scrutinee, test, nested, fields: false);
                }

                break;
            case NegatedPattern negated:
                Walk(sites, negated.Operand, scrutinee, test, nested, fields: false);
                break;
        }
    }

    public static bool Takes(PatternSite site)
    {
        return site is { Moves: true, Nested: false, Payload: false, Binding.IsFailed: false } && site.Binding.Type is not ErrorType
            && OwnedSlots.IsOwnedValue(site.Binding.Type);
    }

    public static bool OwnedByRole(PatternSite site, Func<LocalVariable, Expression?> referent)
    {
        return site is { Nested: false, Payload: false, Binding.IsFailed: false } && site.Binding.Type is not ErrorType && OwnedSlots.IsOwnedValue(site.Binding.Type)
            && (site.Moves || Temporaries.Of(site.Scrutinee, referent) is { Whole: true, Refused: false });
    }

    public static Dictionary<object, List<LocalVariable>> Entries(object root)
    {
        var entries = new Dictionary<object, List<LocalVariable>>(ReferenceEqualityComparer.Instance);
        var sites = Sites(BodyWalker.DescendantsAndSelf(root).ToList());
        if(sites.Count == 0)
        {
            return entries;
        }

        var parents = OwnershipAnalyzer.Parents(root);
        foreach(var site in sites.Where(site => OwnedByRole(site, static _ => null)))
        {
            var at = EnterAt(site, parents);
            if(!entries.TryGetValue(at, out var bound))
            {
                entries[at] = bound = [];
            }

            bound.Add(site.Binding);
        }

        return entries;
    }

    public static bool HandsOff(OwnershipFlow.Action action, IMistType type)
    {
        return action is OwnershipFlow.Action.Move or OwnershipFlow.Action.Write or OwnershipFlow.Action.Exchange or OwnershipFlow.Action.SlotBorrow
            || (action == OwnershipFlow.Action.Borrow && ThisTiers.IsValue(type) && OwnedSlots.IsOwnedValue(type));
    }

    public static bool Entered(PatternSite site, object use, IReadOnlyDictionary<object, object> parents)
    {
        var region = EnterAt(site, parents) switch
        {
            SwitchArm arm => arm.Result,
            var entered => entered,
        };

        var current = use;
        while(!ReferenceEquals(current, region))
        {
            if(!parents.TryGetValue(current, out var parent))
            {
                return false;
            }

            current = parent;
        }

        return true;
    }

    public static PatternRole Role(PatternSite site, Scrutiny scrutiny, bool declarationRefused, MoveFault? fault = null)
    {
        if(site.Binding.IsFailed || site.Binding.Type is ErrorType || declarationRefused || scrutiny.Refused || site.Payload || fault is not null)
        {
            return PatternRole.Unjudged;
        }

        if(!OwnedSlots.IsOwnedValue(site.Binding.Type))
        {
            return PatternRole.Copy;
        }

        if(site.Nested)
        {
            return PatternRole.Member;
        }

        if(site.Moves)
        {
            return PatternRole.Move;
        }

        return scrutiny.Whole ? PatternRole.Owner : PatternRole.Lease;
    }

    public static bool DeclarationRefused(PatternSite site)
    {
        return DeclarationSites.MovingPattern(site.Pattern) is { } declared && DeclarationTiers.Judge(declared, OwnedSlots.Clones) is not null;
    }

    public static MoveFault? MoveSource(PatternSite site, Scrutiny scrutiny, MoveRights rights)
    {
        if(scrutiny.Whole)
        {
            return null;
        }

        if(OwnershipAnalyzer.Selected(site.Scrutinee).Any(rights.Refused.Contains) || rights.Refused.Contains(OwnershipAnalyzer.Unwrapped(site.Scrutinee)))
        {
            return new MoveFault(Slot: true, "a slot");
        }

        if(scrutiny.Held.Count == 0)
        {
            return null;
        }

        if(scrutiny.Held.Count + scrutiny.Carriers.Count + scrutiny.Neutral.Count > 1)
        {
            return new MoveFault(Slot: false, "a selection, which names one of several values");
        }

        var held = scrutiny.Held[0];
        var kind = OwnershipAnalyzer.Unwrapped(held) switch
        {
            ThisExpression => "the receiver",
            LocalReferenceExpression { Local: var local } when rights.IsReceiver(local) => "the receiver",
            LocalReferenceExpression { Local: var local } when rights.Owns(local) => null,
            LocalReferenceExpression { Local: var local } => Described(local, rights),
            var field when rights.Consumable(field) => null,
            FieldReferenceExpression or MemberAccessExpression { Member: FieldResult } => "a field reached through a lease",
            _ => "a value this body does not own",
        };

        return kind is null ? null : new MoveFault(Slot: false, kind, held);
    }

    private static string Described(LocalVariable local, MoveRights rights)
    {
        return local switch
        {
            { IsContextBound: true } => "a context binding",
            { Parameter.Modifier: { IsRef: true, IsReadonly: true } } or { IsRef: true, IsReadonly: true } => $"a readonly ref {Kind(local)}",
            { Ownership: OwnershipKind.Borrowed } => $"a borrowed {Kind(local)}",
            { Ownership: OwnershipKind.Frozen } => $"a frozen {Kind(local)}",
            _ when rights.Lends(local) => "a pattern variable, which lends its value",
            _ => $"a {Kind(local)} it does not own",
        };
    }

    private static string Kind(LocalVariable local)
    {
        return local.Parameter is null ? "local" : "parameter";
    }

    public static ThisTier? Reach(Scrutiny scrutiny, LocalOwnership locals, ThisTiers tiers)
    {
        var reached = ThisTier.Owned;
        if(scrutiny.Held.Count == 0)
        {
            return scrutiny.Carriers.Count == 0 ? ThisTier.None : ThisTier.Owned;
        }

        foreach(var leaf in scrutiny.Held)
        {
            if(RootOf(leaf) is { } root && !locals.IsReceiver(root) && RootTiers.Of(root, locals, tiers) is null)
            {
                return null;
            }

            var tier = locals.Source(leaf);
            reached = tier < reached ? tier : reached;
        }

        return reached;
    }

    public static ThisTier Cap(ThisTier reach)
    {
        return reach > ThisTier.Borrowed ? ThisTier.Borrowed : reach;
    }

    public static object? Guarded(PatternSite site, IReadOnlyDictionary<object, object> parents)
    {
        if(site.Test is SwitchArm arm)
        {
            return arm;
        }

        var current = site.Test;
        while(parents.TryGetValue(current, out var parent))
        {
            switch(parent)
            {
                case ImplicitConversionExpression { Operator: null } or CastExpression { Operator: null }:
                case BinaryExpression { OperatorKind: BinaryOperatorKind.LogicalAnd, Operator: null }:
                    current = parent;
                    continue;
                case IfStatement branch when ReferenceEquals(branch.Condition, current):
                    return branch.ThenBranch;
                case WhileStatement loop when ReferenceEquals(loop.Condition, current):
                    return loop.Body;
                case ForStatement loop when ReferenceEquals(loop.Condition, current):
                    return loop.Body;
                case SwitchArm guarded when ReferenceEquals(guarded.Guard, current):
                    return guarded;
                default:
                    return null;
            }
        }

        return null;
    }

    public static object ScopeEnd(PatternSite site, IReadOnlyDictionary<object, object> parents)
    {
        if(site.Test is SwitchArm arm)
        {
            return arm;
        }

        var current = site.Test;
        while(parents.TryGetValue(current, out var parent))
        {
            switch(parent)
            {
                case IfStatement branch when ReferenceEquals(branch.Condition, current):
                    return branch.Condition;
                case WhileStatement loop when ReferenceEquals(loop.Condition, current):
                    return loop.Condition;
                case ForStatement loop when ReferenceEquals(loop.Condition, current) || ReferenceEquals(loop.Iterator, current):
                    return (object?)loop.Condition ?? loop.Iterator!;
                case SwitchArm enclosing:
                    return enclosing;
                case LambdaExpression { Result: { } result } when ReferenceEquals(result, current):
                    return result;
                case Block block:
                    return block;
            }

            current = parent;
        }

        return current;
    }

    public static Dictionary<LocalVariable, object> Homes(object root)
    {
        var homes = new Dictionary<LocalVariable, object>(ReferenceEqualityComparer.Instance);
        var nodes = BodyWalker.DescendantsAndSelf(root).ToList();
        var sites = Sites(nodes);
        if(sites.Count != 0)
        {
            var parents = OwnershipAnalyzer.Parents(root);
            foreach(var site in sites)
            {
                _ = homes.TryAdd(site.Binding, ScopeEnd(site, parents));
            }
        }

        return homes;
    }

    public static object EnterAt(PatternSite site, IReadOnlyDictionary<object, object> parents)
    {
        return Guarded(site, parents) ?? site.Test;
    }

    private static LocalVariable? RootOf(Expression leaf)
    {
        return OwnershipAnalyzer.Unwrapped(leaf) switch
        {
            LocalReferenceExpression { Local: var local } => local,
            MemberAccessExpression { Member: FieldResult, Receiver: var receiver } => RootOf(receiver),
            _ => null,
        };
    }
}