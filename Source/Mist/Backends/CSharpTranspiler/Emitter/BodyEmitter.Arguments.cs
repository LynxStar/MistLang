using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    internal static void EmitArguments(
        IReadOnlyList<Expression> arguments,
        IReadOnlyList<Parameter>? parameters,
        IReadOnlyList<IMistType>? parameterTypes,
        CSharpWriter writer,
        DiagnosticBag diagnostics,
        Method? callee = null)
    {
        EmitLocalReceiver(callee, HasArguments(arguments, parameters), writer);

        // The call site is FLAT and the parameter is one tuple, which is the whole of what `params`
        // means on the value side. C# has no such convention, so the arguments the pack absorbs are
        // packed here -- the one place that knows both how many there are and where they end.
        var flattened = parameters is null ? null : FlattenedTupleSlot(parameters);
        var count = flattened is null ? arguments.Count : parameters!.Count;
        var next = 0;
        for(var i = 0; i < count; i++)
        {
            Separate(i, writer);
            var parameter = parameters is not null && i < parameters.Count ? parameters[i] : null;
            var target = parameterTypes is not null && i < parameterTypes.Count ? parameterTypes[i] : null;
            if(i == flattened)
            {
                var absorbed = arguments.Count - count + 1;
                EmitPacked(arguments, next, absorbed, target ?? parameter!.Type, writer, diagnostics);
                next += absorbed;
                continue;
            }

            var argument = arguments[next++];
            if(parameter is not null)
            {
                if(LendingOverloads.ByValue(callee, i, argument))
                {
                    AsyncLentLocations.EmitValue(argument, parameter, writer, diagnostics);
                    continue;
                }

                writer.Append(ArgumentKeywords.For(parameter, callee));
            }

            if(argument is SpreadExpression spread && TupleWidth(spread.Operand.Type) is { } width)
            {
                EmitTupleElements(spread.Operand, width, writer, diagnostics);
                continue;
            }

            EmitArgument(argument, parameter, target, writer, diagnostics, callee);
        }
    }

    internal static void EmitArgument(
        Expression argument, Parameter? parameter, IMistType? closedTarget,
        CSharpWriter writer, DiagnosticBag diagnostics, Method? callee)
    {
        if(parameter is not null && AsyncLentLocations.TakesCell(callee, parameter))
        {
            AsyncLentLocations.EmitArgument(argument, callee!, parameter, closedTarget, writer, diagnostics);
            return;
        }

        if(parameter is not null && LendingConvention.HasValueClosing(parameter) && !LendingConvention.ByLocation(parameter, argument.Type))
        {
            EmitTemporaryLocation(argument, writer, diagnostics);
            return;
        }

        if(parameter is not null && (LendingConvention.ByLocation(parameter)
            || LentValues.ReadonlyTemporary(argument, parameter, callee, FlowGraphs.Shared.Clones)))
        {
            EmitLocation(argument, writer, diagnostics);
            return;
        }

        if(EmitLentCopy(argument, parameter, writer, diagnostics))
        {
            return;
        }

        if(parameter is not null && InvariantCulture.Writes(callee, parameter) && InvariantCulture.WritesText(argument.Type))
        {
            writer.Append(InvariantCulture.Written(RenderAt(argument, PostfixPrecedence, diagnostics), argument.Type));
            return;
        }

        if(callee?.Modifiers.IsIntrinsic == true || callee?.Modifiers.IsClrProjected == true)
        {
            EmitCoerced(argument, parameter?.Type, writer, diagnostics, entered: closedTarget);
            return;
        }

        if(EmitUnitResult(argument, parameter, closedTarget, writer, diagnostics))
        {
            return;
        }

        if(parameter is not null
            && OverloadPinning.CastFor(argument, parameter, closedTarget ?? parameter.Type, callee) is { } pinned)
        {
            writer.Append($"(({pinned})");
            if(argument is LambdaExpression)
            {
                writer.Append("(");
            }

            EmitSubExpression(argument, PrefixPrecedence, writer, diagnostics);
            if(argument is LambdaExpression)
            {
                writer.Append(")");
            }

            writer.Append(")");
            return;
        }

        EmitCoerced(argument, closedTarget ?? parameter?.Type, writer, diagnostics);
    }
}