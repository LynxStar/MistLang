using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction;

/// <summary>
/// Whether a type has a default an instance can be built from. A union with void defaults to void, an
/// intrinsic to what C# says, an enum to its marked variant; a class or struct defaults to an
/// instance the emitter synthesizes, which exists only when the type states a zero -- a default block,
/// or no instance constructor of its own, a declared one being construction however few parameters it
/// takes -- its base has a default, which the derived default starts from without running any base
/// constructor, and every slot of <see cref="InstanceStorage"/> has an answer. A construction of a
/// generic class or struct answers as its definition does with its arguments substituted, and a
/// construction of an intrinsic definition has none. A DECLARATION is judged for some arguments, every
/// type parameter taken to have a zero, since its refusal, its factory and the purity of its
/// initializers serve every instantiation; a use is judged for its own arguments, where a type
/// parameter has a zero only under <c>where T : default</c>. A definition whose default needs its own
/// definition's default again is infinitely deep for every argument, so there is no instance to build,
/// and deciding that on definitions before expanding any instantiation is what makes expansion end.
/// </summary>
internal static class Defaultability
{
    /// <summary>
    /// Never true of a refinement, although storage of one starts from its base's zero: there
    /// DefaultabilityAnalyzer asks the predicate whether it admits that zero, and nothing asks it for a
    /// <c>default</c> of the refinement or a <c>default</c> constraint closed over one. A tuple holding a
    /// refinement answers for the base's zero too, so a rule asks StorageDefaults, which holds it against the predicate.
    /// </summary>
    public static bool HasDefault(IMistType type)
    {
        return type is not RefinedType && HasZero(type, assumed: false);
    }

    public static bool HasImplicitConstructor(IMistType type)
    {
        var definition = (type as ConstructedType)?.Definition ?? type;

        if(definition is not ConcreteType concrete || NeedsSentinel(concrete))
        {
            return false;
        }

        if(concrete.IsIntrinsic || concrete.Assembly.Kind == MistAssemblyKind.Ambient || HasDefault(type))
        {
            return true;
        }

        var baseDefinition = (concrete.BaseType as ConstructedType)?.Definition ?? concrete.BaseType;
        var substitution = TypeSubstitution.ForReceiver(type as ConstructedType);
        return (baseDefinition is ConcreteType { IsIntrinsic: true } or ConcreteType { Assembly.Kind: MistAssemblyKind.Ambient } || BuildsStandardBase(baseDefinition))
            && InstanceStorage.Of(concrete).All(slot => CanDefault(concrete, slot, substitution, assumed: false));
    }

    // No Standard class with a parameterless constructor asks its deriving class to state one.
    private static bool BuildsStandardBase(IMistType? definition)
    {
        return definition is ClassType { Assembly.Kind: MistAssemblyKind.Standard } standard
            && standard.ConstructorsList.Exists(constructor => constructor is { ParametersList.Count: 0, Modifiers: { IsStatic: false, Accessibility: Accessibility.Public } });
    }

    public static bool IsDefaultable(MemberType type)
    {
        return type is ConcreteType concrete && IsDefaultable(concrete, TypeSubstitution.Empty, assumed: true);
    }

    public static bool StorageHasDefault(ConcreteType type, InstanceStorage slot)
    {
        return CanDefault(type, slot, TypeSubstitution.Empty, assumed: true);
    }

    public static ConcreteType? DeclarationOf(IMistType type)
    {
        return (type is ConstructedType constructed ? constructed.Definition : type) as ConcreteType is { IsIntrinsic: false } declaration
            ? declaration
            : null;
    }

    public static IReadOnlyList<TypeParameter> ZeroNeeded(ConcreteType declaration)
    {
        var needed = Needed(declaration, new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance));

        return InScope(declaration).SelectMany(parameter => ZeroesOf(parameter, needed)).ToList();
    }

    /// <summary>
    /// What a declared parameter contributes to <see cref="ZeroNeeded"/>: itself, or for a pack each
    /// element storage is typed by (<c>TArgs[0]</c>), in index order. A pack has no zero of its own;
    /// its elements are closed separately, so each owes one separately.
    /// </summary>
    private static IEnumerable<TypeParameter> ZeroesOf(TypeParameter parameter, HashSet<TypeParameter> needed)
    {
        return needed.Contains(parameter) && !parameter.IsPack
            ? [parameter]
            : needed.OfType<PackElementType>().Where(element => ReferenceEquals(element.Pack, parameter)).OrderBy(element => element.Index);
    }

    public static bool IsDefaultConstrained(TypeParameter parameter)
    {
        return parameter.ConstraintsList.Exists(constraint => constraint is KeywordConstraint { Kind: TypeParameterConstraintKind.Default });
    }

    public static bool NeedsSentinel(ConcreteType type)
    {
        return type.ConstructorsList.Exists(c => !c.Modifiers.IsStatic);
    }

    public static bool StatesAZero(ConcreteType type)
    {
        return type.DefaultBlock is not null || !NeedsSentinel(type);
    }

    public static IEnumerable<InstanceStorage> StorageWithoutDefault(ConcreteType type)
    {
        return InstanceStorage.Of(type).Where(slot => !IsUndecided(slot.Type) && !StorageHasDefault(type, slot));
    }

    public static bool StartsFromZero(ConcreteType type, InstanceStorage slot)
    {
        return BlockEntry(type, slot) is null && slot.Initializer is null;
    }

    public static MemberType? AnsweredThrough(ConcreteType type, InstanceStorage slot)
    {
        return BlockEntry(type, slot) switch
        {
            DefaultBindingEntry binding => Declared(binding.BoundType),
            null when slot.Initializer is null => Declared(Unrefined(slot.Type)),
            _ => null,
        };
    }

    public static IMistType? BaseWithoutDefault(ConcreteType type)
    {
        return type.BaseType is { } baseType
            && DeclarationOf(baseType) is { Assembly.Kind: not MistAssemblyKind.Ambient } declared && !BuildsStandardBase(declared)
            && !BaseHasDefault(type, TypeSubstitution.Empty, assumed: true)
            ? baseType
            : null;
    }

    public static bool IsUndecided(IMistType type)
    {
        return type is TypeParameter or SpreadType or PackElementType
            || (type is TupleType tuple && tuple.ElementTypes.Any(IsUndecided));
    }

    public static IEnumerable<Field> InstanceFields(ConcreteType type)
    {
        return type.FieldsList.Where(field => !field.Modifiers.IsStatic);
    }

    public static DefaultEntry? BlockEntry(ConcreteType type, InstanceStorage slot)
    {
        if(type.DefaultBlock is null || slot.Field is not { } field)
        {
            return null;
        }

        foreach(var entry in type.DefaultBlock.Entries)
        {
            if(entry.FieldName == field.Name)
            {
                return entry;
            }
        }

        return null;
    }

    public static ITupleType? NewtypeShape(IMistType type)
    {
        return DeclarationOf(type) is TupleNewtype { Shape: { } shape }
            ? (ITupleType)TypeSubstitution.ForReceiver(type as ConstructedType).Apply(shape, interner: null)
            : null;
    }

    public static ITupleType? TupleStorage(IMistType type)
    {
        return NewtypeShape(type) ?? type as ITupleType;
    }

    public static ITupleType? SpreadShape(IMistType type)
    {
        return DeclarationOf(type) is TupleNewtype { Shape: { } shape } && shape.ElementTypes.Any(element => element is SpreadType) ? NewtypeShape(type) : null;
    }

    private static bool IsDefaultable(ConcreteType type, TypeSubstitution arguments, bool assumed)
    {
        if(type is TupleNewtype { Shape: { } shape })
        {
            return HasZero(arguments.Apply(shape, interner: null), assumed);
        }

        return !type.IsIntrinsic
            && !NeedsWholePack(type)
            && StatesAZero(type)
            && !Reaches(type, type, new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance))
            && BaseHasDefault(type, arguments, assumed)
            && InstanceStorage.Of(type).All(slot => CanDefault(type, slot, arguments, assumed))
            ;
    }

    private static bool CanDefault(ConcreteType type, InstanceStorage slot, TypeSubstitution arguments, bool assumed)
    {
        // A dependent holder's default must not be refused for a slot whose declaration already failed.
        if(slot.TypeIsFailed)
        {
            return true;
        }

        var entry = BlockEntry(type, slot);

        if(entry is DefaultBindingEntry binding)
        {
            return binding.BoundType is { } bound && Synthesizes(arguments.Apply(bound, interner: null), assumed);
        }

        var held = arguments.Apply(slot.Type, interner: null);
        return entry is not null || slot.Initializer is not null
            || (PackedStorage.Region(slot.Member) is not null && Stampability.IsStampable(held) && !DeclaredStart.Within(held))
            || HasZero(held, assumed);
    }

    public static bool HasZero(IMistType type)
    {
        return HasZero(type, assumed: false);
    }

    private static bool HasZero(IMistType type, bool assumed)
    {
        if(type is RefinedType refined)
        {
            return HasZero(refined.BaseType, assumed);
        }

        if(type is TypeParameter parameter)
        {
            return assumed || IsDefaultConstrained(parameter);
        }

        if(type is SpreadType { Operand: TypeParameter { IsPack: true } pack })
        {
            return assumed || IsDefaultConstrained(pack);
        }

        return (type is ITupleType tuple && tuple.ElementTypes.All(element => HasZero(element, assumed)))
            || OptionalUnion.ContainsVoid(type)
            || type is ConcreteType { IsIntrinsic: true }
            || (EnumClosings.Declared(type) is { } enumeration && (enumeration.IsFlags || enumeration.MembersList.Exists(variant => variant.IsDefault)))
            || Synthesizes(type, assumed)
            ;
    }

    private static bool Synthesizes(IMistType type, bool assumed)
    {
        return type switch
        {
            ConstructedType constructed => RefinementClosings.UnspecifiedSlot(constructed) is null
                && DeclarationOf(constructed) is { } declaration
                && IsDefaultable(declaration, TypeSubstitution.ForReceiver(constructed), assumed),
            ConcreteType concrete => IsDefaultable(concrete, TypeSubstitution.Empty, assumed),
            _ => false,
        };
    }

    // The default is written once for the declaration, where a pack has no elements to give a zero each. Packed storage
    // is laid out once per closing instead, where they are known.
    private static bool NeedsWholePack(ConcreteType declaration)
    {
        return declaration is not TupleNewtype
            && Needed(declaration, new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance), bareOnly: true).Any(parameter => parameter.IsPack);
    }

    private static bool BaseHasDefault(ConcreteType type, TypeSubstitution arguments, bool assumed)
    {
        return type.BaseType is not (MemberType or ConstructedType) || Synthesizes(arguments.Apply(type.BaseType, interner: null), assumed);
    }

    public static IEnumerable<IMistType> ZeroSources(ConcreteType type)
    {
        return StorageZeroSources(type).Select(Unrefined);
    }

    public static IMistType? ZeroSource(ConcreteType type, InstanceStorage slot)
    {
        return BlockEntry(type, slot) switch
        {
            DefaultBindingEntry binding => binding.BoundType,
            null when slot.Initializer is null => slot.Type,
            _ => null,
        };
    }

    public static IEnumerable<IMistType> StorageZeroSources(ConcreteType type, bool bareOnly = false)
    {
        if(type is TupleNewtype { Shape: { } shape })
        {
            yield return shape;
            yield break;
        }

        foreach(var slot in InstanceStorage.Of(type).Where(slot => !slot.TypeIsFailed && !(bareOnly && PackedStorage.Region(slot.Member) is not null)))
        {
            if(ZeroSource(type, slot) is { } source)
            {
                yield return source;
            }
        }

        if(type.BaseType is MemberType or ConstructedType)
        {
            yield return type.BaseType;
        }
    }

    private static HashSet<TypeParameter> Needed(ConcreteType declaration, HashSet<ConcreteType> visiting, bool bareOnly = false)
    {
        var needed = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);

        if(visiting.Add(declaration))
        {
            foreach(var written in StorageZeroSources(declaration, bareOnly).Select(Unrefined))
            {
                needed.UnionWith(NeededBy(written, visiting, bareOnly));
            }

            _ = visiting.Remove(declaration);
        }

        return needed;
    }

    private static IEnumerable<TypeParameter> NeededBy(IMistType type, HashSet<ConcreteType> visiting, bool bareOnly)
    {
        return type switch
        {
            TypeParameter parameter => [parameter],
            RefinedType refined => NeededBy(refined.BaseType, visiting, bareOnly),
            SpreadType spread => NeededBy(spread.Operand, visiting, bareOnly),
            ITupleType tuple => tuple.ElementTypes.SelectMany(element => NeededBy(element, visiting, bareOnly)).ToList(),
            _ when NewtypeShape(type) is { } shape => NeededBy(shape, visiting, bareOnly),
            ConstructedType constructed when DeclarationOf(constructed) is { } declaration => Needed(declaration, visiting, bareOnly)
                .SelectMany(parameter => NeededBy(TypeSubstitution.ForReceiver(constructed).Apply(parameter, interner: null), visiting, bareOnly))
                .ToList(),
            _ when DeclarationOf(type) is { DeclaringType: not null } nested => Needed(nested, visiting, bareOnly),
            _ => [],
        };
    }

    private static bool Reaches(ConcreteType from, ConcreteType target, HashSet<ConcreteType> visited)
    {
        foreach(var next in ZeroSources(from).SelectMany(DeclarationsNeededBy))
        {
            if(ReferenceEquals(next, target) || (visited.Add(next) && Reaches(next, target, visited)))
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<ConcreteType> DeclarationsNeededBy(IMistType type)
    {
        if((type as ITupleType ?? NewtypeShape(type)) is { } tuple)
        {
            return tuple.ElementTypes.SelectMany(element => DeclarationsNeededBy(Unrefined(element)));
        }

        if(DeclarationOf(type) is not { } declaration)
        {
            return [];
        }

        if(type is not ConstructedType constructed)
        {
            return [declaration];
        }

        var arguments = TypeSubstitution.ForReceiver(constructed);

        return ZeroNeeded(declaration)
            .SelectMany(parameter => DeclarationsNeededBy(Unrefined(arguments.Apply(parameter, interner: null))))
            .Prepend(declaration);
    }

    private static IEnumerable<TypeParameter> InScope(MemberType type)
    {
        return (type.DeclaringType is MemberType enclosing ? InScope(enclosing) : []).Concat(type.TypeParametersList);
    }

    private static MemberType? Declared(IMistType? type)
    {
        return (type is ConstructedType constructed ? constructed.Definition : type) as MemberType;
    }

    private static IMistType Unrefined(IMistType type)
    {
        return type is RefinedType refined ? Unrefined(refined.BaseType) : type;
    }
}