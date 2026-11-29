using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Which operands an exchange operator may name (ownership-v3 Requirement 8.2 to 8.4), and for an owned value that each
/// location it takes from or writes is an Owning_Slot (8.7, through <see cref="OwningSlots"/>) and that neither operand
/// holds the other (<see cref="ExchangeDecision.Holds"/>, which reads a pattern variable as the place it binds). A location a
/// readonly rule already refuses is left to it. A pattern variable that could not be given a tier names the place it binds, so
/// a location below it is judged from the root of what it tests.
/// </summary>
internal sealed class ExchangeAnalyzer : IProgramAnalyzer
{
    public string Id => "exchange-operators";

    public static IEnumerable<(Expression At, Expression Target, Expression Holder)> HolderStores(IEnumerable<object> nodes, Func<object, LocalOwnership> locals)
    {
        var referents = Referents(nodes);
        var scrutinees = Scrutinees(nodes);
        Expression? holder(LocalVariable local)
        {
            return referents.GetValueOrDefault(local) ?? scrutinees.GetValueOrDefault(local);
        }

        foreach(var node in nodes)
        {
            var stores = node switch
            {
                AssignmentExpression assignment when Exchanges.TakeOf(assignment) is null && StorageLocations.NotAssignable(assignment.Target) is null => Deconstructions.Pairs(assignment),
                ReplaceExpression { IsTake: false } replace => [(replace.Slot, replace.Value)],
                _ => [],
            };

            foreach(var (target, value) in stores)
            {
                if(target is MemberAccessExpression or FieldReferenceExpression or IndexExpression && ExchangeDecision.HolderStored(target, value, locals(node), holder) is { } held)
                {
                    yield return ((Expression)node, target, held);
                }
            }
        }
    }

    public static IEnumerable<Expression> Overlapping(IReadOnlyList<object> nodes, Func<object, LocalOwnership> locals)
    {
        var referents = Referents(nodes);
        var scrutinees = Scrutinees(nodes);
        Expression? referent(LocalVariable local)
        {
            return referents.GetValueOrDefault(local);
        }

        Expression? holder(LocalVariable local)
        {
            return referents.GetValueOrDefault(local) ?? scrutinees.GetValueOrDefault(local);
        }

        foreach(var node in nodes)
        {
            var overlaps = node switch
            {
                SwapExpression swap => OwnedSlots.IsOwnedValue(swap.Left.Type) && ExchangeDecision.NotAnOperand(swap.Left) is null && ExchangeDecision.NotAnOperand(swap.Right) is null
                    && Overlaps(swap, referent, holder),
                AssignmentExpression assignment when Exchanges.TakeOf(assignment) is { } take => ExchangeDecision.NotAnOperand(assignment.Target) is null && ExchangeDecision.NotAnOperand(take.Slot) is null
                    && (ExchangeDecision.SameLocation(assignment.Target, take.Slot, referent) || (OwnedSlots.IsOwnedValue(take.Slot.Type) && ExchangeDecision.Holds(take.Slot, assignment.Target, holder))),
                _ => false,
            };

            if(overlaps)
            {
                yield return (Expression)node;
            }
        }

        foreach(var store in HolderStores(nodes, locals))
        {
            yield return store.At;
        }
    }

    public static bool Refuses(AnalysisContext context, Expression exchange, Expression location)
    {
        var referents = Referents(context);
        Expression? referent(LocalVariable local)
        {
            return referents.GetValueOrDefault(local);
        }

        if(exchange is SwapExpression swap && OwnedSlots.IsOwnedValue(swap.Left.Type) && ExchangeDecision.NotAnOperand(swap.Left) is null && ExchangeDecision.NotAnOperand(swap.Right) is null)
        {
            var scrutinees = Scrutinees(context);
            Expression? holder(LocalVariable local)
            {
                return referents.GetValueOrDefault(local) ?? scrutinees.GetValueOrDefault(local);
            }

            if(Overlaps(swap, referent, holder))
            {
                return true;
            }
        }

        return new Slots(context, new ThisTiers(), referent).Why(exchange, location) is not null;
    }

    private static Dictionary<LocalVariable, Expression> Scrutinees(AnalysisContext context)
    {
        return Scrutinees(context.Nodes);
    }

    private static Dictionary<LocalVariable, Expression> Scrutinees(IEnumerable<object> nodes)
    {
        return PatternBindings.Sites(nodes).Where(site => site is { Moves: false, Nested: false, Pattern: TypeTestPattern })
            .DistinctBy(site => site.Binding).ToDictionary(site => site.Binding, site => site.Scrutinee);
    }

    private static bool Overlaps(SwapExpression swap, Func<LocalVariable, Expression?> referent, Func<LocalVariable, Expression?> holder)
    {
        return ExchangeDecision.SameLocation(swap.Left, swap.Right, referent) || ExchangeDecision.Holds(swap.Left, swap.Right, holder) || ExchangeDecision.Holds(swap.Right, swap.Left, holder);
    }

    public void Analyze(AnalysisContext context)
    {
        var referents = Referents(context);
        var scrutinees = Scrutinees(context);
        Expression? referent(LocalVariable local)
        {
            return referents.GetValueOrDefault(local);
        }

        Expression? holder(LocalVariable local)
        {
            return referents.GetValueOrDefault(local) ?? scrutinees.GetValueOrDefault(local);
        }

        var slots = new Slots(context, new ThisTiers(), referent);
        var holderStores = new Dictionary<object, (Expression At, Expression Target, Expression Holder)>(ReferenceEqualityComparer.Instance);
        foreach(var store in HolderStores(context.Nodes, node => LocalOwnership.For(context.RootOf(node) ?? node)))
        {
            holderStores[store.At] = store;
        }

        var written = WrittenThroughReadingLease(context);

        foreach(var node in context.Nodes)
        {
            if(holderStores.TryGetValue(node, out var stored))
            {
                Overlap(context, stored.At, node is ReplaceExpression ? "replace between" : "store between", stored.Target, stored.Holder);
                continue;
            }

            switch(node)
            {
                case SwapExpression swap:
                    var left = Judge(context, swap.Left, "swap", ":=:");
                    var right = Judge(context, swap.Right, "swap", ":=:");
                    if(left && right && OwnedSlots.IsOwnedValue(swap.Left.Type) && Overlaps(swap, referent, holder))
                    {
                        Overlap(context, swap, "swap", swap.Left, swap.Right);
                    }
                    else
                    {
                        var refused = left ? slots.Judge(swap, swap.Left, "swap") : null;
                        if(right)
                        {
                            _ = slots.Judge(swap, swap.Right, "swap", refused);
                        }
                    }

                    break;

                case ReplaceExpression replace:
                    if(Judge(context, replace.Slot, replace.IsTake ? "take from" : "replace", replace.IsTake ? ":=" : "=:") && !replace.IsTake && !written.Contains(replace))
                    {
                        _ = slots.Judge(replace, replace.Slot, "replace");
                    }

                    break;

                case AssignmentExpression assignment when Exchanges.TakeOf(assignment) is { } take:
                    var into = Judge(context, assignment.Target, "take into", ":=");
                    var from = ExchangeDecision.NotAnOperand(take.Slot) is null;
                    if(!into || !from)
                    {
                        _ = from ? slots.Judge(take, take.Slot, "take from") : null;
                        break;
                    }

                    if(ExchangeDecision.SameLocation(assignment.Target, take.Slot, referent))
                    {
                        context.Report(ProgramAnalysisDiagnostics.TakeFromItself, assignment.Node, [assignment.Target, take.Slot], new NameValue(Describe(take.Slot)));
                    }
                    else if(OwnedSlots.IsOwnedValue(take.Slot.Type) && ExchangeDecision.Holds(take.Slot, assignment.Target, holder))
                    {
                        Overlap(context, assignment, "take between", assignment.Target, take.Slot);
                    }
                    else
                    {
                        var refused = slots.Judge(assignment, assignment.Target, "take into");
                        _ = slots.Judge(take, take.Slot, "take from", refused);
                    }

                    break;
            }
        }
    }

    /// <summary>
    /// The replaces whose result is stored into a location <see cref="LeaseWriteAnalyzer"/> refuses through a reading lease of
    /// the same root as the replaced slot: the statement is one mistake, reported at its target.
    /// </summary>
    private static HashSet<ReplaceExpression> WrittenThroughReadingLease(AnalysisContext context)
    {
        var found = new HashSet<ReplaceExpression>(ReferenceEqualityComparer.Instance);
        var tiers = new ThisTiers();

        foreach(var assignment in context.Nodes.OfType<AssignmentExpression>())
        {
            if(Exchanges.Unconverted(assignment.Value) is ReplaceExpression { IsTake: false } replace && context.RootOf(assignment) is { } root
                && RootLocal(assignment.Target) is { } target && ReferenceEquals(target, RootLocal(replace.Slot)) && new LeaseWrites(root, tiers).Through(assignment.Target) is not null)
            {
                _ = found.Add(replace);
            }
        }

        return found;
    }

    private static LocalVariable? RootLocal(Expression location)
    {
        var current = OwnershipAnalyzer.Unwrapped(location);
        while(current is MemberAccessExpression { Receiver: var receiver })
        {
            current = OwnershipAnalyzer.Unwrapped(receiver);
        }

        return current is LocalReferenceExpression { Local: var local } ? local : null;
    }

    private static Dictionary<LocalVariable, Expression> Referents(AnalysisContext context)
    {
        return Referents(context.Nodes);
    }

    private static Dictionary<LocalVariable, Expression> Referents(IEnumerable<object> nodes)
    {
        return nodes.OfType<LocalDeclarationStatement>()
            .Where(declaration => declaration.Local is { IsRef: true, Parameter: null } && declaration.Initializer is not null)
            .DistinctBy(declaration => declaration.Local)
            .ToDictionary(declaration => declaration.Local, declaration => declaration.Initializer!);
    }

    private static void Overlap(AnalysisContext context, Expression at, string action, Expression first, Expression second)
    {
        context.Report(
            ProgramAnalysisDiagnostics.ExchangeOperandHoldsTheOther, at.Node, [first, second], new EnumValue(action),
            new NameValue(OwnershipFlow.Spelled(first) ?? "the first operand"), new NameValue(OwnershipFlow.Spelled(second) ?? "the second operand"));
    }

    private static bool Judge(AnalysisContext context, Expression operand, string action, string symbol)
    {
        if(ExchangeDecision.NotAnOperand(operand) is not { } what)
        {
            return true;
        }

        context.Report(ProgramAnalysisDiagnostics.ExchangeOperandNotALocation, operand.Node, [operand], new EnumValue(action), new NameValue(what), new EnumValue(symbol));
        return false;
    }

    private static string Describe(Expression operand)
    {
        return operand switch
        {
            LocalReferenceExpression local => $"'{local.Local.Name}'",
            FieldReferenceExpression field => $"field '{field.Field.Name}'",
            MemberAccessExpression access => $"field '{access.MemberName}'",
            _ => "an element",
        };
    }

    private sealed class Slots(AnalysisContext context, ThisTiers tiers, Func<LocalVariable, Expression?> referent)
    {
        public (LocalVariable Root, string Reason)? Judge(Expression exchange, Expression location, string operation, (LocalVariable Root, string Reason)? reported = null)
        {
            if(Why(exchange, location) is not var (slot, reason))
            {
                return null;
            }

            var refused = Root(location) is var (root, _) ? (root, reason) : ((LocalVariable, string)?)null;
            if(refused is null || refused != reported)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.NotAnOwningSlot, location.Node, [location],
                    new EnumValue(operation), new NameValue(slot.Location), new EnumValue(reason));
            }

            return refused;
        }

        public (SlotRoot Slot, string Reason)? Why(Expression exchange, Expression location)
        {
            if(!OwnedSlots.IsOwnedValue(location.Type) || Readonly(exchange, location))
            {
                return null;
            }

            var body = context.RootOf(location);
            var locals = LocalOwnership.For(body ?? location);
            var slot = SlotRoot.Of(location, locals, tiers, context.MemberOf(location), body);
            if(slot is { Silent: true, Start: SlotStart.Local } && Root(location) is var (local, whole) && locals.PatternOf(local) is { Scrutinee: var tested })
            {
                var lender = SlotRoot.Of(tested, locals, tiers, context.MemberOf(location), body);
                slot = whole
                    ? new SlotRoot(SlotStart.Local, slot.Location, RootTier.Borrowed, Copyable: false, [])
                    : lender with { Location = slot.Location, Steps = [.. lender.Steps, .. slot.Steps] };
            }

            return OwningSlots.Why(slot) is { } reason ? (slot, reason) : null;
        }

        private bool Readonly(Expression exchange, Expression location)
        {
            return location switch
            {
                LocalReferenceExpression target => PositionDecision.Reassignment(target.Local, context.MemberOf(exchange)) is not null,
                MemberAccessExpression { Member: FieldResult, Receiver: var receiver } when ReadonlyParameterReceivers.RootOf(receiver) is not null => true,
                _ => PositionDecision.ReadonlyReference(location) is not null,
            };
        }

        private (LocalVariable Local, bool Whole)? Root(Expression location)
        {
            var current = OwnershipAnalyzer.Unwrapped(location);
            var whole = true;

            while(true)
            {
                switch(current)
                {
                    case MemberAccessExpression { Receiver: var receiver }:
                        current = OwnershipAnalyzer.Unwrapped(receiver);
                        whole = false;
                        continue;
                    case LocalReferenceExpression { Local: { IsRef: true, Parameter: null } alias } when referent(alias) is { } aliased:
                        current = OwnershipAnalyzer.Unwrapped(aliased);
                        continue;
                    case LocalReferenceExpression { Local: var local }:
                        return (local, whole);
                    default:
                        return null;
                }
            }
        }
    }
}