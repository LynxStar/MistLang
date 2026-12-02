using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// The exchange operators' shape rule (ownership-v3 design, "What each requirement becomes"): it judges what each
/// operand is, through <see cref="ExchangeDecision"/>, and never a use of the value an operand holds, which is the
/// ownership check's.
/// </summary>
internal sealed class ExchangeAnalyzer : IProgramAnalyzer
{
    public string Id => "exchange-operators";

    public void Analyze(AnalysisContext context)
    {
        var referents = Referents(context.Nodes);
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
                    if(left && right && OwnedTypes.IsOwnedValue(swap.Left.Type, context.Model.Clones) && Overlaps(swap.Left, swap.Right, referent))
                    {
                        Overlap(context, swap, "swap", swap.Left, swap.Right);
                    }

                    break;

                case ReplaceExpression replace:
                    _ = Judge(context, replace.Slot, replace.IsTake ? "take from" : "replace", replace.IsTake ? ":=" : "=:");
                    break;

                case AssignmentExpression assignment when Exchanges.TakeOf(assignment) is { } take:
                    if(!Judge(context, assignment.Target, "take into", ":=") || ExchangeDecision.NotAnOperand(take.Slot) is not null)
                    {
                        break;
                    }

                    if(ExchangeDecision.SameLocation(assignment.Target, take.Slot, referent))
                    {
                        context.Report(ProgramAnalysisDiagnostics.TakeFromItself, assignment.Node, [assignment.Target, take.Slot], new NameValue(Described(take.Slot)));
                    }
                    else if(ExchangeDecision.ReceiverReachedThroughSource(assignment.Target, take.Slot, context.Model.Clones, referent))
                    {
                        Overlap(context, assignment, "take between", assignment.Target, take.Slot);
                    }

                    break;
            }
        }
    }

    private static void Overlap(AnalysisContext context, Expression at, string action, Expression first, Expression second)
    {
        context.Report(
            ProgramAnalysisDiagnostics.ExchangeOperandHoldsTheOther, at.Node, [first, second], new EnumValue(action),
            new NameValue(Spelled(first) ?? "the first operand"), new NameValue(Spelled(second) ?? "the second operand"));
    }

    private static bool Overlaps(Expression left, Expression right, Func<LocalVariable, Expression?> referent)
    {
        return ExchangeDecision.SameLocation(left, right, referent) || ExchangeDecision.Holds(left, right, referent) || ExchangeDecision.Holds(right, left, referent);
    }

    private static Dictionary<LocalVariable, Expression> Referents(IEnumerable<object> nodes)
    {
        return nodes.OfType<LocalDeclarationStatement>()
            .Where(declaration => declaration.Local is { IsRef: true, Parameter: null } && declaration.Initializer is not null)
            .DistinctBy(declaration => declaration.Local)
            .ToDictionary(declaration => declaration.Local, declaration => declaration.Initializer!);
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

    private static string Described(Expression operand)
    {
        return operand switch
        {
            LocalReferenceExpression local => $"'{local.Local.Name}'",
            FieldReferenceExpression field => $"field '{field.Field.Name}'",
            MemberAccessExpression access => $"field '{access.MemberName}'",
            _ => "an element",
        };
    }

    private static string? Spelled(Expression operand)
    {
        return operand switch
        {
            ImplicitConversionExpression { Operator: null } conversion => Spelled(conversion.Operand),
            LocalReferenceExpression local => local.Local.Name,
            ThisExpression => "this",
            FieldReferenceExpression field => field.Field.Name,
            TypeReferenceExpression type => type.ReferencedType.Name,
            MemberAccessExpression access => Spelled(access.Receiver) is { } holder ? $"{holder}.{access.MemberName}" : access.MemberName,
            IndexExpression index => Spelled(index.Receiver) is { } holder ? $"{holder}[]" : null,
            _ => null,
        };
    }
}