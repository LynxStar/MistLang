using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Content;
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
                    var (left, right) = SourceWrite.Sides(swap);
                    if(located && OwnedTypes.IsOwnedValue(left.Type, context.Model.Clones) && Overlaps(left, right))
                    {
                        context.Report(
                            ProgramAnalysisDiagnostics.ExchangeOperandHoldsTheOther, swap.Node, [left, right], new EnumValue("swap"),
                            new NameValue(Spelled(left)), new NameValue(Spelled(right)));
                    }

                    break;

                case AssignmentExpression assignment when SourceWrite.Of(assignment) is { Peer: { } source, Target: var destination }:
                    if(!located || ExchangeDecision.NotAnOperand(source) is not null)
                    {
                        break;
                    }

                    if(ExchangeDecision.SameLocation(destination, source) || (selfTakes ??= PlaceBindings.SelfTakes(context)).Contains(assignment))
                    {
                        context.Report(ProgramAnalysisDiagnostics.TakeFromItself, assignment.Node, [destination, source], new NameValue($"'{Spelled(source)}'"));
                    }
                    else if(ExchangeDecision.ReceiverReachedThroughSource(destination, source, context.Model.Clones))
                    {
                        context.Report(
                            ProgramAnalysisDiagnostics.TakeIntoItsSource, assignment.Node, [destination, source],
                            new NameValue(Spelled(source)), new NameValue(Spelled(destination)));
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