using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static FunctionReferenceExpression? emittingConstructionGroup;

    private static bool TracksDelegate(IFunctionType function)
    {
        return ConstructionLowering.Carries(TaskResult.Of(function.ReturnType) ?? function.ReturnType)
            || function.ParameterTypes.Any(ConstructionLowering.CarriesArgument);
    }

    private static bool RememberConstructionGroup(FunctionReferenceExpression group, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(ReferenceEquals(group, emittingConstructionGroup) || group.Type is not IFunctionType function
            || (!TracksDelegate(function) && !ConstructionLowering.TracksDelegateReceiver(group.Method))
            || (!ConstructionLowering.TracksCall(group.Method) && !ConstructionLowering.TracksAbstractDispatch(group.Method)))
        {
            return false;
        }

        var previous = emittingConstructionGroup;
        emittingConstructionGroup = group;
        try
        {
            var runtime = ConstructionLowering.Runtime();
            var delegateType = TypeNameEmitter.Emit(group.Type);
            var constrained = group.Receiver?.Type is TypeParameter && ConstructionLowering.TracksAbstractReceiver(group.Method);
            if(ConstructionLowering.TracksReceiver(group.Method) || constrained)
            {
                var receiver = group.Receiver ?? new ThisExpression(group.Node, EnclosingType ?? group.Method.DeclaringType!);
                var saved = TemporaryName();
                writer.Append("(");
                EmitConstructionValue(receiver, receiver.Type, writer, diagnostics);
                var remember = constrained
                    ? $"RememberConstrained<{delegateType}, {TypeNameEmitter.Emit(receiver.Type)}>"
                    : $"Remember<{delegateType}>";
                writer.Append($" is var {saved} ? {runtime}.{remember}(");
                using var bound = new BoundCallScope(new() { [receiver] = $"{saved}.Value" });
                var captured = group.Receiver is null ? WithGroupReceiver(group, receiver) : group;
                emittingConstructionGroup = captured;
                EmitDirect(captured, writer, diagnostics);
                writer.Append($", {saved}.Constructed) : default!)");
            }
            else
            {
                writer.Append($"{runtime}.Remember<{delegateType}>(");
                EmitDirect(group, writer, diagnostics);
                writer.Append(")");
            }
        }
        finally
        {
            emittingConstructionGroup = previous;
        }

        return true;
    }

    private static FunctionReferenceExpression WithGroupReceiver(FunctionReferenceExpression group, Expression receiver)
    {
        return new FunctionReferenceExpression(group.Node, receiver, group.Method, group.Type)
        {
            DefaultClosing = group.DefaultClosing,
            ReceiverPath = group.ReceiverPath,
            CatchAdapter = group.CatchAdapter,
            TypeArguments = group.TypeArguments,
            Captures = group.Captures,
            ClosedParameterTypes = group.ClosedParameterTypes,
            ClosedReturnType = group.ClosedReturnType,
            ContextTypes = group.ContextTypes,
        };
    }

    private static bool TryEmitConstructionDelegateCall(
        InvocationExpression invocation, CSharpWriter writer, DiagnosticBag diagnostics, bool returnsConstruction)
    {
        if(invocation.Arguments.Any(argument => argument is SpreadExpression))
        {
            return false;
        }

        if(invocation.Method is { DeclaringType: AbstractType { Assembly.Kind: MistAssemblyKind.Ambient }, Modifiers: { IsStatic: false, IsRef: false } } method
            && invocation.Receiver is MemberAccessExpression { IsConditional: false } access
            && invocation.ParameterTypes is { } closed && invocation.Arguments.Count == closed.Count
            && invocation.Arguments.Any(ConstructionLowering.StatesAlias) && !method.ParametersList.Any(parameter => parameter.Modifier.IsRef))
        {
            EmitDispatchedCall(invocation, access.Receiver, closed, invocation.Type, writer, diagnostics, null, access);
            return true;
        }

        if(invocation.Method is not null || invocation.Receiver.Type is not IFunctionType function
            || (!TracksDelegate(function) && !ConstructionLowering.TracksReceiverDelegateCalls)
            || invocation.Arguments.Count != function.ParameterTypes.Count)
        {
            return false;
        }

        var task = TaskResult.Of(function.ReturnType);
        var tracksTask = task is not null && ConstructionLowering.Carries(task);
        var finish = tracksTask ? "Track" : returnsConstruction ? "Result" : null;
        EmitDispatchedCall(invocation, invocation.Receiver, function.ParameterTypes, function.ReturnType, writer, diagnostics, finish, null);
        return true;
    }

    private static void EmitDispatchedCall(
        InvocationExpression invocation, Expression receiver, IReadOnlyList<IMistType> parameters, IMistType returnType,
        CSharpWriter writer, DiagnosticBag diagnostics, string? finish, MemberAccessExpression? access)
    {
        var runtime = ConstructionLowering.Runtime();
        var call = TemporaryName();
        if(finish is not null)
        {
            writer.Append($"{runtime}.{finish}({runtime}.Begin(out var {call}), ");
        }

        var argumentTypes = parameters.Select(TypeNameEmitter.Emit).ToArray();
        var argumentsType = argumentTypes.Length switch
        {
            0 => "int",
            1 => argumentTypes[0],
            _ => $"({string.Join(", ", argumentTypes)})",
        };
        var result = OptionalUnion.IsVoid(returnType) ? "" : $", {TypeNameEmitter.Emit(returnType)}";
        var dispatch = access is null ? "Invoke" : "Dispatch";
        writer.Append($"{runtime}.{dispatch}<{TypeNameEmitter.Emit(receiver.Type)}, {argumentsType}{result}>(");
        writer.Append(finish is null ? $"{runtime}.Begin(out var {call}), " : $"{call}, ");
        EmitExpression(receiver, writer, diagnostics);
        writer.Append(", ");

        if(argumentTypes.Length == 0)
        {
            writer.Append("0");
        }
        else
        {
            if(argumentTypes.Length > 1)
            {
                writer.Append("(");
            }

            for(var index = 0; index < argumentTypes.Length; index++)
            {
                if(index > 0)
                {
                    writer.Append(", ");
                }

                var parameter = parameters[index];
                if(ConstructionLowering.Carries(parameter) || ConstructionLowering.StatesAlias(invocation.Arguments[index]))
                {
                    writer.Append($"{call}.Argument({index}, ");
                    EmitConstructionValue(invocation.Arguments[index], parameter, writer, diagnostics);
                    writer.Append(")");
                }
                else
                {
                    EmitEntering(invocation.Arguments[index], parameter, writer, diagnostics);
                }
            }

            if(argumentTypes.Length > 1)
            {
                writer.Append(")");
            }
        }

        var forwarded = argumentTypes.Length switch
        {
            0 => "",
            1 => "args",
            _ => string.Join(", ", Enumerable.Range(1, argumentTypes.Length).Select(index => $"args.Item{index}")),
        };
        writer.Append(", static (target, args) => ");
        if(access is null)
        {
            writer.Append("target");
        }
        else
        {
            using var bound = new BoundCallScope(new() { [receiver] = "target" });
            EmitMemberAccess(access, (access.TypeArguments, invocation.Method!.TypeParametersList), writer, diagnostics);
        }

        writer.Append($"({forwarded})");
        writer.Append(finish is null ? ")" : "))");
    }
}