using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class UnitHoisting
{
    private static int ArgumentCloneBoundary(Expression expression, List<Operand> operands)
    {
        return expression switch
        {
            InvocationExpression call when !ClrCatch.Is(call.Method)
                => ArgumentCloneBoundary(operands, operands.Count - call.Arguments.Count, operands.Count),
            NewExpression creation => ArgumentCloneBoundary(operands, 0, creation.Arguments.Count),
            _ => -1,
        };
    }

    private static int ArgumentCloneBoundary(List<Operand> operands, int first, int end)
    {
        var hasClone = false;
        for(var i = first; i < end; i++)
        {
            var expression = operands[i].Expression;
            if(hasClone && HasOperandEffect(expression))
            {
                return end - 1;
            }

            hasClone |= ArgumentClone(expression) is not null;
        }

        return -1;
    }

    private static CloneExpression? ArgumentClone(Expression expression)
    {
        return expression is CloneExpression clone && Substitution(clone) is null && !CloneDemand.IsSkipped(clone)
            && (clone.CopiesOwnedFields || clone.IsLifted || !IntrinsicCalls.ClonesAsItself(clone.Source.Type))
            ? clone
            : null;
    }

    private static bool HasOperandEffect(Expression expression)
    {
        return Substitution(expression) is null
            && (expression is InvocationExpression or NewExpression or PropertyReferenceExpression or ExtensionPropertyAccessExpression
                or MemberAccessExpression { Member: PropertyResult } or IndexExpression { Indexer: not null }
                or BinaryExpression { Operator: not null } or UnaryExpression { Operator: not null }
                or CastExpression { Operator: not null } or ImplicitConversionExpression { Operator: not null }
                or AssignmentExpression or CompoundAssignmentExpression or ReplaceExpression or SwapExpression
                || Operands(expression).Exists(operand => HasOperandEffect(operand.Expression)));
    }
}