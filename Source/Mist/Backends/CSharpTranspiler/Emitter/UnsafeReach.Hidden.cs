using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A protected member <see cref="HiddenSlot"/> finds hidden is reached by accessor. C# refuses it through a cast to the class
/// declaring it, and <c>base</c> would skip an override, which an accessor still dispatches to.
/// </summary>
internal sealed partial class UnsafeReach
{
    [ThreadStatic]
    private static UnsafeReach? hiding;

    private bool hides;

    private static UnsafeReach? Hiding(MemberType type, DiagnosticBag diagnostics)
    {
        return current is null && type is ConcreteType home
            ? new UnsafeReach(home, RespelledGroups.OpenOwner(home), RespelledGroups.OpenOwner(home), "Hidden", diagnostics) { hides = true }
            : null;
    }

    private static UnsafeReach? Reaching(InvocationExpression call)
    {
        return current ?? (hiding is { } reach && call.Method is { } method
            && HiddenSlot.IsProtected(ReceiverOf(call, reach), method, [.. call.Arguments.Select(HiddenSlot.Argument.Of)]) ? reach : null);
    }

    public static bool MayReach(Expression target)
    {
        return Reaching(target) is not null;
    }

    public static bool PassesWitnesses(InvocationExpression call)
    {
        return current is null && Reaching(call) is not null && !MethodEmitter.TakesOnlyDeclared(call.Method!);
    }

    private static UnsafeReach? Reaching(FunctionReferenceExpression group)
    {
        return current ?? (hiding is { } reach && MethodEmitter.TakesOnlyDeclared(group.Method) && HiddenSlot.IsProtected(
            group.Receiver?.Type ?? reach.receiver, group.Method, [.. group.Method.ParametersList.Select(HiddenSlot.Argument.Of)]) ? reach : null);
    }

    private static UnsafeReach? Reaching(Expression target)
    {
        return current ?? (hiding is { } reach && target is IndexExpression index && HiddenSlot.IsProtected(index) ? reach : null);
    }

    private static IMistType? ReceiverOf(InvocationExpression call, UnsafeReach reach)
    {
        return call.Receiver switch
        {
            MethodReferenceExpression => reach.receiver,
            MemberAccessExpression access => access.Receiver.Type,
            _ => null,
        };
    }
}