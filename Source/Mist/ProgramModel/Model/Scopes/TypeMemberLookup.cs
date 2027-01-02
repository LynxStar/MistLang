using Mist.ProgramAnalysis.Rules;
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
internal static partial class TypeMemberLookup
{
    public static LookupResult Find(IMistType receiver, LookupRequest request)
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

        var candidates = new CandidateSet(type is TypeParameter);
        Gather(type, request, candidates);
        var result = candidates.Resolve(receiver);
        if(result is FieldResult found && ((type as NamedTupleType)?.Underlying ?? type as TupleType) is { } shape
            && shape.DeclaredIndex(found.Field, null) is { } index
            && shape.ElementTypes.Take(index).Any(element => element is SpreadType { Operand: TypeParameter { PackLength: null } }))
        {
            return found.AtTuplePosition(shape, index);
        }

        return result;
    }

    /// <summary>
    /// For a caller weighing candidates of its own alongside these. The whole base graph is walked,
    /// never stopping early, because shadowing cannot be decided until every depth has been seen --
    /// see <see cref="CandidateSet"/>.
    /// </summary>
    public static void Gather(MistType type, LookupRequest request, CandidateSet candidates)
    {
        MemberTraversal.Gather(type, request.Visibility != MemberVisibility.None, request.Permits(isStatic: false),
            new MemberTraversalAdapter(type, request, candidates));
    }

    internal static bool Searches(MemberType type, IMistType abstractBase)
    {
        return MemberTraversal.Searches(type, EntityDefinition(abstractBase));
    }

    private static MistType? EntityDefinition(IMistType edge)
    {
        return ((edge as ConstructedType)?.Definition ?? edge) as MistType;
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
            || SpreadProjectionName.IndexOf(stem, requested) is not { } index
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