using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// A method group whose call <see cref="IntrinsicCalls"/> or <see cref="InvariantCulture"/> spells differently
/// from the CLR member of the same name: written bare, Roslyn binds the CLR group, the culture-reading overload or
/// one that does not exist. It becomes a lambda over the respelled call instead. The receiver is passed in rather
/// than captured by name, so it is evaluated once where the group is formed and later writes to the variable do
/// not reach the function, as with a method group.
/// </summary>
internal static class RespelledGroups
{
    private const string Bound = "__receiver";

    public static bool Applies(FunctionReferenceExpression reference)
    {
        var declaration = AsyncPromotion.Declaration(Callee(reference));
        var (witnessed, _) = QualifiedCall.Witnessed(reference.Method, reference.Receiver, reference.DefaultClosing, receiver: null);
        return AsyncLentLocations.NeedsLocationArgument(declaration)
            || declaration.ParametersList.Any(parameter => ArgumentKeywords.BorrowsByRef(parameter, declaration)
                || ValuePack.PackParameterOf(parameter) is not null)
            || QualifiedCall.RunsPromoted(reference.Method, reference.Receiver)
            || (reference is { Receiver: not null, DefaultClosing: { } closing } && TypeParameterOccurrences.BearsUnknown(closing))
            || DefaultWitnesses.StaticParameters(reference.Method).Count > 0
            || witnessed.TypeParametersList.Any(DefaultConstraintWitness.Constrains)
            || ConstructorWitnesses.Of(witnessed.TypeParametersList).Count > 0
            || ContextKeyWitnesses.Ordinals(reference.Method).Count > 0
            || ConstructorWitnesses.StaticParameters(reference.Method).Count > 0
            || ExtensionCalls.Carrier(reference.Method) is not null
            || (reference.Receiver is { } extended && (ConvertedReceivers.Of(reference.Method, extended.Type) is not null || TakesValue(reference.Method)))
            || BodyEmitter.CarriesSlots(reference)
            || IntrinsicCalls.Respells(reference.Method)
            || StoredLists.Ending(reference.Method, StoredLists.Receiver(reference.Receiver)) is not null
            || StoredLists.LentCallback(reference) is not null
            || (InvariantCulture.FormatsItself(reference.Method) && reference.Receiver is { } receiver && !InvariantCulture.Fixes(receiver.Type));
    }

    private static bool TakesValue(Method method)
    {
        return ConvertedReceivers.Taken(method) is { } taken && !StandardConversion.IsReference(taken);
    }

    private static Method Callee(FunctionReferenceExpression reference)
    {
        return QualifiedCall.Callee(reference.Method, reference.Receiver, reference.DefaultClosing)!;
    }

    public static string Lambda(FunctionReferenceExpression reference, string? receiver, DiagnosticBag diagnostics, string? unitFunction = null)
    {
        var declaration = AsyncPromotion.Declaration(Callee(reference));
        if(AsyncStructReceiver.NeedsCell(declaration) || declaration.ParametersList.Any(parameter =>
            AsyncLentLocations.TakesCell(declaration, parameter) && !LendingConvention.AllowsPrivateCopy(parameter)))
        {
            AsyncLentLocations.Refuse(reference.Method, reference.Node, "the function value cannot supply the member's storage cell", diagnostics);
            return "default!";
        }


        if(BodyEmitter.StaticGroupDispatch(reference, () => Lambda(reference, receiver, diagnostics, unitFunction), diagnostics) is { } dispatched)
        {
            return dispatched;
        }

        if(ClrCatch.Is(reference.Method))
        {
            return ClrCatchEmitter.Reference(reference, diagnostics);
        }

        var method = reference.Method;
        var function = unitFunction ?? TypeNameEmitter.Emit(reference.Type);
        var receiverType = reference.Receiver?.Type;
        if(receiver is null && !method.Modifiers.IsStatic && (method.DeclaringType as StructType ?? (method.DeclaringType is AbstractType ? BodyEmitter.EnclosingType as StructType : null)) is { } owner)
        {
            receiver = ReceiverSpelling.This;
            receiverType = OpenOwner(owner);
        }

        if(reference.Receiver is ThisExpression self && QualifiedCall.Receiver(self) is ConcreteType restated
            && (QualifiedCall.RunsPromoted(method, self) || QualifiedCall.Name(restated, method, reference.DefaultClosing) is not null
                || AbstractDispatch.NamesConformersMember(method, restated, self)))
        {
            receiverType = OpenOwner(restated);
        }

        if(reference.Receiver is ThisExpression && BodyEmitter.EnclosingType is StructType host && AbstractDispatch.RouteName(method, reference.Receiver) is not null)
        {
            receiverType = OpenOwner(host);
        }

        var absorbing = BodyEmitter.AbsorbingStaticHolder(method, reference.Receiver);
        if(absorbing is not null)
        {
            return AbsorbedLambda(reference, absorbing, function, receiverType, unitFunction is not null, diagnostics);
        }

        var lambda = BoundLambda(reference, receiver is null ? null : Bound, receiverType, unitFunction is not null);
        return receiver is null || receiverType is null
            ? $"(({function})({lambda}))"
            : $"(({TypeNames.Of("System.Func")}<{TypeNameEmitter.Emit(receiverType)}, {function}>)({Bound} => {lambda}))({receiver})";
    }

    private static string AbsorbedLambda(
        FunctionReferenceExpression reference, StructType absorbing, string function, IMistType? receiverType, bool unitResult, DiagnosticBag diagnostics)
    {
        var slots = SlotRoutes.Carried(absorbing);
        var factories = StaticHolders.AbsorbingFactories(absorbing);
        var boundArguments = Enumerable.Range(0, slots.Count + factories.Count).Select(_ => BodyEmitter.TemporaryName()).ToArray();
        var body = BoundLambda(reference, captured: null, receiverType, unitResult, boundArguments);
        var qualified = BodyEmitter.CopiedStaticReceiver(reference.Method, reference.Receiver) is null ? reference.Receiver : null;
        var closing = qualified is TypeReferenceExpression written ? BodyEmitter.WrittenClosing(absorbing, written) : null;
        var factoryClosing = closing ?? BodyEmitter.OpenStaticOwner(absorbing);
        var values = BodyEmitter.StaticOwnerValues(absorbing, qualified, diagnostics).ToList();
        values.AddRange(ConstructorWitnesses.Arguments(factories, factoryClosing));
        var types = slots.Select(slot => StaticHolders.SlotTypeIn(slot, closing as ConstructedType))
            .Concat(factories.Select(factory => ConstructorWitnesses.ArgumentType(factory, factoryClosing)));
        var inputs = types.Zip(values, (type, value) => $"({type})({value})").ToList();
        var lambda = $"({function})({body})";
        if(inputs.Count == 1)
        {
            return $"(({inputs[0]}) switch {{ var {boundArguments[0]} => {lambda} }})";
        }

        return $"(({string.Join(", ", inputs)}) switch {{ var ({string.Join(", ", boundArguments)}) => {lambda} }})";
    }

    internal static string BoundLambda(
        FunctionReferenceExpression reference, string? captured, IMistType? receiverType, bool unitResult, IReadOnlyList<string>? absorbingArguments = null)
    {
        var method = reference.Method;
        var arguments = Enumerable.Range(0, ((IFunctionType)reference.Type).ParameterTypes.Count).Select(i => $"__arg{i}").ToList();
        var hasInstanceReceiver = !method.Modifiers.IsStatic && (method.DeclaringType is not null || method.DeclaringBlock is not null);
        var callArguments = Arguments(reference, arguments, hasInstanceReceiver ? captured ?? ReceiverSpelling.This : null, receiverType, absorbingArguments);
        var target = captured ?? method switch
        {
            { Modifiers.IsStatic: true, DeclaringType: { } declaring } => TypeNameEmitter.Emit(StaticOwner(declaring, receiverType)),
            _ when hasInstanceReceiver => ReceiverSpelling.This,
            _ => null,
        };

        if(BodyEmitter.CopiedStaticReceiver(method, reference.Receiver) is { } copied)
        {
            target = TypeNameEmitter.Emit(copied);
        }
        else if(absorbingArguments is not null || BodyEmitter.AbsorbsPlainStatic(method, reference.Receiver) || BodyEmitter.NamesAbsorbedStatic(reference))
        {
            target = reference.Receiver is TypeReferenceExpression written ? TypeNameEmitter.Emit(written.ReferencedType) : null;
        }
        else if(method is { Modifiers.IsStatic: true, DeclaringType: StructType absorbed } && reference.Receiver is null && SlotRoutes.ValueRouted(absorbed).Count > 0
            && (BodyEmitter.EnclosingType ?? FieldReceiver.Emitting) is StructType absorber && !ReferenceEquals(absorber, absorbed) && UnsafeReach.DerivesFrom(absorber, absorbed))
        {
            target = null;
        }

        var storedReceiver = receiverType ?? StoredLists.Receiver(reference.Receiver);
        var ending = StoredLists.Ending(method, storedReceiver);
        if(ending is { Release: var release })
        {
            callArguments = callArguments.Append(release);
        }

        if(StoredLists.LentCallback(reference) is { } lent)
        {
            var adapter = StoredLists.CallbackAdapter(method, lent.Element, lent.Callback);
            callArguments = [$"{adapter}({arguments[0]}, static (apply, item) => apply(item))"];
        }

        var carrier = ExtensionCalls.Carrier(method);
        var throughClosing = false;
        if(carrier is null && hasInstanceReceiver && (receiverType ?? BodyEmitter.EnclosingType) is { } effectiveReceiver)
        {
            var baseType = QualifiedCall.ThroughSelectedDefault(effectiveReceiver, method, reference.DefaultClosing, receiverType is null ? BodyEmitter.BodyWriter : null)
                ?? HiddenBaseCall.ReceiverType(effectiveReceiver, method);
            var closing = baseType is null && reference.Receiver is null ? QualifiedCall.Through(BodyEmitter.EnclosingType, method) : null;
            throughClosing = closing is not null;
            if((baseType ?? closing) is { } cast)
            {
                target = $"(({TypeNameEmitter.Emit(cast)}){target})";
            }
        }

        if(receiverType is not null && ConvertedReceivers.Of(method, receiverType) is { } taken)
        {
            target = $"(({TypeNameEmitter.Emit(taken)}){target})";
        }

        if(carrier is not null)
        {
            var (closing, parameters) = ExtensionBlockEmitter.CallTypeArguments(method, reference.TypeArguments);
            target = ExtensionCalls.HeldCarrier(method, closing, parameters) ?? carrier;
            if(!method.Modifiers.IsStatic)
            {
                var receiver = captured ?? ReceiverSpelling.This;
                callArguments = new[] { (receiverType is null ? null : UnknownUnions.Widening(receiverType, ExtensionCalls.Extended(method), receiver)) ?? receiver }.Concat(callArguments);
            }
        }

        if(ending is { Storage: var storage })
        {
            target = $"(({TypeNameEmitter.Emit(storage)}){target})";
        }

        var call = IntrinsicCalls.Respells(method)
            ? IntrinsicCalls.Rewrite(method, captured, StoredLists.IsMember(method) ? storedReceiver : receiverType, arguments)
            : carrier is null && InvariantCulture.FormatsItself(method) && receiverType is not null && !InvariantCulture.Fixes(receiverType)
                ? InvariantCulture.ObjectText(captured ?? ReceiverSpelling.This, receiverType)
                : $"{(target is null ? "" : target + ".")}{BodyEmitter.FunctionName(reference, throughClosing)}({string.Join(", ", callArguments)})";
        // The delegate retains Mist's synchronous result contract, so completion must precede its return.
        if(QualifiedCall.RunsPromoted(method, reference.Receiver))
        {
            call += ".GetAwaiter().GetResult()";
        }

        return unitResult
            ? $"({string.Join(", ", arguments)}) => {{ {call}; return {TypeNames.Of("Standard.Void")}.Instance; }}"
            : $"({string.Join(", ", arguments)}) => {call}";
    }

    internal static IEnumerable<string> Arguments(
        FunctionReferenceExpression reference, IReadOnlyList<string> arguments, string? receiver, IMistType? receiverType,
        IReadOnlyList<string>? absorbingArguments = null)
    {
        var method = reference.Method;
        var packed = PackArguments(reference, arguments);
        var (witnessed, closed) = QualifiedCall.Witnessed(method, reference.Receiver, reference.DefaultClosing, receiverType ?? BodyEmitter.BareOwner(method));
        return BodyEmitter.GroupSlotArguments(reference, packed, receiver, absorbingArguments)
            .Concat(DefaultWitnesses.MethodArguments(witnessed, reference.TypeArguments, closed, reference.ContextTypes,
                    defaultClosing: DefaultWitnesses.DefaultClosing(witnessed, reference.Receiver?.Type,
                        ReferenceEquals(witnessed, method) ? reference.DefaultClosing : null))
                .Select(argument => argument ?? EmissionDiagnostics.Fallback("default constraint witness", method.Name, "/* unsupported: default constraint */")))
            .Concat(packed.Select((argument, index) => Forward(reference, argument, index)));
    }

    private static string Forward(FunctionReferenceExpression reference, string argument, int index)
    {
        var method = AsyncPromotion.Declaration(reference.Method);
        if(index >= method.ParametersList.Count || !LendingConvention.ByLocation(method.ParametersList[index]))
        {
            return argument;
        }

        var parameter = method.ParametersList[index];
        var type = ((IFunctionType)reference.Type).ParameterTypes[index];
        if(BodyEmitter.AsyncLoanProjection.Of(method, parameter, type) is { } projection)
        {
            return $"{projection.Type()}.{(projection.IsOptional ? "HoldOptional" : "Hold")}({argument})";
        }

        return AsyncLentLocations.TakesCell(method, parameter)
            ? $"new {AsyncLentLocations.CellType(TypeNameEmitter.Emit(type))}({argument})"
            : ArgumentKeywords.Prefix(parameter, method) + argument;
    }

    private static IReadOnlyList<string> PackArguments(FunctionReferenceExpression reference, IReadOnlyList<string> arguments)
    {
        var parameters = reference.Method.ParametersList;
        if(ValuePack.FlattenedSlot(parameters) is not { } slot || ValuePack.PackParameterOf(parameters[slot]) is null)
        {
            return arguments;
        }

        var count = arguments.Count - parameters.Count + 1;
        var elements = string.Join(", ", arguments.Skip(slot).Take(count));
        var tuple = count switch
        {
            0 => $"default({TypeNames.Of("System.ValueTuple")})",
            1 => $"{TypeNames.Of("System.ValueTuple")}.Create({elements})",
            _ => $"({elements})",
        };
        return [.. arguments.Take(slot), tuple, .. arguments.Skip(slot + count)];
    }

    private static IMistType StaticOwner(MemberType declaring, IMistType? receiverType)
    {
        if(receiverType is not null)
        {
            return UnsafeReach.ClosedOwner(declaring, receiverType);
        }

        var enclosing = BodyEmitter.EnclosingType ?? FieldReceiver.Emitting;
        return enclosing switch
        {
            StructType absorbing when UnsafeReach.DerivesFrom(absorbing, declaring) => OpenOwner(absorbing),
            not null when declaring is ClassType && UnsafeReach.ClosedOwner(declaring, enclosing) is ConstructedType inherited => inherited,
            _ => OpenOwner(declaring),
        };
    }

    internal static IMistType OpenOwner(MemberType owner)
    {
        var enclosing = owner.DeclaringType is MemberType parent ? OpenOwner(parent) as ConstructedType : null;
        return owner.TypeParametersList.Count == 0 && enclosing is null
            ? owner
            : new ConstructedType(owner, owner.TypeParametersList, enclosing);
    }
}