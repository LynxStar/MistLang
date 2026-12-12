using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static string CaptureArgument(Expression argument, DiagnosticBag diagnostics)
    {
        var source = LocationOperand(argument);
        if(source is LocalReferenceExpression { Local.Parameter: { } parameter } && LocalNames.HasAccessor(parameter))
        {
            return ParameterEmitter.Accessor(parameter);
        }

        if(!RepeatableLocation(source) || (source is LocalReferenceExpression named && !LocalNames.HasCell(named.Local)))
        {
            return "null!";
        }

        foreach(var node in BodyWalker.DescendantsAndSelf(source))
        {
            if(node is LocalReferenceExpression { Local: var local }
                && (local.IsRef || LifetimeLowering.Active.Tiers.IsLoan(local) || RefStructs.Is(local.Type)
                    || (local.Parameter is { } slot && LendingConvention.PassesLocation(slot))))
            {
                return "null!";
            }

            if(node is ThisExpression or FieldReferenceExpression { Field.Modifiers.IsStatic: false } or BackingFieldReferenceExpression
                && EnclosingType is not null && OwnedTypes.IsValue(EnclosingType))
            {
                return "null!";
            }
        }

        return $"() => ref {RenderDirectLocation(source, diagnostics)}";
    }

    private static bool AllValueClosings(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter> parameters)
    {
        for(var i = 0; i < parameters.Count; i++)
        {
            if(LendingConvention.HasValueClosing(parameters[i]) && (i >= arguments.Count || LendingConvention.ByLocation(parameters[i], arguments[i].Type)))
            {
                return false;
            }
        }

        return true;
    }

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
        if(parameters is not null && FlattenedTupleSlot(parameters) is { } flattened)
        {
            EmitFlattened(arguments, parameters, parameterTypes, flattened, writer, diagnostics, callee);
            return;
        }

        List<string>? accessors = null;
        var valueClosing = parameters is not null && MethodEmitter.OffersValueClosing(callee)
            && AllValueClosings(arguments, parameters);
        for(var i = 0; i < arguments.Count; i++)
        {
            if(i > 0)
            {
                writer.Append(", ");
            }

            if(parameters is not null && i < parameters.Count)
            {
                if(ParameterEmitter.TakesAccessor(callee, parameters[i]))
                {
                    accessors ??= [];
                    if(LendingConvention.ByLocation(parameters[i], arguments[i].Type) && ArrayStorage(arguments[i], diagnostics) is { } element)
                    {
                        LifetimeLowering.RequireRuntime();
                        var type = TypeNameEmitter.Emit(arguments[i].Type);
                        writer.Append($"ref ({element.Selection} ? ref {element.Location} : ref MistOwnership.NoMatchingLocation<{type}>())");
                        accessors.Add($"() => ref {element.Location}");
                        continue;
                    }

                    accessors.Add(LendingConvention.ByLocation(parameters[i], arguments[i].Type) ? CaptureArgument(arguments[i], diagnostics) : "null!");
                }

                if(valueClosing && LendingConvention.HasValueClosing(parameters[i]))
                {
                    EmitExpression(arguments[i], writer, diagnostics);
                    continue;
                }

                writer.Append(ArgumentKeywords.For(parameters[i], callee));
            }

            if(arguments[i] is SpreadExpression spread && TupleWidth(spread.Operand.Type) is { } width)
            {
                EmitTupleElements(spread.Operand, width, writer, diagnostics);
                continue;
            }

            EmitArgument(arguments[i],
                parameters is not null && i < parameters.Count ? parameters[i] : null,
                parameterTypes is not null && i < parameterTypes.Count ? parameterTypes[i] : null,
                writer, diagnostics, callee);
        }

        if(accessors is not null)
        {
            writer.Append(", " + string.Join(", ", accessors));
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