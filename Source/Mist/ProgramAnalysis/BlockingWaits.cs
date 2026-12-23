using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Where a wait blocks its thread instead of awaiting: the signature that encloses it is fixed as synchronous.
/// </summary>
internal static class BlockingWaits
{
    public static bool InMember(object? member)
    {
        return member is Method { DeclaringType: AbstractType, Modifiers.IsAsync: false };
    }

    public static bool Within(object node, bool enclosing)
    {
        return node switch
        {
            LambdaExpression lambda => TaskResult.Of(lambda.Type is IFunctionType function ? function.ReturnType : lambda.Result?.Type ?? lambda.Type) is null,
            LocalFunctionStatement or AsyncExpression { IsLift: true } => false,
            _ => enclosing,
        };
    }
}