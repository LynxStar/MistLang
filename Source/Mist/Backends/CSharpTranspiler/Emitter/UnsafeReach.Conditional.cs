using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed partial class UnsafeReach
{
    public static bool SelectsResult(Expression expression)
    {
        return current is { } reach && expression switch
        {
            InvocationExpression { Method: { } method, Receiver: MemberAccessExpression { IsConditional: true } access } call
                => !OptionalUnion.IsVoid(method.ReturnType) && !OptionalUnion.IsVoid(call.Type)
                    && !reach.Reaches(method.Modifiers.Accessibility, method.Modifiers.IsStatic, method.DeclaringType, access.Receiver.Type),
            _ => false,
        };
    }
}