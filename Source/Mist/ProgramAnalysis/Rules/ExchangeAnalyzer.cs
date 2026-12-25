using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Judges only what each exchange operand is, through <see cref="ExchangeDecision"/>; a use of the value an operand holds
/// is the ownership check's (ownership-v3 design, "What each requirement becomes").
/// </summary>
internal sealed class ExchangeAnalyzer : IProgramAnalyzer
{
    public string Id => "exchange-operators";

    public void Analyze(AnalysisContext context)
    {
        foreach(var node in context.Nodes)
        {
            switch(node)
            {
                case SwapExpression swap:
                    var left = Judge(context, swap.Left, "swap", ":=:");
                    var right = Judge(context, swap.Right, "swap", ":=:");
                    if(left && right && OwnedTypes.IsOwnedValue(swap.Left.Type, context.Model.Clones) && Overlaps(swap.Left, swap.Right))
                    {
                        context.Report(
                            ProgramAnalysisDiagnostics.ExchangeOperandHoldsTheOther, swap.Node, [swap.Left, swap.Right], new EnumValue("swap"),
                            new NameValue(Spelled(swap.Left)), new NameValue(Spelled(swap.Right)));
                    }

                    break;

                case ReplaceExpression replace:
                    _ = replace.IsTake ? Judge(context, replace.Slot, "take from", ":=")
                        : Judge(context, replace.Slot, "replace", "=:", ExchangeDecision.NotReplaceable(replace.Slot));
                    break;

                case AssignmentExpression assignment when Exchanges.TakeOf(assignment) is { } take:
                    if(!Judge(context, assignment.Target, "take into", ":=") || ExchangeDecision.NotAnOperand(take.Slot) is not null)
                    {
                        break;
                    }

                    if(ExchangeDecision.SameLocation(assignment.Target, take.Slot))
                    {
                        context.Report(ProgramAnalysisDiagnostics.TakeFromItself, assignment.Node, [assignment.Target, take.Slot], new NameValue($"'{Spelled(take.Slot)}'"));
                    }
                    else if(ExchangeDecision.ReceiverReachedThroughSource(assignment.Target, take.Slot, context.Model.Clones))
                    {
                        context.Report(
                            ProgramAnalysisDiagnostics.TakeIntoItsSource, assignment.Node, [assignment.Target, take.Slot],
                            new NameValue(Spelled(take.Slot)), new NameValue(Spelled(assignment.Target)));
                    }

                    break;
            }
        }
    }

    private static bool Overlaps(Expression left, Expression right)
    {
        return ExchangeDecision.SameLocation(left, right) || ExchangeDecision.Holds(left, right) || ExchangeDecision.Holds(right, left);
    }

    private static bool Judge(AnalysisContext context, Expression operand, string action, string symbol)
    {
        return Judge(context, operand, action, symbol, ExchangeDecision.NotAnOperand(operand));
    }

    private static bool Judge(AnalysisContext context, Expression operand, string action, string symbol, string? refused)
    {
        if(refused is not { } what)
        {
            return true;
        }

        context.Refuse(operand, ProgramAnalysisDiagnostics.ExchangeOperandNotALocation, [operand], new EnumValue(action), new NameValue(what), new EnumValue(symbol));
        return false;
    }

    private static string Spelled(Expression operand)
    {
        return operand switch
        {
            ImplicitConversionExpression { Operator: null } conversion => Spelled(conversion.Operand),
            LocalReferenceExpression local => local.Local.Name,
            ThisExpression => "this",
            FieldReferenceExpression field => field.Field.Name,
            BackingFieldReferenceExpression backing => backing.Property.Name,
            TypeReferenceExpression type => type.ReferencedType.Name,
            MemberAccessExpression access => $"{Spelled(access.Receiver)}.{access.MemberName}",
            IndexExpression index => $"{Spelled(index.Receiver)}[]",
            _ => "this location",
        };
    }
}