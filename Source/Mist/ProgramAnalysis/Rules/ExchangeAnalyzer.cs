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
        return PatternBindings.Sites(context.Nodes).Where(site => site is { Moves: false, Nested: false, Pattern: TypeTestPattern })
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

        foreach(var node in context.Nodes)
        {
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
                        var refused = slots.Judge(swap, swap.Left, "swap");
                        _ = slots.Judge(swap, swap.Right, "swap", refused);
                    }

                    break;

                case ReplaceExpression replace:
                    if(Judge(context, replace.Slot, replace.IsTake ? "take from" : "replace", replace.IsTake ? ":=" : "=:"))
                    {
                        _ = slots.Judge(replace, replace.Slot, replace.IsTake ? "take from" : "replace");
                    }

                    break;

                case AssignmentExpression assignment when Exchanges.TakeOf(assignment) is { } take:
                    if(!Judge(context, assignment.Target, "take into", ":=") || ExchangeDecision.NotAnOperand(take.Slot) is not null)
                    {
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
                        _ = slots.Judge(assignment, assignment.Target, "take into");
                    }

                    break;
            }
        }
    }

    private static Dictionary<LocalVariable, Expression> Referents(AnalysisContext context)
    {
        return context.Nodes.OfType<LocalDeclarationStatement>()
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