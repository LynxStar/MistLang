using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal static class AnonymousTypeArguments
{
    public static bool HasNoName(IMistType argument)
    {
        return argument is AnonymousType
            || (argument is SpreadType spread && HasNoName(spread.Operand))
            || ClosedContainment.Children(argument).Any(HasNoName);
    }

    public static (TypeParameter Parameter, IMistType Argument)? Refused(Expression expression)
    {
        foreach(var closing in ClosedBy(expression))
        {
            if(HasNoName(closing.Argument))
            {
                return closing;
            }
        }

        return null;
    }

    private static IEnumerable<(TypeParameter Parameter, IMistType Argument)> ClosedBy(Expression expression)
    {
        return expression switch
        {
            InvocationExpression { Method: { } method } call => Of(method, StatedBy(call.Receiver)),
            FunctionReferenceExpression reference => Of(reference.Method, reference.TypeArguments),
            ExtensionPropertyAccessExpression { Block: { } block, BlockClosing: { } closing } => Of(block, closing),
            LambdaExpression { IsAsync: true, Type: IFunctionType { ReturnType: var task } } => Of(task),
            AsyncBlockExpression { Type: var task } => Of(task),
            AsyncExpression { IsLift: true, Type: var task } => Of(task),
            _ => [],
        };
    }

    private static IEnumerable<(TypeParameter Parameter, IMistType Argument)> Of(IMistType task)
    {
        return task is ConstructedType { Definition: IHasTypeParameters definition } closing
            ? definition.TypeParametersList.Zip(closing.TypeArguments)
            : [];
    }

    private static IEnumerable<(TypeParameter Parameter, IMistType Argument)> Of(Method method, IReadOnlyList<IMistType> arguments)
    {
        var own = method.TypeParametersList.Zip(arguments);
        return method.ClosedBlock is { } block ? Of(block, method.BlockClosing).Concat(own) : own;
    }

    private static IEnumerable<(TypeParameter Parameter, IMistType Argument)> Of(ExtensionBlock block, TypeSubstitution closing)
    {
        return block.TypeParametersList.Select(parameter => (parameter, closing.Apply(parameter, interner: null)));
    }

    private static IReadOnlyList<IMistType> StatedBy(Expression callee)
    {
        return callee switch
        {
            MethodReferenceExpression reference => reference.TypeArguments,
            MemberAccessExpression access => access.TypeArguments,
            _ => [],
        };
    }
}