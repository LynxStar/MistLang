using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static FunctionReferenceExpression? emittingConstructionGroup;

    internal static bool TracksDelegate(IFunctionType function)
    {
        return CarriesConstruction(function) || function.ParameterTypes.Any(ConstructionLowering.CarriesArgument);
    }

    private static bool CarriesConstruction(IFunctionType function)
    {
        return ReturnsConstruction(TaskResult.Of(function.ReturnType) ?? function.ReturnType)
            || function.ParameterTypes.Any(type => ConstructionLowering.Carries(type) || ConstructionLowering.TracksStackOwner(type));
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
        if(invocation.Method is not null || invocation.Receiver.Type is not IFunctionType function
            || (!TracksDelegate(function) && !ConstructionLowering.TracksReceiverDelegateCalls)
            || invocation.Arguments.Count != function.ParameterTypes.Count
            || invocation.Arguments.Any(argument => argument is SpreadExpression)
            || (ConstructionLowering.WithinQuery && !CarriesConstruction(function) && !invocation.Arguments.Any(ConstructionLowering.StatesAlias)))
        {
            return false;
        }

        if(function.ParameterTypes.Count > 1 && function.ParameterTypes.Any(RefStructs.Is))
        {
            return TryEmitOwnerDispatch(invocation, function, writer, diagnostics, returnsConstruction);
        }

        var runtime = ConstructionLowering.Runtime();
        var existing = OwnerCall(invocation);
        var call = existing ?? TemporaryName();
        using var entered = existing is null ? EnterCall(call, writer) : null;
        var task = TaskResult.Of(function.ReturnType);
        var tracksTask = task is not null && ConstructionLowering.Carries(task);
        var finish = tracksTask ? "Track" : returnsConstruction ? "Result" : null;
        if(finish is not null)
        {
            writer.Append($"{runtime}.{finish}({BeginCall(call)}, ");
        }

        var argumentTypes = function.ParameterTypes.Select(TypeNameEmitter.Emit).ToArray();
        var argumentsType = argumentTypes.Length switch
        {
            0 => "int",
            1 => argumentTypes[0],
            _ => $"({string.Join(", ", argumentTypes)})",
        };
        var result = OptionalUnion.IsVoid(function.ReturnType) ? "" : $", {TypeNameEmitter.Emit(function.ReturnType)}";
        writer.Append($"{runtime}.Invoke<{TypeNameEmitter.Emit(invocation.Receiver.Type)}, {argumentsType}{result}>(");
        writer.Append(finish is null && existing is null ? $"{BeginCall(call)}, " : $"{call}, ");
        EmitExpression(invocation.Receiver, writer, diagnostics);
        writer.Append(", ");

        if(argumentTypes.Length == 0)
        {
            writer.Append("0");
        }
        else
        {
            if(argumentTypes.Length > 1)
            {
                writer.Append(ConstructionLowering.WithinQuery ? $"{TypeNames.Of("System.ValueTuple")}.Create<{string.Join(", ", argumentTypes)}>(" : "(");
            }

            for(var index = 0; index < argumentTypes.Length; index++)
            {
                if(index > 0)
                {
                    writer.Append(", ");
                }

                var argument = invocation.Arguments[index];
                var parameter = function.ParameterTypes[index];
                EmitDelegateArgument(argument, parameter, call, index, writer, diagnostics);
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
        writer.Append($", static (target, args) => target({forwarded})");
        writer.Append(finish is null ? ")" : "))");
        return true;
    }
    private static void EmitDelegateArgument(
        Expression argument, IMistType parameter, string call, int index, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        EmitArgumentHandoff(argument, parameter, "", () =>
        {
            if(ConstructionLowering.PassesAliases(parameter))
            {
                writer.Append($"{call}.Argument({index}, ");
                EmitClrArgument(argument, parameter, writer, diagnostics);
                writer.Append(")");
            }
            else if(ConstructionLowering.TracksStackOwner(TypeNameEmitter.Closed(parameter)))
            {
                EmitOwnerValue("ArgumentOwner", argument, parameter, $", {call}, {index}", writer, diagnostics);
            }
            else if(ConstructionLowering.Carries(parameter) || ConstructionLowering.StatesAlias(argument))
            {
                writer.Append($"{call}.Argument({index}, ");
                EmitConstructionValue(argument, parameter, writer, diagnostics);
                writer.Append(")");
            }
            else
            {
                EmitEntering(argument, parameter, writer, diagnostics);
            }
        }, writer);
    }
}