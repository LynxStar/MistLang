using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    /// <summary>
    /// Whether the method's body puts absence into an optional of one of its own type parameters. C# spells such an
    /// optional as the parameter itself, so no value of it is absent unless a constraint settles how it is stored.
    /// </summary>
    private static bool ProducesAbsenceOfItsParameter(Method method)
    {
        if(method.Body is not { } body || !method.TypeParametersList.Exists(HasNoAbsentValue))
        {
            return false;
        }

        var nodes = BodyWalker.DescendantsAndSelf(body).ToList();
        var absences = nodes.OfType<Expression>().Where(expression => CanProduceAbsence(expression)
            && OptionalUnion.InnerType(BodyEmitter.Unaliased(expression.Type)) is TypeParameter parameter
            && method.TypeParametersList.Contains(parameter)
            && HasNoAbsentValue(parameter));
        return absences.Except(nodes.Select(Discarded)).Any();
    }

    private static bool CanProduceAbsence(Expression expression)
    {
        return expression is VoidLiteralExpression { Reading: VoidReading.Absence }
            or DefaultExpression
            or AsExpression
            or MemberAccessExpression { IsConditional: true }
            or InvocationExpression { Receiver: MemberAccessExpression { IsConditional: true } };
    }

    private static Expression? Discarded(object node)
    {
        return node switch
        {
            ExpressionStatement statement => statement.Expression,
            ForStatement loop => loop.Iterator,
            InvocationExpression call => call.Receiver,
            LambdaExpression { Type: FunctionType function } lambda when OptionalUnion.IsVoid(function.ReturnType) => lambda.Result,
            _ => null,
        };
    }

    private static bool HasNoAbsentValue(TypeParameter parameter)
    {
        return !HasKindConstraint(parameter) && !TypeNameEmitter.IsHeldByReference(parameter);
    }
}