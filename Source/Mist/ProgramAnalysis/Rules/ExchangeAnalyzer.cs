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
/// readonly rule already refuses is left to it, and so is a field reached through a pattern variable, which lends its value
/// until the pattern rules give it a tier; the variable's own location holds that lease, so it is no Owning_Slot.
/// </summary>
internal sealed class ExchangeAnalyzer : IProgramAnalyzer
{
    public string Id => "exchange-operators";

    public void Analyze(AnalysisContext context)
    {
        var referents = context.Nodes.OfType<LocalDeclarationStatement>()
            .Where(declaration => declaration.Local is { IsRef: true, Parameter: null } && declaration.Initializer is not null)
            .DistinctBy(declaration => declaration.Local)
            .ToDictionary(declaration => declaration.Local, declaration => declaration.Initializer!);
        var patterned = new HashSet<LocalVariable>(
            context.Nodes.OfType<Pattern>().Where(pattern => pattern is not TypeTestPattern { MovesScrutinee: true }).Select(pattern => pattern.Binding).OfType<LocalVariable>(),
            ReferenceEqualityComparer.Instance);
        var scrutinees = LocalOwnership.Narrowings(context.Nodes).Where(narrowing => patterned.Contains(narrowing.Binding))
            .DistinctBy(narrowing => narrowing.Binding).ToDictionary(narrowing => narrowing.Binding, narrowing => narrowing.Scrutinee);
        Expression? referent(LocalVariable local)
        {
            return referents.GetValueOrDefault(local);
        }

        Expression? holder(LocalVariable local)
        {
            return referents.GetValueOrDefault(local) ?? scrutinees.GetValueOrDefault(local);
        }

        var slots = new Slots(context, new ThisTiers(), patterned, referent);

        foreach(var node in context.Nodes)
        {
            switch(node)
            {
                case SwapExpression swap:
                    var left = Judge(context, swap.Left, "swap", ":=:");
                    var right = Judge(context, swap.Right, "swap", ":=:");
                    if(left && right && OwnedSlots.IsOwnedValue(swap.Left.Type)
                        && (ExchangeDecision.SameLocation(swap.Left, swap.Right, referent)
                            || ExchangeDecision.Holds(swap.Left, swap.Right, holder) || ExchangeDecision.Holds(swap.Right, swap.Left, holder)))
                    {
                        Overlap(context, swap, "swap", swap.Left, swap.Right);
                    }
                    else
                    {
                        slots.Judge(swap, swap.Left, "swap");
                        slots.Judge(swap, swap.Right, "swap");
                    }

                    break;

                case ReplaceExpression replace:
                    if(Judge(context, replace.Slot, replace.IsTake ? "take from" : "replace", replace.IsTake ? ":=" : "=:"))
                    {
                        slots.Judge(replace, replace.Slot, replace.IsTake ? "take from" : "replace");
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
                        slots.Judge(assignment, assignment.Target, "take into");
                    }

                    break;
            }
        }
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

    private sealed class Slots(AnalysisContext context, ThisTiers tiers, IReadOnlySet<LocalVariable> patterned, Func<LocalVariable, Expression?> referent)
    {
        public void Judge(Expression exchange, Expression location, string operation)
        {
            if(!OwnedSlots.IsOwnedValue(location.Type) || Readonly(exchange, location))
            {
                return;
            }

            var spelled = OwnershipFlow.Spelled(location) ?? "the location";

            if(Root(location) is var (local, whole) && patterned.Contains(local))
            {
                if(whole && OwningSlots.Why(new SlotRoot(SlotStart.Local, spelled, RootTier.Borrowed, Copyable: false, [])) is { } lease)
                {
                    context.Report(ProgramAnalysisDiagnostics.NotAnOwningSlot, location.Node, [location], new EnumValue(operation), new NameValue(spelled), new EnumValue(lease));
                }

                return;
            }

            var body = context.RootOf(location);
            var slot = SlotRoot.Of(location, LocalOwnership.For(body ?? location), tiers, context.MemberOf(location), body);

            if(OwningSlots.Why(slot) is { } reason)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.NotAnOwningSlot, location.Node, [location],
                    new EnumValue(operation), new NameValue(slot.Location), new EnumValue(reason));
            }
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