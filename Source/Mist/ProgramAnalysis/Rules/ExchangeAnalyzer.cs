using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class ExchangeAnalyzer : IProgramAnalyzer
{
    public string Id => "exchange-operators";

    public void Analyze(AnalysisContext context)
    {
        var referents = context.Nodes.OfType<LocalDeclarationStatement>()
            .Where(declaration => declaration.Local is { IsRef: true, Parameter: null } && declaration.Initializer is not null)
            .DistinctBy(declaration => declaration.Local)
            .ToDictionary(declaration => declaration.Local, declaration => declaration.Initializer!);

        foreach(var node in context.Nodes)
        {
            switch(node)
            {
                case SwapExpression swap:
                    _ = Judge(context, swap.Left, "swap", ":=:");
                    _ = Judge(context, swap.Right, "swap", ":=:");
                    break;

                case ReplaceExpression replace:
                    _ = Judge(context, replace.Slot, replace.IsTake ? "take from" : "replace", replace.IsTake ? ":=" : "=:");
                    break;

                case AssignmentExpression assignment when Exchanges.TakeOf(assignment) is { } take:
                    if(Judge(context, assignment.Target, "take into", ":=") && ExchangeDecision.NotAnOperand(take.Slot) is null
                        && ExchangeDecision.SameLocation(assignment.Target, take.Slot, local => referents.GetValueOrDefault(local)))
                    {
                        context.Report(ProgramAnalysisDiagnostics.TakeFromItself, assignment.Node, [assignment.Target, take.Slot], new NameValue(Describe(take.Slot)));
                    }

                    break;
            }
        }
    }

    private static bool Judge(AnalysisContext context, Expression operand, string action, string symbol)
    {
        if((ExchangeDecision.NotAnOperand(operand) ?? StorageLocations.NotAssignable(operand, context.MemberOf(operand))) is not { } what)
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
}