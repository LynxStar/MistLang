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
        if(callee?.SourceDeclaration is not null)
        {
            parameters = AsyncPromotion.Declaration(callee).ParametersList;
        }

        EmitLocalReceiver(callee, HasArguments(arguments, parameters), writer);

        // The call site is FLAT and the parameter is one tuple, which is the whole of what `params`
        // means on the value side. C# has no such convention, so the arguments the pack absorbs are
        // packed here -- the one place that knows both how many there are and where they end.
        var flattened = parameters is null ? null : FlattenedTupleSlot(parameters);
        var collected = Collected(arguments, parameters, parameterTypes);
        if(EmitDeferredOptionalLoans(arguments, parameters, parameterTypes, callee, flattened, collected, writer, diagnostics))
        {
            return;
        }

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

            var index = next++;
            var argument = arguments[index];
            if(parameter is not null)
            {
                writer.Append(ArgumentKeywords.Prefix(parameter, callee));
            }

            if(argument is SpreadExpression spread && TupleWidth(spread.Operand.Type) is { } width)
            {
                EmitTupleElements(spread.Operand, width, writer, diagnostics);
                continue;
            }

            var closedTarget = collected is var (slot, element) && index >= slot ? element : target;
            EmitFilledArgument(arguments, index, parameter, closedTarget, writer, diagnostics, callee);
        }
    }

    /// <summary>
    /// The params collection's slot and element when the call passes its arguments one by one, as the binder decides it
    /// (<see cref="ImplicitConversions.AtParameters"/>), so each enters the element rather than the collection.
    /// </summary>
    internal static (int Slot, IMistType Element)? Collected(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, IReadOnlyList<IMistType>? parameterTypes)
    {
        if(parameters is null || ValuePack.FlattenedSlot(parameters) is not { } flattened || flattened != parameters.Count - 1)
        {
            return null;
        }

        var collection = parameterTypes is not null && flattened < parameterTypes.Count ? parameterTypes[flattened] : parameters[flattened].Type;

        return ParamsCollection.ElementOf(collection) is { } element
            && (arguments.Count != parameters.Count || !ParamsCollection.IsHandedWhole(arguments[flattened].Type))
                ? (flattened, element)
                : null;
    }

    private static void EmitFilledArgument(
        IReadOnlyList<Expression> arguments, int index, Parameter? parameter, IMistType? closedTarget,
        CSharpWriter writer, DiagnosticBag diagnostics, Method? callee)
    {
        if(closedTarget is null)
        {
            emit();
            return;
        }

        EmitFilling(arguments[index], closedTarget, emit, writer, diagnostics);

        void emit()
        {
            EmitArgument(arguments[index], parameter, closedTarget, writer, diagnostics, callee, arguments, index);
        }
    }

    internal static void EmitArgument(
        Expression argument, Parameter? parameter, IMistType? closedTarget, CSharpWriter writer, DiagnosticBag diagnostics,
        Method? callee, IReadOnlyList<Expression>? arguments = null, int index = 0)
    {
        if(UnitHoisting.EnteredArgument(argument) is { } entered)
        {
            writer.Append(entered);
            return;
        }

        if(parameter is not null && BorrowedCarrier.PassesLoan(parameter, callee))
        {
            if(GenericReadonlyLoan.Applies(parameter, callee))
            {
                EmitGenericReadonlyLoan(argument, closedTarget ?? argument.Type, writer, diagnostics);
            }
            else
            {
                EmitBorrowedCarrier(argument, closedTarget ?? parameter.Type, BorrowedCarrier.IsReadonly(parameter),
                    arguments ?? [argument], index, writer, diagnostics);
            }

            return;
        }

        if(parameter?.Modifier.Direction == ByRefDirection.In && ForwardedBorrow(argument) is { } loan)
        {
            writer.Append($"{loan}.ReadonlyNative");
            return;
        }

        if(parameter?.Modifier.Direction == ByRefDirection.In && ReturnedLoanCall(argument) is { } returned)
        {
            EmitReturnedLoan(returned, writer, diagnostics, argument);
            writer.Append(".ReadonlyNative");
            return;
        }

        using var throughBase = parameter?.Modifier.Direction is null or ByRefDirection.None ? null : LocatingThroughBase(argument);

        if(parameter is not null && AsyncLentLocations.TakesCell(callee, parameter))
        {
            AsyncLentLocations.EmitArgument(argument, callee!, parameter, closedTarget, writer, diagnostics);
            return;
        }

        if(parameter is not null && (ArgumentKeywords.BorrowsByRef(parameter, callee)
            || LentValues.ReadonlyTemporary(argument, parameter, callee, FlowGraphs.Shared.Clones)))
        {
            if(EmitHeldConversion(argument, closedTarget, writer, diagnostics))
            {
                return;
            }

            EmitLocation(argument, PlanArgument(arguments ?? [argument], index, closedTarget), writer, diagnostics, readOnly: false);
            return;
        }

        if(EmitTrackedArgument(argument, parameter, callee, writer, diagnostics) || EmitLentCopy(argument, parameter, writer, diagnostics))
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
            var arrayStorage = parameter is not null && LendingConvention.PassesLocation(parameter)
                ? null : CapturedReceivers.ArrayViewStorage(argument.Type, callee.ReturnType);
            if(arrayStorage is not null)
            {
                writer.Append($"{CapturedReceivers.BoxType(arrayStorage)}.TrackArray(");
            }

            EmitCoerced(argument, parameter?.Type, writer, diagnostics, entered: closedTarget);
            if(arrayStorage is not null)
            {
                writer.Append(")");
            }

            return;
        }

        if(EmitUnitResult(argument, parameter, closedTarget, writer, diagnostics))
        {
            return;
        }

        if(parameter is not null
            && OverloadPinning.CastForArgument(argument, parameter, closedTarget ?? parameter.Type, callee) is { } pinned)
        {
            EmitPinnedArgument(argument, closedTarget ?? parameter.Type, pinned, writer, diagnostics);
            return;
        }

        EmitCoerced(argument, closedTarget ?? parameter?.Type, writer, diagnostics);
    }
}