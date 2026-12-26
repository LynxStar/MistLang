using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    internal static void EmitArguments(
        IReadOnlyList<Expression> arguments,
        IReadOnlyList<Parameter>? parameters,
        IReadOnlyList<IMistType>? parameterTypes,
        CSharpWriter writer,
        DiagnosticBag diagnostics,
        Method? callee = null, string? construction = null,
        UnitHoisting.InlineArguments? inline = null,
        bool packs = false, UnknownLocationRelay? relay = null, Expression? receiver = null,
        bool initializes = false)
    {
        if(callee?.SourceDeclaration is not null)
        {
            parameters = AsyncPromotion.Declaration(callee).ParametersList;
        }

        inline ??= inlineArgumentClones ? UnitHoisting.PlanInlineArguments(arguments, parameters, callee) : null;
        using var sequenced = BindInlineArguments(inline, diagnostics);
        EmitLocalReceiver(callee, HasArguments(arguments, parameters), writer);

        // C# has no convention that collapses a flat argument list into one tuple parameter, so the arguments it absorbs
        // are packed here.
        var flattened = parameters is null ? null : FlattenedTupleSlot(parameters);
        var collected = Collected(arguments, parameters, parameterTypes);
        packs = packs || (collected is not null && callee is not null && RestatedCalls.Rivalled(callee, arguments.Count));
        if(EmitDeferredOptionalLoans(arguments, parameters, parameterTypes, callee, flattened, collected, writer, diagnostics))
        {
            return;
        }

        var collection = collected is not var (gathering, gathers) ? null
            : relay?.Exact.Contains(gathering) == true ? $"{TypeNameEmitter.Emit(gathers)}[]"
            : packs ? TypeNameEmitter.Emit(CollectionType(parameters!, parameterTypes)) : null;
        var count = flattened is null ? arguments.Count : parameters!.Count;
        var received = receiver is not null && DynamicOperands.Is(receiver);
        var bindsLate = LendsReadonly(parameters) && (received || relay?.Stated is not null);
        var expands = collected is not null && !packs && !received && relay is null && !UnknownEntries.IsArray(CollectionType(parameters!, parameterTypes));
        var casts = initializes || (!bindsLate && (expands || BindsAtCompileTime(parameters, callee))) || OverloadPinning.IsOverloadedInBlock(callee, arguments.Count)
            || (callee is not null && UnionSpecialization.BlockCopyParameters(callee) is not null);
        var isTyped = !initializes && relay is null && (receiver is TypeReferenceExpression || !received);
        var isBoundLate = isTyped && !casts && arguments.Any(DynamicOperands.Is);
        var dispatched = !initializes && arguments.Any(OverloadPinning.LacksType)
            && (isBoundLate || RuntimeBinding.MayReach(receiver is null ? arguments : arguments.Prepend(receiver)));
        var next = 0;
        var written = 0;
        for(var i = 0; i < count; i++)
        {
            if(i != flattened && arguments[next] is SpreadExpression empty && TupleWidth(empty.Operand.Type) == 0)
            {
                next++;
                continue;
            }

            Separate(written++, writer);
            if(collection is not null && collected?.Slot == next)
            {
                writer.Append($"({collection})[");
            }

            var parameter = parameters is not null && i < parameters.Count ? parameters[i] : null;
            var target = parameterTypes is not null && i < parameterTypes.Count ? parameterTypes[i] : null;
            if(i == flattened)
            {
                var absorbed = arguments.Count - count + 1;
                EmitFilledPack(arguments, next, absorbed, target ?? parameter!.Type, writer, diagnostics);
                next += absorbed;
                continue;
            }

            var index = next++;
            var argument = arguments[index];
            var late = bindsLate && parameter is not null ? LateLocation(parameter, callee, target, relay) : null;
            if(parameter is not null)
            {
                writer.Append(late ?? ArgumentKeywords.Prefix(parameter, callee, target));
            }

            if(argument is SpreadExpression spread && TupleWidth(spread.Operand.Type) is { } width)
            {
                EmitTupleElements(spread, width, writer, diagnostics);
                continue;
            }

            var closedTarget = collected is var (slot, element) && index >= slot ? element : target;
            var taking = parameter ?? (collected is var (last, _) && index > last ? parameters![last] : null);
            var bound = taking is null ? null
                : casts || callee?.ClrReceiver is not null ? DynamicOperands.StaticType(argument, taking, closedTarget, callee)
                : DynamicOperands.TypeInGeneric(argument, taking, closedTarget, callee);
            using var nominal = taking is not null
                && (initializes ? DynamicOperands.TakesNominalClosing(taking, callee) : isTyped && DynamicOperands.TakesInheritedClosing(taking, callee, receiver))
                    ? HandingNominally(argument, collected is var (at, _) && index >= at ? ParamsCollection.ElementOf(taking.Type) : taking.Type, initializes, isBoundLate) : null;
            bound = bound is not null && DynamicOperands.NamesArgument(argument, receiver) ? TypeNameEmitter.EmitNamed(argument.Type) : bound;
            writer.Append(bound is null ? "" : $"({bound})(");
            if(construction is not null && parameter is not null && ConstructionLowering.TracksOwnerArgument(parameter))
            {
                EmitOwnerValue("ArgumentOwner", argument, closedTarget ?? parameter.Type, $", {construction}, {i}", writer, diagnostics);
            }
            else if(construction is not null && parameter is { Modifier.IsRef: false }
                && (ConstructionLowering.Carries(parameter.Type) || ConstructionLowering.StatesArgument(argument)))
            {
                var position = i;
                EmitArgumentHandoff(argument, closedTarget ?? parameter.Type, "", () =>
                {
                    writer.Append($"{construction}.Argument({position}, ");
                    EmitConstructionValue(argument, closedTarget ?? parameter.Type, writer, diagnostics);
                    writer.Append(")");
                }, writer);
            }
            else if(parameter is { Modifier.IsRef: false } && ConstructionLowering.PassesAliases(closedTarget ?? parameter.Type)
                && (!ConstructionLowering.WithinQuery || ConstructionLowering.StatesAlias(argument))
                && (ConstructionLowering.EntersClr(callee) || (construction is null && parameter.Type is TypeParameter)))
            {
                EmitArgumentHandoff(argument, closedTarget ?? parameter.Type, "", () =>
                {
                    EmitClrArgument(argument, closedTarget ?? parameter.Type, writer, diagnostics);
                    writer.Append(".Value");
                }, writer);
            }
            else
            {
                var trackedReference = construction is not null && parameter is not null && ConstructionLowering.RefParameter(parameter) is not null;
                var projected = construction is not null && parameter is not null && ConstructionLowering.TracksProjectedParameter(parameter);
                var stateInCall = projected || (trackedReference && ConstructionLowering.ReferencesInCall(callee));
                var passing = parameter is null ? "" : ArgumentKeywords.For(parameter, callee);
                var reference = (trackedReference || projected) && (passing is "ref " or "in ")
                    && SameLocationType(argument.Type, closedTarget ?? parameter!.Type)
                    ? RenderConstructionReferenceArgument(argument, construction!, i, stateInCall, passing == "in ", diagnostics)
                    : late is not null && relay?.Lends(parameter!) == true ? RenderReadonlyLocation(argument, closedTarget ?? parameter!.Type, diagnostics) : null;
                var cast = target is not null && relay?.Exact.Contains(i) == true && !(index >= collected?.Slot) ? TypeNameEmitter.Emit(target)
                    : (relay is not null || (receiver is not null && DynamicOperands.Is(receiver))) && SlotBases.Erases(argument.Type) ? TypeNameEmitter.Dynamic : null;
                writer.Append(cast is null ? "" : $"(({cast})(");
                EmitFilledArgument(arguments, index, parameter, closedTarget, writer, diagnostics, callee, reference,
                    dispatched && cast is null && (parameter is null || isBoundLate || !UnknownEntries.IsClosed(parameter.Type, closedTarget ?? parameter.Type)));
                writer.Append(cast is null ? "" : "))");
                writer.Append(late is null ? "" : ")");
                if(trackedReference && !stateInCall)
                {
                    var location = LocationOperand(argument);
                    var flag = reference is null ? ConstructionFlag(location, RenderLocation(location, diagnostics)) : null;
                    writer.Append($", ref {flag ?? $"{construction}.Fallback({i})"}");
                }
            }

            writer.Append(bound is null ? "" : ")");
        }

        if(collection is not null && collected is var (first, _))
        {
            if(next <= first)
            {
                Separate(written, writer);
                writer.Append($"({collection})[");
            }

            writer.Append("]");
        }
    }

    private static void EmitFilledPack(IReadOnlyList<Expression> arguments, int start, int count, IMistType type, CSharpWriter writer,
        DiagnosticBag diagnostics)
    {
        if(count <= 0)
        {
            EmitPacked(arguments, start, count, type, writer, diagnostics);
            return;
        }

        EmitAsyncLoanFilling(arguments[start + count - 1], type, cell: false,
            () => EmitPacked(arguments, start, count, type, writer, diagnostics), writer, diagnostics);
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

        return ParamsCollection.ElementOf(CollectionType(parameters, parameterTypes)) is { } element
            && (arguments.Count != parameters.Count || !ParamsCollection.IsHandedWhole(arguments[flattened].Type))
                ? (flattened, element)
                : null;
    }

    private static IMistType CollectionType(IReadOnlyList<Parameter> parameters, IReadOnlyList<IMistType>? parameterTypes)
    {
        return parameterTypes?.ElementAtOrDefault(parameters.Count - 1) ?? parameters[^1].Type;
    }

    internal static void EmitFilledArgument(
        IReadOnlyList<Expression> arguments, int index, Parameter? parameter, IMistType? closedTarget,
        CSharpWriter writer, DiagnosticBag diagnostics, Method? callee, string? reference = null, bool dispatched = false)
    {
        var argument = arguments[index];
        var keyword = parameter is null ? "" : ArgumentKeywords.For(parameter, callee);
        var lent = OpenLentTasks(arguments, index, parameter, closedTarget ?? parameter?.Type, callee, keyword, writer);
        EmitArgumentHandoff(argument, closedTarget ?? parameter?.Type ?? argument.Type, keyword, () =>
        {
            if(EmitStoredListCallback(argument, callee, closedTarget ?? parameter?.Type, writer, diagnostics))
            {
                return;
            }

            if(closedTarget is null)
            {
                emit();
                return;
            }

            var cell = parameter is not null && AsyncLentLocations.TakesCell(callee, parameter);
            EmitFilling(argument, closedTarget,
                () => EmitAsyncLoanFilling(argument, closedTarget, cell, emit, writer, diagnostics), writer, diagnostics);
        }, writer, parameter, callee);
        writer.Append(lent);

        void emit()
        {
            if(reference is not null)
            {
                writer.Append(reference);
            }
            else if(keyword.Length == 0 && parameter is not null && OverloadPinning.CastForRestated(argument, parameter, closedTarget, callee, arguments.Count) is { } pinned)
            {
                writer.Append($"(({pinned})(");
                EmitArgument(argument, parameter, closedTarget, writer, diagnostics, callee, arguments, index);
                writer.Append("))");
            }
            else
            {
                EmitArgument(argument, parameter, closedTarget, writer, diagnostics, callee, arguments, index, dispatched);
            }
        }
    }

    private static void EmitArgumentHandoff(
        Expression argument, IMistType? target, string keyword, Action emit, CSharpWriter writer,
        Parameter? parameter = null, Method? callee = null)
    {
        var marks = LifetimeLowering.ArgumentHandoffsAfter(argument);
        if(marks.Count == 0)
        {
            emit();
            return;
        }

        LifetimeLowering.RequireRuntime();
        var method = keyword switch
        {
            "ref " => "HandedRef",
            "in " => "HandedIn",
            "out " => "HandedOut",
            _ => "Handed",
        };
        var type = keyword.Length == 0 ? HandoffType(argument, target, parameter, callee) : null;
        var typeArgument = type is null or "var" ? "" : $"<{type}>";
        foreach(var _ in marks)
        {
            writer.Append($"{TypeNames.Of("MistOwnership")}.{method}{typeArgument}({keyword}");
        }

        emit();
        for(var i = marks.Count - 1; i >= 0; i--)
        {
            var (flag, condition) = marks[i];
            writer.Append(condition is null ? $", ref {flag})" : $", ref {flag}, {condition})");
        }
    }

    private static string? HandoffType(Expression argument, IMistType? target, Parameter? parameter, Method? callee)
    {
        if(target is null || OptionalUnion.IsVoid(target))
        {
            return null;
        }

        if(parameter is not null)
        {
            if(AsyncLentLocations.TakesCell(callee, parameter)
                || CapturedReceivers.NeedsSharedStorage(parameter, argument.Type, callee?.Modifiers.IsRef == true)
                || (callee is not null && LendingConvention.PassesLocation(parameter)
                    && CapturedReceivers.ArrayViewStorage(argument.Type, callee.ReturnType) is not null))
            {
                return null;
            }

            if(UnitResultSlots.Slot(parameter.Type, target) is { } unit)
            {
                return unit;
            }
        }

        return TypeNameEmitter.EmitInferable(target);
    }

    internal static void EmitArgument(
        Expression argument, Parameter? parameter, IMistType? closedTarget, CSharpWriter writer, DiagnosticBag diagnostics,
        Method? callee, IReadOnlyList<Expression>? arguments = null, int index = 0, bool dispatched = false)
    {
        if((UnitHoisting.EnteredArgument(argument) ?? UnitHoisting.EnteredArgument(LocationOperand(argument))) is { } entered)
        {
            writer.Append(entered);
            return;
        }

        if(parameter is not null && ClrOutEnums.Fills(parameter, argument))
        {
            writer.Append(ClrOutEnums.Location(argument, RenderLocation(argument, diagnostics)));
            return;
        }

        if(parameter is not null && BorrowedCarrier.PassesLoan(parameter, callee, closedTarget))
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
            AsyncLentLocations.EmitArgument(argument, callee!, parameter, closedTarget, writer, diagnostics, arguments?.Skip(index + 1));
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

        if(EmitTrackedArgument(argument, parameter, callee, writer, diagnostics) || EmitClonedArgument(argument, parameter, writer, diagnostics))
        {
            return;
        }

        if(parameter is not null && InvariantCulture.Writes(callee, parameter) && InvariantCulture.WritesText(argument.Type))
        {
            writer.Append(InvariantCulture.Written(RenderAt(argument, PostfixPrecedence, diagnostics), argument.Type));
            return;
        }

        if(parameter is not null && OverloadPinning.CastForSwitch(argument, parameter, closedTarget ?? parameter.Type, callee) is { } chosen)
        {
            EmitPinnedArgument(argument, closedTarget ?? parameter.Type, chosen, writer, diagnostics);
            return;
        }

        if(parameter is not null && callee is not null && arguments is not null
            && OverloadPinning.CastBesideConstant(arguments, index, callee) is { } widened)
        {
            EmitPinnedArgument(argument, closedTarget ?? parameter.Type, widened, writer, diagnostics);
            return;
        }

        if(callee?.IsSupplied == true || callee?.Modifiers.IsClrProjected == true)
        {
            if(EmitClrDelegate(argument, closedTarget ?? parameter?.Type, writer, diagnostics))
            {
                return;
            }

            var arrayStorage = parameter is not null && LendingConvention.PassesLocation(parameter)
                ? null : CapturedReceivers.ArrayViewStorage(argument.Type, callee.ReturnType);
            if(arrayStorage is not null)
            {
                writer.Append($"{CapturedReceivers.BoxType(arrayStorage)}.TrackArray(");
            }

            if(!EmitClosedArgument(argument, parameter, closedTarget, writer, diagnostics))
            {
                EmitCoerced(argument, parameter?.Type, writer, diagnostics, entered: closedTarget);
            }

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

        if((closedTarget ?? parameter?.Type) is { } slot
            && ((parameter is null ? null : OverloadPinning.CastForArgument(argument, parameter, slot, callee))
                ?? (dispatched ? OverloadPinning.CastForBinder(argument, slot) : null)) is { } pinned)
        {
            EmitPinnedArgument(argument, slot, PinnedNominally(argument, slot, pinned), writer, diagnostics);
            return;
        }

        if(!EmitClosedArgument(argument, parameter, closedTarget, writer, diagnostics))
        {
            EmitCoerced(argument, closedTarget ?? parameter?.Type, writer, diagnostics);
        }
    }

    private static bool EmitClosedArgument(
        Expression argument, Parameter? parameter, IMistType? closedTarget, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if((closedTarget ?? parameter?.Type) is not { } slot || parameter is { Modifier.IsRef: true })
        {
            return false;
        }

        var selected = ClosedOperands.Element(argument.Type, slot);
        if(ClosedOperands.CastAt(argument.Type, selected) is null)
        {
            return false;
        }

        writer.Append(RenderExplicitUnionEntry(argument, selected, diagnostics));
        return true;
    }

    /// <summary>
    /// C#'s tuple syntax cannot spell a width of zero or one, so those are named through ValueTuple. <c>Create</c>
    /// infers the element type the call site never wrote, which a constructor would have to name.
    /// </summary>
    private static void EmitPacked(
        IReadOnlyList<Expression> arguments,
        int start,
        int count,
        IMistType tupleType,
        CSharpWriter writer,
        DiagnosticBag diagnostics)
    {
        if(count <= 0)
        {
            writer.Append($"default({TypeNames.Of("System.ValueTuple")})");
            return;
        }

        if(count == 1 && arguments[start] is SpreadExpression forwarded)
        {
            EmitArgumentHandoff(forwarded, tupleType, "", () => EmitExpression(forwarded.Operand, writer, diagnostics), writer);
            return;
        }

        writer.Append(count == 1 ? $"{TypeNames.Of("System.ValueTuple")}.Create(" : "(");

        var elements = tupleType switch
        {
            TupleType tuple => tuple.ElementTypes,
            NamedTupleType named => named.ElementTypes,
            _ => [],
        };

        for(var i = 0; i < count; i++)
        {
            Separate(i, writer);
            var argument = arguments[start + i];
            var target = i < elements.Count ? elements[i] : null;
            EmitArgumentHandoff(argument, target ?? argument.Type, "", () => EmitPackedElement(argument, target, writer, diagnostics), writer);
        }

        writer.Append(")");
    }

    private static void EmitPackedElement(Expression argument, IMistType? target, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var pinned = target is null ? null : OverloadPinning.CastFor(argument, target, overloaded: true);

        if(pinned is not null)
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
        }
        else
        {
            EmitCoerced(argument, target, writer, diagnostics);
        }
    }

    private static void Separate(int index, CSharpWriter writer)
    {
        if(index > 0)
        {
            writer.Append(", ");
        }
    }

    internal static int? TupleWidth(IMistType type)
    {
        var elements = TypeNameEmitter.Closed(type) switch
        {
            NamedTupleType named => named.Underlying.ElementTypes,
            TupleType tuple => tuple.ElementTypes,
            _ => null,
        };

        if(elements is null)
        {
            return null;
        }

        if(!elements.Any(e => e is SpreadType))
        {
            return elements.Count;
        }

        return Monomorph.InScope() is { } monomorph && SpreadPack(elements) is { } pack && monomorph.Binds(pack)
            ? elements.Count - 1 + monomorph.Expansion(pack).Count
            : null;
    }

    private static TypeParameter? SpreadPack(IReadOnlyList<IMistType> elements)
    {
        return elements.OfType<SpreadType>().Select(spread => spread.Operand).OfType<TypeParameter>().FirstOrDefault();
    }

    private static void EmitTupleElements(
        SpreadExpression spread, int width, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        for(var i = 0; i < width; i++)
        {
            if(i > 0)
            {
                writer.Append(", ");
            }

            if(i == width - 1)
            {
                EmitArgumentHandoff(spread, null, "", emit, writer);
            }
            else
            {
                emit();
            }

            void emit()
            {
                if(width == 1 || spread.Operand is LocalReferenceExpression { Local.IsRef: false })
                {
                    EmitExpression(spread.Operand, writer, diagnostics);
                }
                else
                {
                    writer.Append(i == 0 ? KeepSpreadSource(spread, spread.Operand, diagnostics) : KeptSpreadSource(spread));
                }

                writer.Append($".Item{i + 1}");
            }
        }
    }
}