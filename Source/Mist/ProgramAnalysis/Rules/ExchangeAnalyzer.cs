using Mist.ProgramAnalysis.Content;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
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
        IReadOnlySet<AssignmentExpression>? selfTakes = null;
        foreach(var node in context.Nodes)
        {
            var located = true;
            foreach(var (operand, action, symbol) in ExchangeDecision.Operands(node))
            {
                located &= Judge(context, operand, action, symbol, node is ReplaceExpression { IsTake: false }
                    ? ExchangeDecision.NotReplaceable(operand) : ExchangeDecision.NotAnOperand(operand, ExchangeDecision.IsByReference(node)));
            }

            switch(node)
            {
                case SwapExpression swap:
                    if(located && OwnedTypes.IsOwnedValue(swap.Left.Type, context.Model.Clones) && Overlaps(swap.Left, swap.Right))
                    {
                        context.Report(
                            ProgramAnalysisDiagnostics.ExchangeOperandHoldsTheOther, swap.Node, [swap.Left, swap.Right], new EnumValue("swap"),
                            new NameValue(Spelled(swap.Left)), new NameValue(Spelled(swap.Right)));
                    }

                    break;

                case AssignmentExpression assignment when SourceWrite.TakeOf(assignment) is { } take:
                    if(!located || ExchangeDecision.NotAnOperand(take.Slot) is not null)
                    {
                        break;
                    }

                    if(ExchangeDecision.SameLocation(assignment.Target, take.Slot) || (selfTakes ??= PlaceBindings.SelfTakes(context)).Contains(assignment))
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