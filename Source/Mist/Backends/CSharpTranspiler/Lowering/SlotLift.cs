using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// How an associated type slot is spelled in C#, which has no abstract nested type. A slot with no
/// type parameters of its own LIFTS to a type parameter on the emitted interface, and the
/// implementor's base list passes the nested type filling it. A PARAMETERIZED slot on the interface
/// would need a higher-kinded parameter, so it erases to its bound. A generic method can lift a
/// particular application from its signature because that application stands for one type.
/// <para>
/// A lifted parameter is named for its slot rather than being prefixed, so a slot-typed member is
/// emitted through <see cref="Emitter.TypeNameEmitter"/>'s ordinary type-parameter path, with no
/// rewrite at each position a type can occupy, and the parameter shadows an outer type of the same
/// name as the slot does in Mist.
/// </para>
/// </summary>
internal static class SlotLift
{
    /// <summary>
    /// The slots that become type parameters on the emitted interface: the abstract's own in
    /// declaration order, then those of every abstract it inherits in reach order. That order is the
    /// whole agreement between the declaration and its implementors' base lists. An inherited slot
    /// is lifted again because C# gives a derived interface no parameter of its base's; it is named
    /// once because <see cref="TypeSlots.Filler"/> matches a filler by name, so two same-named slots
    /// from different contracts can only ever be filled by one nested type, and an own slot shadows
    /// an inherited one as it does in Mist's scope.
    /// </summary>
    public static IReadOnlyList<TypeSlot> Lifted(IMistType type)
    {
        if(Definition(type) is not AbstractType abstractType || ClrProjection.Projects(abstractType))
        {
            return [];
        }

        var lifted = new List<TypeSlot>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        Collect(abstractType, lifted, names);

        foreach(var (_, inherited, _) in AbstractInheritance.Reached(abstractType.BaseAbstractTypes, interner: null))
        {
            if(!ClrProjection.Projects(inherited))
            {
                Collect(inherited, lifted, names);
            }
        }

        return lifted;
    }

    private static void Collect(AbstractType abstractType, List<TypeSlot> lifted, HashSet<string> names)
    {
        foreach(var slot in abstractType.TypeSlotsList)
        {
            if(slot.TypeParametersList.Count == 0 && names.Add(MistType.StripArity(slot.Name)))
            {
                lifted.Add(slot);
            }

            if(SlotOptionals.Lifted(slot) is { } optional && names.Add(optional.Name))
            {
                lifted.Add(optional);
            }
        }
    }

    public static IEnumerable<IMistType> Reached(MemberType type)
    {
        return type is ConcreteType concrete
            ? AbsorbedAbstracts.Declared(concrete).Concat(AbsorbedAbstracts.Conformances(concrete).Select(conformance => conformance.AbstractType))
            : type.BaseAbstractTypes;
    }

    public static IReadOnlyList<AssociatedType> Synthesized(IReadOnlyList<TypeParameter> typeParameters)
    {
        return [.. typeParameters.SelectMany(Through)];
    }

    /// <summary>
    /// What the C# declaration of a generic type carries for the slots its own parameters reach, each construction
    /// passing <see cref="Fillers"/> in the same order. A method nested in the type synthesizes its own beside them.
    /// </summary>
    public static IReadOnlyList<AssociatedType> Synthesized(IMistType definition)
    {
        return definition is MemberType { TypeParametersList: { Count: > 0 } parameters } ? Synthesized(parameters) : [];
    }

    public static IEnumerable<AssociatedType> Forwarded(IReadOnlyList<TypeParameter> promised, IReadOnlyList<TypeParameter> required)
    {
        var substitution = TypeSubstitution.ForParameters(required, promised);
        foreach(var (contract, answer) in promised.Zip(required))
        {
            var available = Through(contract).ToList();
            foreach(var slot in Through(answer))
            {
                if(slot.Arguments.Count > 0)
                {
                    yield return (AssociatedType)substitution.Apply(slot, interner: null);
                    continue;
                }

                var index = SuppliedIndex(contract, slot.Slot, available);
                yield return index >= 0 ? available[index] : slot;
            }
        }
    }

    private static int SuppliedIndex(TypeParameter receiver, TypeSlot slot, List<AssociatedType> available)
    {
        var index = available.FindIndex(type => ReferenceEquals(type.Slot, slot));
        if(index < 0 && InheritedArgument(receiver, slot) is { } lifted)
        {
            return available.FindIndex(type => ReferenceEquals(type.Slot, lifted));
        }

        return index;
    }

    private static TypeSlot? InheritedArgument(TypeParameter contract, TypeSlot slot)
    {
        foreach(var constraint in contract.ConstraintsList.OfType<TypeConstraint>())
        {
            if(Definition(constraint.ConstraintType) is AbstractType root
                && AbstractInheritance.Reached([constraint.ConstraintType], interner: null)
                    .Any(reached => ReferenceEquals(reached.Definition, slot.DeclaringType))
                && Argument(slot, root) is TypeSlot lifted)
            {
                return lifted;
            }
        }

        return null;
    }

    public static string Name(AssociatedType type)
    {
        var available = Through(type.Receiver).ToList();
        var index = type.Arguments.Count == 0 ? SuppliedIndex(type.Receiver, type.Slot, available)
            : available.FindIndex(slot => ConversionRelation.IsIdentity(slot, type));
        var name = $"__associated_{Level(type.Receiver)}{type.Receiver.Ordinal}_{(index >= 0 ? index : available.Count)}";
        var methodParameters = type.Receiver.DeclaringMethod?.TypeParametersList ?? [];
        var outerParameters = (type.Receiver.DeclaringType as IHasTypeParameters)?.TypeParametersList ?? [];
        while(methodParameters.Concat(outerParameters).Any(parameter => DependentCarrierNames.Parameter(parameter) == name))
        {
            name += "_";
        }

        return name;
    }

    private static string Level(TypeParameter receiver)
    {
        if(receiver.DeclaringMethod is not null || receiver.DeclaringType is not { } owner)
        {
            return "";
        }

        var depth = 0;
        while(owner.DeclaringType is { } outer)
        {
            owner = outer;
            depth++;
        }

        return $"type{depth}_";
    }

    public static IMistType Constraint(IMistType constraintType, TypeParameter? receiver = null)
    {
        var lifted = Lifted(constraintType);
        if(lifted.Count == 0)
        {
            return constraintType;
        }

        var arguments = new List<IMistType>();
        if(constraintType is ConstructedType constructed)
        {
            arguments.AddRange(constructed.TypeArguments);
        }

        foreach(var slot in lifted)
        {
            arguments.Add(receiver is null ? slot : TypeSlots.Reference(receiver, slot, constraintType, [], interner: null));
        }

        return new ConstructedType(Definition(constraintType), arguments);
    }

    public static IReadOnlyList<IMistType> Fillers(
        IReadOnlyList<IMistType> typeArguments, IReadOnlyList<TypeParameter> typeParameters)
    {
        var fillers = new List<IMistType>();
        TypeSubstitution? substitution = null;

        for(var index = 0; index < typeParameters.Count; index++)
        {
            if(typeParameters[index].IsPack)
            {
                continue;
            }

            foreach(var type in Through(typeParameters[index]))
            {
                if(type.Arguments.Count > 0)
                {
                    substitution ??= TypeSubstitution.ForParameters(typeParameters, typeArguments);
                    fillers.Add(substitution.Apply(type, interner: null));
                }
                else
                {
                    fillers.Add(index < typeArguments.Count ? CloseArgument(type, typeArguments[index]) ?? type.Slot : type.Slot);
                }
            }
        }

        return fillers;
    }

    private static IMistType? CloseArgument(AssociatedType type, IMistType receiver)
    {
        if(receiver is not TypeParameter parameter)
        {
            return TypeSlots.Close(type, receiver, [], interner: null);
        }

        var available = Through(parameter).ToList();
        var index = SuppliedIndex(parameter, type.Slot, available);
        return index >= 0 ? available[index] : null;
    }

    private static IEnumerable<AssociatedType> Through(TypeParameter receiver)
    {
        var seen = new HashSet<TypeSlot>(ReferenceEqualityComparer.Instance);
        foreach(var constraint in receiver.ConstraintsList.OfType<TypeConstraint>())
        {
            foreach(var slot in Lifted(constraint.ConstraintType))
            {
                if(seen.Add(slot))
                {
                    var closing = AbstractInheritance.Reached([constraint.ConstraintType], interner: null)
                        .First(reached => ReferenceEquals(reached.Definition, slot.DeclaringType)).Type;
                    yield return TypeSlots.Reference(receiver, slot, closing, [], interner: null);
                }
            }
        }

        foreach(var applied in AppliedSlotLifts.Through(receiver))
        {
            yield return applied;
        }
    }

    /// <summary>
    /// The base-list entry for <paramref name="abstractRef"/> as reached from
    /// <paramref name="conformer"/>, with the argument for each lifted slot appended to whatever type
    /// arguments were already written: the filler a concrete conformer declares, or the same-named
    /// parameter a derived abstract lifted for itself. Null when the abstract lifts nothing, or when
    /// an argument is missing, which the conformance rule has already refused, leaving the entry as
    /// written.
    /// </summary>
    public static IMistType? Base(IMistType abstractRef, MemberType conformer)
    {
        var lifted = Lifted(abstractRef);
        if(lifted.Count == 0)
        {
            return null;
        }

        var arguments = new List<IMistType>();
        if(abstractRef is ConstructedType constructed)
        {
            arguments.AddRange(constructed.TypeArguments);
        }

        foreach(var slot in lifted)
        {
            if(Argument(slot, conformer) is not { } argument)
            {
                return null;
            }

            arguments.Add(argument);
        }

        return new ConstructedType(Definition(abstractRef), arguments);
    }

    public static TypeSubstitution? Filling(AbstractType definition, ConcreteType conformer)
    {
        return Lifted(definition).Count == 0 ? null
            : TypeSlots.Closing(conformer, AbstractInheritance.Reached([definition], interner: null).Select(reached => reached.Definition));
    }

    /// <summary>
    /// The slots that share one lifted parameter of <paramref name="type"/>, which one filler answers and so is bound by
    /// them all. An inherited slot's constraint is written over the type parameters of the abstract that declares it, so
    /// it is spelled once for each closing <paramref name="type"/> inherits that abstract at.
    /// </summary>
    public static IEnumerable<(TypeSlot Slot, TypeSubstitution Closing)> Sharing(AbstractType type, TypeSlot slot)
    {
        return type.TypeSlotsList.Select(own => (Slot: own, Closing: TypeSubstitution.Empty))
            .Concat(AbstractInheritance.Reached(type.BaseAbstractTypes, interner: null)
                .SelectMany(reached => reached.Definition.TypeSlotsList.Select(inherited => (Slot: inherited, Closing: reached.Substitution))))
            .Where(each => ReferenceEquals(each.Slot, slot) || Shares(each.Slot, slot));
    }

    public static IReadOnlyList<AssociatedType> AtEachClosing(AssociatedType type)
    {
        return type.Arguments.Count > 0 ? [type]
            : [.. type.Receiver.ConstraintsList.OfType<TypeConstraint>()
                .Select(constraint => AbstractInheritance.Reached([constraint.ConstraintType], interner: null)
                    .SelectMany(reached => reached.Definition.TypeSlotsList.Select(slot => (Slot: slot, Closing: reached.Type))).ToList())
                .Where(slots => slots.Exists(each => ReferenceEquals(each.Slot, type.Slot)))
                .SelectMany(slots => slots.Where(each => ReferenceEquals(each.Slot, type.Slot) || Shares(each.Slot, type.Slot)))
                .OrderBy(each => !ReferenceEquals(each.Slot, type.Slot))
                .Select(each => TypeSlots.Reference(type.Receiver, each.Slot, each.Closing, [], interner: null))];
    }

    private static bool Shares(TypeSlot other, TypeSlot slot)
    {
        return other.TypeParametersList.Count == 0 && slot.TypeParametersList.Count == 0 && slot.Optional is null
            && MistType.StripArity(other.Name) == MistType.StripArity(slot.Name)
            && other.DeclaringType is AbstractType declaring && !ClrProjection.Projects(declaring);
    }

    private static IMistType? Argument(TypeSlot slot, MemberType conformer)
    {
        if(conformer is not AbstractType)
        {
            return Filler(slot, conformer);
        }

        var name = MistType.StripArity(slot.Name);
        return Lifted(conformer).FirstOrDefault(own => MistType.StripArity(own.Name) == name);
    }

    public static IMistType? Erased(IMistType type, TypeInterner? interner = null)
    {
        if(type is AssociatedType { Arguments.Count: > 0 } associated)
        {
            return associated.ConstraintsList.OfType<TypeConstraint>()
                .FirstOrDefault(constraint => Definition(constraint.ConstraintType) is AbstractType)?.ConstraintType;
        }

        return TypeSlots.Bound(type, interner);
    }

    /// <summary>
    /// A signature spells an application of a parameterized slot as its bound, so what that bound names has to be interned
    /// for its carriers and copies to be emitted. A bound names only slots declared before its own, which ends the walk.
    /// </summary>
    public static void InternBounds(TypeInterner interner)
    {
        var pending = new Queue<ConstructedType>(interner.ConstructedTypes.Where(type => type.Definition is TypeSlot));
        var seen = new HashSet<ConstructedType>(ReferenceEqualityComparer.Instance);
        while(pending.TryDequeue(out var application))
        {
            if(!seen.Add(application) || Erased(application, interner) is not { } bound)
            {
                continue;
            }

            foreach(var nested in Applications(bound))
            {
                pending.Enqueue(nested);
            }
        }
    }

    private static IEnumerable<ConstructedType> Applications(IMistType type)
    {
        return type switch
        {
            ConstructedType constructed => (constructed.Definition is TypeSlot ? [constructed] : Enumerable.Empty<ConstructedType>())
                .Concat(constructed.TypeArguments.SelectMany(Applications)),
            UnionType union => union.Constituents.SelectMany(Applications),
            ITupleType tuple => tuple.ElementTypes.SelectMany(Applications),
            FunctionType function => function.ParameterTypes.Append(function.ReturnType).SelectMany(Applications),
            RefinedType refined => Applications(refined.BaseType),
            _ => [],
        };
    }

    public static TypeSubstitution? BoundClosing(IMistType type, IMistType declarer)
    {
        return ErasesResult(type) ? TypeSubstitution.ForReceiver(declarer as ConstructedType) : null;
    }

    public static bool ErasesResult(IMistType type)
    {
        return Erased(OptionalUnion.InnerType(type) ?? type) is not null;
    }

    /// <summary>
    /// Separate from <see cref="Erased"/> so the report happens once per declaration rather than once
    /// per use, and so a slot used nowhere is still refused.
    /// </summary>
    public static void ReportUnboundedParameterized(MemberType type, DiagnosticBag diagnostics)
    {
        if(type is not AbstractType abstractType)
        {
            return;
        }

        foreach(var slot in abstractType.TypeSlotsList)
        {
            if(slot.TypeParametersList.Count > 0 && TypeSlots.BoundConstraint(slot) is null)
            {
                Report(BackendDiagnostics.UnboundedParameterizedTypeSlot, type, diagnostics,
                    DiagnosticSnapshot.Type(type), new NameValue(MistType.StripArity(slot.Name)));
            }
        }
    }

    private static IMistType? Filler(TypeSlot slot, MemberType conformer)
    {
        return TypeSlots.Filler(slot, conformer);
    }

    private static void Report(
        MistDiagnostic descriptor,
        MemberType type,
        DiagnosticBag diagnostics,
        params SlotValue[] arguments)
    {
        if(type.DeclarationNode is { } node)
        {
            diagnostics.ReportAtNodeTyped(descriptor, node, null, arguments);
            return;
        }

        diagnostics.ReportTyped(descriptor, new ExternalLocation(type.Assembly.Name, type.FullyQualifiedName), arguments);
    }

    public static IMistType Definition(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }
}