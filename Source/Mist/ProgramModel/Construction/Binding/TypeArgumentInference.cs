using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class TypeArgumentInference
{
    /// <summary>
    /// One slot per type parameter the method declares, in declaration order -- not one per argument.
    /// </summary>
    public static IMistType?[] Infer(
        IOverload method,
        IReadOnlyList<Expression> arguments,
        TypeSubstitution receiver,
        TypeInterner interner,
        ILambdaTrials? lambdas,
        out TypeArgumentConflict? conflict,
        Func<IMistType, IMistType>? constructTask = null,
        ISlotInference? reads = null,
        bool admitsRefusedEnum = false)
    {
        var bounds = NewBounds(method.TypeParametersList.Count);

        if(ValuePack.FlattenedSlot(method.ParametersList) is { } flattened)
        {
            InferAcrossPack(method, arguments, receiver, interner, bounds, flattened, reads);
            var pending = Enumerable.Range(0, Math.Min(flattened, arguments.Count))
                .Where(i => arguments[i] is UnboundLambdaExpression or MethodGroupExpression).ToList();
            var blockedPack = InferFromCallables(method, arguments, pending, receiver, interner, lambdas, constructTask, bounds, reads, admitsRefusedEnum);
            var packTypes = Fix(method.TypeParametersList, bounds, interner, out conflict);
            conflict = blockedPack ?? conflict;
            return packTypes;
        }

        // OverloadResolution.Select has already matched the counts exactly, so a mismatch here is
        // not this method's to reject.
        var slots = Math.Min(method.ParametersList.Count, arguments.Count);
        var callables = new List<int>();

        for(var i = 0; i < slots; i++)
        {
            var declared = receiver.Apply(method.ParametersList[i].Type, interner);

            if(arguments[i] is UnboundLambdaExpression or MethodGroupExpression)
            {
                callables.Add(i);
                MatchStated(declared, arguments[i], lambdas, interner, method.TypeParametersList, bounds);
                continue;
            }

            MatchArgument(declared, arguments[i], method.TypeParametersList, bounds, Reading(reads, method, arguments[i]));
        }

        var blocked = InferFromCallables(method, arguments, callables, receiver, interner, lambdas, constructTask, bounds, reads, admitsRefusedEnum);
        var fixedTypes = Fix(method.TypeParametersList, bounds, interner, out conflict);
        conflict = blocked ?? conflict;

        return fixedTypes;
    }

    /// <summary>
    /// type-argument-inference Requirement 11: a lambda or a method group is typed once the type
    /// parameters its parameter types mention can be fixed, and its result teaches the rest. The conflict
    /// returned is the one that kept a callable from being typed, which is the cause of whatever that
    /// callable would have taught.
    /// </summary>
    private static TypeArgumentConflict? InferFromCallables(
        IOverload method,
        IReadOnlyList<Expression> arguments,
        List<int> pending,
        TypeSubstitution receiver,
        TypeInterner interner,
        ILambdaTrials? lambdas,
        Func<IMistType, IMistType>? constructTask,
        List<IMistType>[] bounds,
        ISlotInference? reads,
        bool admitsRefusedEnum)
    {
        var parameters = method.TypeParametersList;
        var frozen = new IMistType?[bounds.Length];

        for(var progressed = true; progressed;)
        {
            progressed = false;

            foreach(var i in pending.ToList())
            {
                var declared = receiver.Apply(method.ParametersList[i].Type, interner);
                var shape = arguments[i] is UnboundLambdaExpression
                    ? ContextualLambdaTarget.Of(declared, interner)
                    : Shape(declared, interner);

                if(shape is null)
                {
                    _ = pending.Remove(i);
                    continue;
                }

                var stated = arguments[i] is UnboundLambdaExpression lambda && lambdas is not null
                    ? lambdas.StatedParameterTypes(lambda)
                    : [];
                var inputs = shape.ParameterTypes.Where((_, k) => k >= stated.Count || stated[k] is null).ToList();

                if(Freeze(inputs, parameters, bounds, frozen, interner, out var conflict) is not true)
                {
                    if(conflict is not null)
                    {
                        return conflict;
                    }

                    continue;
                }

                _ = pending.Remove(i);
                progressed = true;

                if(!parameters.Any(parameter => IsOpen(parameter, parameters, frozen) && Mentions(shape.ReturnType, parameter)))
                {
                    continue;
                }

                var substitution = TypeSubstitution.ForParameters(parameters, frozen);
                shape = (IFunctionType)substitution.Apply(shape, interner);
                var given = shape.ParameterTypes
                    .Select((type, k) => k < stated.Count && stated[k] is { } own ? own : substitution.Apply(type, interner))
                    .ToList();

                var output = arguments[i] switch
                {
                    UnboundLambdaExpression unbound => lambdas?.ResultType(unbound, given),
                    MethodGroupExpression group => MethodGroupConversion.ResultType(group, given, interner, constructTask, admitsRefusedEnum),
                    _ => null,
                };

                if(output is not null)
                {
                    var nested = Reading(reads, method, arguments[i]) is { } reading
                        ? reading with { Nested = true, Shown = interner.GetOrCreateFunctionType(given, output) }
                        : null;
                    Learn(shape.ReturnType, output, parameters, bounds, frozen, nested);
                }
            }
        }

        return null;
    }

    private static bool? Freeze(
        List<IMistType> inputs,
        IReadOnlyList<TypeParameter> parameters,
        List<IMistType>[] bounds,
        IMistType?[] frozen,
        TypeInterner interner,
        out TypeArgumentConflict? conflict)
    {
        conflict = null;
        var needed = parameters
            .Where(parameter => IsOpen(parameter, parameters, frozen) && inputs.Exists(input => Mentions(input, parameter)))
            .ToList();

        if(needed.Exists(parameter => bounds[Slot(parameter, parameters)].Count == 0))
        {
            return null;
        }

        foreach(var parameter in needed)
        {
            if(Dominant(bounds[Slot(parameter, parameters)], interner) is not { } fixedType)
            {
                conflict = new TypeArgumentConflict(parameter, bounds[Slot(parameter, parameters)]);
                return false;
            }

            frozen[Slot(parameter, parameters)] = fixedType;
        }

        return true;
    }

    private static bool IsOpen(TypeParameter parameter, IReadOnlyList<TypeParameter> parameters, IMistType?[] frozen)
    {
        return Slot(parameter, parameters) is var slot && slot >= 0 && frozen[slot] is null;
    }

    private static int Slot(TypeParameter parameter, IReadOnlyList<TypeParameter> parameters)
    {
        for(var i = 0; i < parameters.Count; i++)
        {
            if(ReferenceEquals(parameters[i], parameter))
            {
                return i;
            }
        }

        return -1;
    }

    private static void Learn(
        IMistType declared, IMistType output, IReadOnlyList<TypeParameter> parameters, List<IMistType>[] bounds, IMistType?[] frozen, SlotReading? reading)
    {
        var learned = NewBounds(bounds.Length);
        _ = Match(declared, output, parameters, learned, reading);

        for(var j = 0; j < bounds.Length; j++)
        {
            if(frozen[j] is null)
            {
                learned[j].ForEach(bound => Add(bounds[j], bound));
            }
        }
    }

    private static void MatchStated(
        IMistType declared,
        Expression argument,
        ILambdaTrials? lambdas,
        TypeInterner interner,
        IReadOnlyList<TypeParameter> parameters,
        List<IMistType>[] bounds)
    {
        if(argument is not UnboundLambdaExpression lambda || lambdas is null || ContextualLambdaTarget.Of(declared, interner) is not { } shape)
        {
            return;
        }

        var stated = lambdas.StatedParameterTypes(lambda);

        for(var k = 0; k < stated.Count && k < shape.ParameterTypes.Count; k++)
        {
            if(stated[k] is { } type)
            {
                _ = Match(shape.ParameterTypes[k], type, parameters, bounds);
            }
        }
    }

    private static IFunctionType? Shape(IMistType declared, TypeInterner interner)
    {
        return DelegateShape.Of(AliasTransparency.Expand(declared, interner));
    }

    internal static bool Mentions(IMistType type, TypeParameter parameter)
    {
        return type switch
        {
            TypeParameter found => ReferenceEquals(found, parameter),
            IQualifiedType qualified => Mentions(qualified.ReferentType, parameter),
            ConstructedType constructed => constructed.TypeArguments.Any(argument => Mentions(argument, parameter))
                || (constructed.Enclosing is { } enclosing && Mentions(enclosing, parameter)),
            FunctionType function => Mentions(function.ReturnType, parameter)
                || function.ParameterTypes.Any(input => Mentions(input, parameter)),
            UnionType union => union.Constituents.Any(constituent => Mentions(constituent, parameter)),
            TupleType tuple => tuple.ElementTypes.Any(element => Mentions(element, parameter)),
            NamedTupleType named => named.ElementTypes.Any(element => Mentions(element, parameter)),
            RefinedType refined => Mentions(refined.BaseType, parameter),
            SpreadType spread => Mentions(spread.Operand, parameter),
            _ => false,
        };
    }

    /// <summary>
    /// The type arguments a DECLARED shape takes to become an actual one, or null when some
    /// parameter stayed open. Used where the only thing to unify against is a single type rather
    /// than an argument list -- an extension block's receiver, which is all a generic extension has
    /// to learn its parameters from. If matching reaches a tuple and leaves parameters open, a second
    /// pass learns from the tuple's elements. Ordinary method calls only use the first pass.
    /// </summary>
    public static IReadOnlyList<IMistType>? Unify(
        IMistType declared, IMistType actual, IReadOnlyList<TypeParameter> parameters, IEmittedConversions conversions)
    {
        var bounds = NewBounds(parameters.Count);
        var canReadTuple = Match(declared, actual, parameters, bounds);
        var closed = Closed(bounds);
        if(closed is not null || !canReadTuple)
        {
            return closed;
        }

        bounds = NewBounds(parameters.Count);
        _ = Match(declared, actual, parameters, bounds, tupleConversions: conversions);

        return Closed(bounds);
    }

    /// <summary>
    /// The type arguments that make a generic method's signature a FUNCTION TYPE, or null where a parameter
    /// stays open or meets two types. A method named as a value has no arguments to learn from, so the
    /// target's positions teach it, the result included where the target states one; each parameter takes
    /// exactly the type standing there, a delegate binding by identity where a call would widen. The
    /// receiver's own arguments are not applied first: they can mention none of the method's parameters,
    /// and the caller holds the closed signature to the target afterwards.
    /// </summary>
    public static IReadOnlyList<IMistType>? FromSignature(
        Method method, IReadOnlyList<IMistType> parameterTypes, IMistType? returnType)
    {
        var flattened = ValuePack.FlattenedSlot(method.ParametersList);
        var pack = flattened is { } slot ? ValuePack.PackParameterOf(method.ParametersList[slot]) : null;
        if(pack is null ? method.ParametersList.Count != parameterTypes.Count : parameterTypes.Count < method.ParametersList.Count - 1)
        {
            return null;
        }

        var bounds = NewBounds(method.TypeParametersList.Count);

        for(var i = 0; i < method.ParametersList.Count; i++)
        {
            if(pack is not null && i == flattened)
            {
                var absorbed = ValuePack.Absorbed(method.ParametersList, parameterTypes, i);
                Record(pack, new LiftedType(pack.Domain ?? pack, new TypePackValue(absorbed)), method.TypeParametersList, bounds);
                continue;
            }

            var position = pack is not null && i > flattened
                ? parameterTypes.Count - (method.ParametersList.Count - i)
                : i;
            _ = Match(method.ParametersList[i].Type, parameterTypes[position], method.TypeParametersList, bounds);
        }

        if(returnType is not null)
        {
            _ = Match(method.ReturnType, returnType, method.TypeParametersList, bounds);
        }

        return Closed(bounds);
    }

    private static IMistType[]? Closed(List<IMistType>[] bounds)
    {
        var closed = new IMistType[bounds.Length];

        for(var i = 0; i < bounds.Length; i++)
        {
            if(bounds[i] is not [var slot])
            {
                return null;
            }

            closed[i] = slot;
        }

        return closed;
    }

    /// <summary>
    /// The fixed parameters are matched against the arguments at their own ends, and the pack is
    /// bound to the types of everything between -- which is the one inference a positional walk
    /// cannot do, because the slot and the argument stop sharing an index at the pack.
    /// </summary>
    private static void InferAcrossPack(
        IOverload method,
        IReadOnlyList<Expression> arguments,
        TypeSubstitution receiver,
        TypeInterner interner,
        List<IMistType>[] bounds,
        int flattened,
        ISlotInference? slots)
    {
        var parameters = method.ParametersList;
        var trailing = parameters.Count - flattened - 1;

        for(var i = 0; i < flattened && i < arguments.Count; i++)
        {
            MatchArgument(receiver.Apply(parameters[i].Type, interner), arguments[i],
                method.TypeParametersList, bounds, Reading(slots, method, arguments[i]));
        }

        for(var i = 0; i < trailing; i++)
        {
            var parameter = parameters[parameters.Count - 1 - i];
            var argument = arguments[arguments.Count - 1 - i];
            MatchArgument(receiver.Apply(parameter.Type, interner), argument,
                method.TypeParametersList, bounds, Reading(slots, method, argument));
        }

        if(ValuePack.PackParameterOf(parameters[flattened]) is not { } pack)
        {
            InferCollected(receiver.Apply(parameters[flattened].Type, interner), arguments, parameters, flattened, method.TypeParametersList, bounds);
            return;
        }

        var absorbed = ValuePack.Absorbed(
            parameters, [.. arguments.Select(ValuePack.AbsorbedAs)], flattened);

        if(absorbed.Any(type => type is UnboundContextualType || (type is ITupleType && TupleArgumentConversion.HasDeferredType(type))))
        {
            return;
        }

        var domain = pack.Domain ?? pack;
        Record(pack, interner.LiftPack(domain, new TypePackValue(absorbed)),
            method.TypeParametersList, bounds);
    }

    private static void InferCollected(
        IMistType collection,
        IReadOnlyList<Expression> arguments,
        IReadOnlyList<Parameter> parameters,
        int flattened,
        IReadOnlyList<TypeParameter> typeParameters,
        List<IMistType>[] bounds)
    {
        if(ParamsCollection.ElementOf(collection) is not { } element)
        {
            return;
        }

        if(arguments.Count == parameters.Count
            && arguments[flattened] is not (UnboundLambdaExpression or MethodGroupExpression)
            && ParamsCollection.IsHandedWhole(arguments[flattened].Type))
        {
            MatchArgument(collection, arguments[flattened], typeParameters, bounds);
            return;
        }

        for(var i = flattened; i < arguments.Count - (parameters.Count - flattened - 1); i++)
        {
            if(arguments[i] is not (UnboundLambdaExpression or MethodGroupExpression))
            {
                MatchArgument(element, arguments[i], typeParameters, bounds);
            }
        }
    }

    // An argument teaches a type parameter through the PRESENT constituent of an optional slot --
    // `Take<T>(T? value)` learns int from a 3 -- and a `void` teaches nothing, having taken its own
    // type FROM that slot: matching it would fix T to itself and emit it unbound at the call. Only
    // the optional is peeled; reading a general union's constituents is a wider question the caller
    // settles by stating the argument (type-argument-inference Requirement 3).
    private static void MatchArgument(
        IMistType declared, Expression argument, IReadOnlyList<TypeParameter> parameters, List<IMistType>[] bounds, SlotReading? reading = null)
    {
        if(argument is VoidLiteralExpression || TupleArgumentConversion.HasDeferredType(argument.Type))
        {
            return;
        }

        _ = Match(declared, argument.Type, parameters, bounds, reading);
    }

    private static SlotReading? Reading(ISlotInference? slots, IOverload method, Expression argument)
    {
        return slots is null ? null : new SlotReading(slots, method, argument, null, -1);
    }

    /// <summary>
    /// An unknown slot is read from the argument one level down, in its type's own arguments. A slot nested
    /// deeper has no value the argument can read: the elements it sits among may differ, so an unknown there
    /// infers nothing (runtime-dependent-values Requirement 8.3).
    /// </summary>
    private sealed record SlotReading(ISlotInference Slots, IOverload Method, Expression Argument, ConstructedType? Closing, int Ordinal, bool Nested = false, IMistType? Shown = null);

    private static bool Match(
        IMistType declared, IMistType actual, IReadOnlyList<TypeParameter> parameters, List<IMistType>[] bounds, SlotReading? reading = null, IEmittedConversions? tupleConversions = null)
    {
        if(declared is TypeParameter parameter)
        {
            if(parameter is { IsDependent: true, IsPack: false } && actual is UnknownType or UnknownValueType or CapturedValue && reading is { Nested: true })
            {
                reading.Slots.Nested(reading.Method, parameter, reading.Shown ?? reading.Argument.Type);
                return false;
            }

            if(parameter is { IsDependent: true, IsPack: false } && reading is { Closing: { } closing }
                && (actual is UnknownType or UnknownValueType || (actual is CapturedValue && closing.Definition is ClassType or StructType or AbstractType)))
            {
                var slot = Slot(parameter, parameters);
                if(slot < 0 || bounds[slot].Count > 0 || reading.Slots.Unknown(reading.Method, parameter, reading.Argument, closing, reading.Ordinal) is not { } read)
                {
                    return false;
                }

                actual = read;
            }

            Record(parameter, actual, parameters, bounds);
            return false;
        }

        if(declared is IQualifiedType qualified)
        {
            if(actual is IQualifiedType supplied && qualified.Ownership == supplied.Ownership)
            {
                return Match(qualified.ReferentType, supplied.ReferentType, parameters, bounds, tupleConversions: tupleConversions);
            }

            return false;
        }

        // A refinement stands for its base here, as it does under substitution: a `where` clause is
        // the only mention of T in `Ne<T>(T key) where key not 18`, and the predicate says nothing
        // about which type argument to learn.
        if(declared is RefinedType refined)
        {
            return Match(refined.BaseType, actual, parameters, bounds, reading, tupleConversions);
        }

        if(OptionalUnion.InnerType(declared) is { } present)
        {
            var inner = OptionalUnion.InnerType(actual);
            var given = inner ?? actual;

            // An unconstrained parameter can close to a value type, where the optional has its own storage.
            if(tupleConversions is not null && inner is not null && present is TypeParameter && !tupleConversions.IsValue(present)
                && !tupleConversions.IsReference(ConversionRelation.Unrefined(inner)))
            {
                given = actual;
            }

            return !OptionalUnion.IsVoid(given) && Match(present, given, parameters, bounds, reading, tupleConversions);
        }

        // A function argument carries bindings in both directions: its RESULT names a parameter that
        // nothing else in the signature mentions -- `Apply(Func<TArgs..., TResult> f, params TArgs)`
        // has no other way to learn TResult -- and its own parameters match position for position
        // once a spread among them is skipped, that part being the pack binding's to make.
        if(DelegateShape.Of(declared) is { } declaredFunction && DelegateShape.Of(actual) is { } actualFunction)
        {
            var nested = reading is null ? null : reading with { Nested = true };
            var canReadTuple = Match(declaredFunction.ReturnType, actualFunction.ReturnType, parameters, bounds, nested, tupleConversions);

            if(declaredFunction.ParameterTypes.Count == actualFunction.ParameterTypes.Count)
            {
                for(var i = 0; i < declaredFunction.ParameterTypes.Count; i++)
                {
                    canReadTuple |= Match(declaredFunction.ParameterTypes[i], actualFunction.ParameterTypes[i], parameters, bounds, nested, tupleConversions);
                }
            }

            return canReadTuple;
        }

        if(declared is ITupleType pattern && actual is ITupleType tuple && pattern.ElementTypes.Count == tuple.ElementTypes.Count)
        {
            if(tupleConversions is not null)
            {
                for(var i = 0; i < pattern.ElementTypes.Count; i++)
                {
                    _ = Match(pattern.ElementTypes[i], tuple.ElementTypes[i], parameters, bounds, tupleConversions: tupleConversions);
                }
            }

            return true;
        }

        if(declared is not ConstructedType declaredConstructed)
        {
            return false;
        }

        // The argument's own construction, or the one its base chain reaches: `F<T>(Holder<T>)`
        // called with an IntHolder that conforms to Holder<int> learns T from that base.
        if(Construction(actual, declaredConstructed.Definition) is not { } actualConstructed
            || declaredConstructed.TypeArguments.Count != actualConstructed.TypeArguments.Count)
        {
            return false;
        }

        var canReadArgumentTuple = false;
        for(var i = 0; i < declaredConstructed.TypeArguments.Count; i++)
        {
            canReadArgumentTuple |= Match(
                declaredConstructed.TypeArguments[i], actualConstructed.TypeArguments[i], parameters, bounds,
                reading is { Closing: null } top ? top with { Closing = actualConstructed, Ordinal = i } : reading is null ? null : reading with { Nested = true }, tupleConversions);
        }

        return canReadArgumentTuple;
    }

    internal static ConstructedType? Construction(IMistType actual, IMistType definition)
    {
        var pending = new Queue<IMistType>();
        pending.Enqueue(actual);

        while(pending.Count > 0)
        {
            var current = pending.Dequeue();

            if(current is ConstructedType constructed && NamesOneType(constructed.Definition, definition))
            {
                return constructed;
            }

            foreach(var baseType in ConversionRelation.Bases(current))
            {
                pending.Enqueue(baseType);
            }
        }

        return null;
    }

    private static bool NamesOneType(IMistType left, IMistType right)
    {
        return left is DeclaredType declared && right is DeclaredType other
            ? DistinctDeclarations.NamesOneType(declared, other)
            : string.Equals(left.FullyQualifiedName, right.FullyQualifiedName, StringComparison.Ordinal);
    }

    private static List<IMistType>[] NewBounds(int count)
    {
        var bounds = new List<IMistType>[count];

        for(var i = 0; i < count; i++)
        {
            bounds[i] = [];
        }

        return bounds;
    }

    /// <summary>
    /// A parameter the method does not declare is the receiver's to close, not this call's, so it is
    /// passed over rather than refused -- including where the receiver was not constructed and so left
    /// it open. A dependent parameter keeps its first bound: the arguments after it are ordinary
    /// arguments against the closed parameter type, proven identical by Stage 5 rather than merged here
    /// (runtime-dependent-values Requirement 8.4).
    /// </summary>
    private static void Record(
        TypeParameter parameter, IMistType actual, IReadOnlyList<TypeParameter> parameters, List<IMistType>[] bounds)
    {
        var slot = Slot(parameter, parameters);
        if(slot < 0 || (parameter is { IsDependent: true, IsPack: false } && bounds[slot].Count > 0))
        {
            return;
        }

        Add(bounds[slot], actual);
    }

    private static void Add(List<IMistType> slot, IMistType actual)
    {
        if(!slot.Exists(bound => ReferenceEquals(bound, actual) || ConversionRelation.IsIdentity(bound, actual)))
        {
            slot.Add(actual);
        }
    }

    private static IMistType?[] Fix(
        IReadOnlyList<TypeParameter> parameters,
        List<IMistType>[] bounds,
        TypeInterner interner,
        out TypeArgumentConflict? conflict)
    {
        var fixedTypes = new IMistType?[bounds.Length];
        conflict = null;

        for(var i = 0; i < bounds.Length; i++)
        {
            if(bounds[i].Count == 0)
            {
                continue;
            }

            fixedTypes[i] = Dominant(bounds[i], interner);

            if(fixedTypes[i] is null)
            {
                conflict ??= new TypeArgumentConflict(parameters[i], bounds[i]);
            }
        }

        if(Array.Exists(bounds, slot => slot.Count == 0))
        {
            conflict = null;
        }

        return fixedTypes;
    }

    /// <summary>
    /// Judged by <see cref="ConversionClassifier"/>, not the relation selection ranks on: no answer here is a
    /// refusal, so it must rest on the classification Stage 5 refuses an argument on. A refined bound the rest
    /// reach only through its base is taken when no bound is reached freely, the predicate being the prover's
    /// to discharge. A common base or a union of the bounds is never invented; the caller states one
    /// (type-argument-inference Requirement 3).
    /// </summary>
    private static IMistType? Dominant(List<IMistType> bounds, TypeInterner interner)
    {
        return bounds.Find(candidate => bounds.TrueForAll(bound => ConversionClassifier.IsImplicit(bound, candidate, interner)))
            ?? bounds.Find(candidate => bounds.TrueForAll(
                bound => ConversionClassifier.IsImplicit(bound, ConversionRelation.Unrefined(candidate), interner)))
            ;
    }
}