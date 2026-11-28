using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Which operands an exchange operator may name (ownership-v3 Requirement 8.2 to 8.4), and for an owned value that each
/// location it takes from or writes is an Owning_Slot (8.7, through <see cref="OwningSlots"/>) and that neither operand
/// holds the other (<see cref="ExchangeDecision.Holds"/>). A location a readonly rule already refuses is left to it, and so
/// is a location reached through a pattern variable, which lends its value until the pattern rules give it a tier.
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
        var slots = new Slots(context, new ThisTiers(), patterned);
        Expression? referent(LocalVariable local)
        {
            return referents.GetValueOrDefault(local);
        }


        foreach(var node in context.Nodes)
        {
            switch(node)
            {
                case SwapExpression swap:
                    var left = Judge(context, swap.Left, "swap", ":=:");
                    var right = Judge(context, swap.Right, "swap", ":=:");
                    if(left && right && OwnedSlots.IsOwnedValue(swap.Left.Type)
                        && (ExchangeDecision.SameLocation(swap.Left, swap.Right, referent)
                            || ExchangeDecision.Holds(swap.Left, swap.Right, referent) || ExchangeDecision.Holds(swap.Right, swap.Left, referent)))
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
                    else if(OwnedSlots.IsOwnedValue(take.Slot.Type) && ExchangeDecision.Holds(take.Slot, assignment.Target, referent))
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

    private sealed class Slots(AnalysisContext context, ThisTiers tiers, IReadOnlySet<LocalVariable> patterned)
    {
        public void Judge(Expression exchange, Expression location, string operation)
        {
            if(!OwnedSlots.IsOwnedValue(location.Type) || Readonly(exchange, location) || (Root(location) is { } root && patterned.Contains(root)))
            {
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
            return location is LocalReferenceExpression target
                ? PositionDecision.Reassignment(target.Local, context.MemberOf(exchange)) is not null
                : PositionDecision.ReadonlyReference(location) is not null;
        }

        private static LocalVariable? Root(Expression location)
        {
            var current = OwnershipAnalyzer.Unwrapped(location);

            while(current is MemberAccessExpression { Receiver: var receiver })
            {
                current = OwnershipAnalyzer.Unwrapped(receiver);
            }

            return current is LocalReferenceExpression { Local: var local } ? local : null;
        }
    }
}