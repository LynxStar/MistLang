using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Model.Scopes;

/// <summary>
/// Two callers ask the same question, differing only in what they already know. An unqualified name
/// reaches a <see cref="TypeScope"/> mid-walk and continues outward if this answers nothing; a
/// qualified <c>receiver.X</c> knows which type to ask and must not continue anywhere.
/// </summary>
internal static class TypeMemberLookup
{
    private readonly record struct Reach(
        MistType Type, int Depth, IReadOnlyList<ConstructedType> Path, IReadOnlyList<AbstractType> AbstractAncestors, bool FirstVisit);

    public static LookupResult Find(IMistType receiver, LookupRequest request, StorageAccess access = StorageAccess.Read)
    {
        if(((receiver as ConstructedType)?.Definition ?? receiver) is not MistType type)
        {
            return new NotFoundResult();
        }

        if(type is TupleNewtype { Shape: not null } tuple && request.Permits(isStatic: false)
            && TupleNewtypes.FindField(tuple, receiver as ConstructedType, request.Name) is { } field)
        {
            return new FieldResult(field, type, []);
        }

        if(type is ITupleType shape && access == StorageAccess.Read && request.Permits(isStatic: false)
            && SpreadProjectionName.TryGetIndex("Item", request.Name, out var position)
            && (shape.ElementTypes.Take(position - 1).Any(element => element is SpreadType)
                || (position < shape.ElementTypes.Count && shape.ElementTypes[position - 1] is SpreadType)
                || shape.ElementTypes.ElementAtOrDefault(position - 1) is SpreadType { Operand: TypeParameter { PackLength: 0 } }))
        {
            var tupleType = (shape as NamedTupleType)?.Underlying ?? (TupleType)shape;
            var elements = PackTupleElements.Positions(shape.ElementTypes)!;
            var expanded = ReferenceEquals(elements, shape.ElementTypes) ? tupleType : new TupleType(elements);
            if(elements.Count > 1 && elements.Take(position).Any(element => element is SpreadType { Operand: TypeParameter { PackLength: null } }))
            {
                var slot = new Field(request.Name, new TuplePositionType(expanded, position - 1), OwnershipKind.Unrestricted,
                    new MemberModifiers { Accessibility = Accessibility.Public });
                return new FieldResult(slot, type, []) { TuplePosition = (expanded, position - 1) };
            }

            return position > elements.Count
                ? new NotFoundResult()
                : new FieldResult(expanded.PositionalFields[position - 1], type, []) { TuplePosition = (expanded, position - 1) };
        }

        var candidates = new CandidateSet(type is TypeParameter);
        Gather(type, request, candidates);
        return candidates.Resolve(receiver);
    }

    /// <summary>
    /// For a caller weighing candidates of its own alongside these. The whole base graph is walked,
    /// never stopping early, because shadowing cannot be decided until every depth has been seen --
    /// see <see cref="CandidateSet"/>.
    /// </summary>
    public static void Gather(MistType type, LookupRequest request, CandidateSet candidates)
    {
        var queue = new Queue<Reach>();
        var seen = new HashSet<MistType>();
        List<IMistType>? closings = type is ConcreteType or TypeParameter && (type is TypeParameter || request.Permits(isStatic: false)) ? [] : null;

        queue.Enqueue(new Reach(type, 0, [], [], FirstVisit: true));
        _ = seen.Add(type);

        while(queue.Count > 0)
        {
            var reach = queue.Dequeue();
            if(reach.FirstVisit)
            {
                AddTypeNames(reach.Type, request, reach.Depth, reach.Path, candidates);
            }

            // No member answers a request for a type, so one is no reason to project any.
            if(request.Visibility != MemberVisibility.None || reach.Type is not MemberType { OwesDeclarations: true })
            {
                if(reach.FirstVisit)
                {
                    AddState(reach.Type, request, reach.Depth, reach.Path, candidates, type);
                }

                var methods = reach.FirstVisit || type is TypeParameter ? request : request with { Visibility = MemberVisibility.InstanceOnly };
                AddMethods(reach.Type, methods, reach.Depth, reach.Path, candidates);
            }

            EnqueueBases(reach, queue, seen, closings, request.ResolveBase);
        }
    }

    /// <summary>
    /// A CONSTRUCTED base is walked through its definition, where members are declared, and the
    /// construction is recorded on the path for the caller to substitute through -- see
    /// <see cref="FieldResult.BaseConstructions"/>.
    /// <para>
    /// A TYPE PARAMETER's nominal constraints are its bases: they are the whole of what is known about
    /// it, so they are exactly what a member access on one may see.
    /// </para>
    /// </summary>
    private static void EnqueueBases(
        Reach reach, Queue<Reach> queue, HashSet<MistType> seen, List<IMistType>? closings,
        Func<MistType, MistType?>? resolveBase)
    {
        var type = reach.Type;
        if(type is AbstractType abstractType && closings is not null)
        {
            reach = reach with { AbstractAncestors = [.. reach.AbstractAncestors, abstractType] };
        }

        if(type is EnumType { AmbientBase: { } enumBase } && enumBase() is MistType runtimeBase)
        {
            Enqueue(runtimeBase, reach, queue, seen, closings);
        }

        if(type is ConcreteType or Newtype
            && ((type as ConcreteType)?.BaseType ?? resolveBase?.Invoke(type)) is { } concreteBase)
        {
            Enqueue(concreteBase, reach, queue, seen, closings);
        }

        if(type is MemberType memberType)
        {
            foreach(var abstractBase in memberType.BaseAbstractTypes.Where(abstractBase => Searches(memberType, abstractBase)))
            {
                Enqueue(abstractBase, reach, queue, seen, closings);
            }
        }

        if(type is TypeParameter typeParameter)
        {
            foreach(var constraint in typeParameter.ConstraintsList)
            {
                if(constraint is TypeConstraint { ConstraintType: MistType constraintType })
                {
                    Enqueue(constraintType, reach, queue, seen, closings);
                }
            }
        }

        // A newtype forwards its source's members, so the source walks as a base does --
        // which is also what hides the source's private members, exactly as a base's are.
        // The newtype stays nominally distinct; only member LOOKUP reaches through.
        if(type is Newtype { SourceType: MistType newtypeSource })
        {
            Enqueue(newtypeSource, reach, queue, seen, closings);
        }
    }

    /// <summary>
    /// C# finds a class's members in the class and its bases, never in its interfaces, and a projected
    /// CLR class or struct already carries every member it makes accessible. A projected interface's
    /// member that such a type implements only explicitly is therefore no member of it, so lookup does
    /// not enter a projected interface from a projected concrete type.
    /// </summary>
    internal static bool Searches(MemberType type, IMistType abstractBase)
    {
        return !(type is ConcreteType
            && type.Assembly.Kind == MistAssemblyKind.Ambient
            && ((abstractBase as ConstructedType)?.Definition ?? abstractBase) is MistType { Assembly.Kind: MistAssemblyKind.Ambient });
    }

    private static void Enqueue(
        MistType baseType, Reach reach, Queue<Reach> queue, HashSet<MistType> seen, List<IMistType>? closings)
    {
        var constructed = baseType as ConstructedType;

        if((constructed?.Definition ?? baseType) is not MistType definition)
        {
            return;
        }

        var firstVisit = seen.Add(definition);
        if(closings is not null && constructed is not null && definition is AbstractType abstractType)
        {
            if(reach.AbstractAncestors.Contains(abstractType))
            {
                return;
            }

            // Slot matching needs each closed signature before the overload set collapses repeated declarations.
            var closing = TypeSubstitution.Empty.ThroughPath(reach.Path, interner: null).Apply(constructed, interner: null);
            if(closings.Exists(other => ContextKeys.Same(other, closing)
                && !SlotIdentity.Compares(other, closing)))
            {
                return;
            }

            closings.Add(closing);
        }
        else if(!firstVisit)
        {
            return;
        }

        queue.Enqueue(new Reach(definition, reach.Depth + 1,
            constructed is null ? reach.Path : [.. reach.Path, constructed], reach.AbstractAncestors, firstVisit));
    }

    /// <summary>
    /// Type parameters and abstract slots come from depth 0 only: a base's type parameters are bound
    /// by the base's own declaration, and the one in scope is the deriving type's. The one name a base's
    /// parameter answers at any depth is a dependent parameter read through an instance,
    /// <c>ring.Capacity</c>, which is the value the instance's type was closed with and so is met through
    /// the construction on the path, as the static read <see cref="AddValueProperties"/> offers is.
    /// </summary>
    private static void AddTypeNames(
        MistType type, LookupRequest request, int depth, IReadOnlyList<ConstructedType> path, CandidateSet candidates)
    {
        foreach(var nested in type.NestedTypes)
        {
            if(nested.Name == request.Name && IsVisible(AccessibilityOf(nested), depth))
            {
                candidates.Add(new TypeResult(nested, path), depth);
            }
        }

        // A clone's body is its source's syntax, naming the source's parameters, which CloneScope answers;
        // the clone's own are named only by its newtype declaration.
        if(NamesParameters(type) is { } generic)
        {
            var lexical = depth == 0 && !ProjectsInstead(type, request);

            foreach(var typeParameter in generic.TypeParametersList)
            {
                if(typeParameter.Name != request.Name)
                {
                    continue;
                }

                if(lexical)
                {
                    candidates.Add(new TypeResult(typeParameter), depth);
                }
                else if(IsSlotRead(typeParameter, request))
                {
                    candidates.Add(new TypeResult(typeParameter, path), depth);
                }
            }
        }

        if(depth != 0)
        {
            return;
        }

        if(type is AbstractType abstractType)
        {
            foreach(var slot in abstractType.TypeSlotsList)
            {
                if(slot.Name == request.Name)
                {
                    candidates.Add(new TypeResult(slot), depth);
                }
            }
        }
    }

    private static void AddState(
        MistType type,
        LookupRequest request,
        int depth,
        IReadOnlyList<ConstructedType> path,
        CandidateSet candidates,
        MistType asking)
    {
        foreach(var field in FieldsOf(type))
        {
            if(field.Name == request.Name && Admits(field.Modifiers, request, depth))
            {
                candidates.Add(new FieldResult(field, type, path), depth);
            }
        }

        if(type is MemberType memberType)
        {
            foreach(var property in memberType.PropertiesList)
            {
                if(property.Name == request.Name && property.ImplementedClosing is null && Admits(property.Modifiers, request, depth))
                {
                    candidates.Add(new PropertyResult(property, type, path), depth);
                }
            }
        }

        AddFixedArityProjections(type, request, candidates, depth, path);
        AddValueProperties(type, request, candidates, depth, path, asking);

        // An enum variant is named through the enum type, never through an instance, so it answers
        // to the same request a static member does.
        if(type is EnumType enumType && request.Permits(isStatic: true))
        {
            foreach(var member in enumType.MembersList)
            {
                if(member.Name == request.Name)
                {
                    candidates.Add(new EnumMemberResult(member, enumType), depth);
                }
            }
        }
    }

    /// <summary>
    /// The projections a spread member has while its pack is still OPEN, which is possible exactly
    /// when the pack's domain fixes an arity: <c>Type[2]:TShapes</c> has two elements whatever they
    /// turn out to be, so <c>Shape1</c> is nameable inside the declaration though its type is not
    /// yet known. A pack of unknown length has no projections here -- there is no count to bound
    /// them by -- and gets them per construction instead.
    /// </summary>
    private static void AddFixedArityProjections(
        MistType type, LookupRequest request, CandidateSet candidates, int depth, IReadOnlyList<ConstructedType> path)
    {
        foreach(var field in FieldsOf(type))
        {
            if(ProjectedElement(field.Type, field.Name, request.Name) is { } element)
            {
                candidates.Add(
                    new FieldResult(
                        new Field(request.Name, element, field.Ownership, field.Modifiers)
                        {
                            StorageSource = field,
                            StorageElementIndex = element.Index,
                        }, type, path),
                    depth);
            }
        }

        if(type is not MemberType memberType)
        {
            return;
        }

        foreach(var property in memberType.PropertiesList)
        {
            if(ProjectedElement(property.Type, property.Name, request.Name) is { } element)
            {
                candidates.Add(
                    new PropertyResult(
                        new Property(request.Name, element, property.Modifiers)
                        {
                            DeclaringType = property.DeclaringType,
                            StorageSource = property,
                            StorageElementIndex = element.Index,
                            Getter = property.Getter,
                            Setter = property.Setter,
                        },
                        type, path),
                    depth);
            }
        }
    }

    /// <summary>
    /// The value a dependent parameter projects, met by a qualified name on the type or any type
    /// deriving from it, and unqualified only from a deriving type, the declaring type's own body, with
    /// every type nested in it, reading the parameter itself.
    /// </summary>
    private static void AddValueProperties(
        MistType type, LookupRequest request, CandidateSet candidates, int depth, IReadOnlyList<ConstructedType> path, MistType asking)
    {
        if(type is not IHasTypeParameters generic || !request.Permits(isStatic: true)
            || (!request.IsQualified && (depth == 0 || IsWrittenInside(asking, type))))
        {
            return;
        }

        foreach(var parameter in generic.TypeParametersList)
        {
            if(parameter.ValueProperty is { } property && property.Name == request.Name
                && !(IsSlotRead(parameter, request) && NamesParameters(type) is not null))
            {
                candidates.Add(new PropertyResult(property, type, path), depth);
            }
        }
    }

    private static bool IsWrittenInside(MistType type, MistType declaring)
    {
        for(var outer = (type as ConcreteType)?.CloneSource?.DeclaringType ?? type.DeclaringType; outer is not null; outer = outer.DeclaringType)
        {
            if(ReferenceEquals(outer, declaring))
            {
                return true;
            }
        }

        return false;
    }

    private static IHasTypeParameters? NamesParameters(MistType type)
    {
        return type is ConcreteType { CloneSource: not null } ? null : type as IHasTypeParameters;
    }

    private static bool ProjectsInstead(MistType type, LookupRequest request)
    {
        return request.IsQualified
            && request.Visibility != MemberVisibility.None
            && type is MemberType { Modifiers.IsIntrinsic: false };
    }

    private static bool IsSlotRead(TypeParameter parameter, LookupRequest request)
    {
        return request.IsQualified && request.Permits(isStatic: false) && parameter is { IsDependent: true, IsPack: false };
    }

    private static PackElementType? ProjectedElement(IMistType declared, string stem, string requested)
    {
        if(declared is not TupleType { ElementTypes: [SpreadType spread] }
            || spread.Operand is not TypeParameter { PackLength: { } length } pack
            || !SpreadProjectionName.TryGetIndex(stem, requested, out var index)
            || index > length)
        {
            return null;
        }

        return pack.ElementAt(index - 1);
    }

    /// <summary>
    /// A tuple's synthesized element fields are how <c>Item1</c> and a named element are reached.
    /// </summary>
    private static IReadOnlyList<Field> FieldsOf(MistType type)
    {
        return type switch
        {
            TupleNewtype => [],
            ConcreteType concrete => concrete.FieldsList,
            TupleType tuple => tuple.PositionalFields,
            NamedTupleType named => named.Fields,
            AnonymousType anonymous => anonymous.Fields,
            Newtype { ValueField: { } valueField } => [valueField],
            _ => [],
        };
    }

    /// <summary>
    /// Constructors, operators and cast operators are excluded by construction: they live in their own
    /// lists because they are not reached by name.
    /// </summary>
    private static void AddMethods(
        MistType type,
        LookupRequest request,
        int depth,
        IReadOnlyList<ConstructedType> path,
        CandidateSet candidates)
    {
        if(type is not MemberType memberType)
        {
            return;
        }

        var group = new List<Method>();
        foreach(var method in memberType is ConcreteType { DerivedClone: { } derived } ? memberType.MethodsList.Append(derived) : memberType.MethodsList)
        {
            if(method.Name == request.Name && method.ImplementedClosing is null && Admits(method.Modifiers, request, depth))
            {
                group.Add(method);
            }
        }

        if(group.Count == 0)
        {
            return;
        }

        Dictionary<Method, IReadOnlyList<ConstructedType>>? paths = null;

        if(path.Count > 0)
        {
            paths = new Dictionary<Method, IReadOnlyList<ConstructedType>>(ReferenceEqualityComparer.Instance);

            foreach(var method in group)
            {
                paths[method] = path;
            }
        }

        candidates.Add(new MethodGroupResult(group, paths), depth);
    }

    private static bool Admits(MemberModifiers modifiers, LookupRequest request, int depth)
    {
        return request.Permits(modifiers.IsStatic) && IsVisible(modifiers.Accessibility, depth);
    }

    /// <summary>
    /// Only an inherited private member is hidden here. <see cref="AccessibilityAnalyzer"/> judges every
    /// other restriction, on the member lookup found.
    /// </summary>
    private static bool IsVisible(Accessibility accessibility, int depth)
    {
        return depth == 0 || accessibility != Accessibility.Private;
    }

    /// <summary>
    /// A switch because <c>Modifiers</c> is declared independently on each kind that has one, with
    /// no base or interface in common. Kinds that cannot carry modifiers -- type parameters, slots,
    /// and the structural types -- are public, since nothing about them is hideable.
    /// </summary>
    private static Accessibility AccessibilityOf(MistType type)
    {
        return type switch
        {
            MemberType memberType => memberType.Modifiers.Accessibility,
            TypeAlias alias => alias.Modifiers.Accessibility,
            Newtype newtype => newtype.Modifiers.Accessibility,
            EnumType enumType => enumType.Modifiers.Accessibility,
            _ => Accessibility.Public,
        };
    }
}