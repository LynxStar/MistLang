using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

// Generated carriers cannot expose a payload more widely than its declaration permits.
internal static class CarrierVisibility
{
    public static string Spell(Accessibility access, bool assemblyAccess, IMistType? holder, IMistType type, bool isAssemblyOnly = false)
    {
        access = StructAccessibility.Of(access, holder, type);

        // Relocated code and derived types must both reach the same generated declaration.
        return (access, assemblyAccess) switch
        {
            (Accessibility.Protected, false) when isAssemblyOnly => "private protected ",
            (Accessibility.Protected, true) or (Accessibility.Public, _) when isAssemblyOnly => MemberModifierEmitter.Spell(Accessibility.Internal),
            (Accessibility.Protected, true) => "protected internal ",
            (Accessibility.Private, true) => MemberModifierEmitter.Spell(Accessibility.Internal),
            _ => MemberModifierEmitter.Spell(access),
        };
    }

    public static Accessibility Restrict(Accessibility declared, IMistType? instance)
    {
        return instance is ConstructedType closing && NestedUnionPlacement.For(closing) is { } placement
            ? Declarations.Narrowest(declared, placement.Access)
            : RestrictInPlace(declared, instance);
    }

    public static Accessibility RestrictInPlace(Accessibility declared, IMistType? instance)
    {
        if(instance is ConstructedType { Definition: MemberType { DeclaringType: MemberType owner } } closing)
        {
            foreach(var restriction in Restrictions(closing))
            {
                if(restriction is { Access: Accessibility.Private, AssemblyAccess: true })
                {
                    continue;
                }

                if(restriction.IsOwnedBy(owner, closing.Enclosing) || restriction.IsInheritedBy(closing.Enclosing ?? (IMistType)owner))
                {
                    declared = Declarations.Narrowest(declared, restriction.Access);
                }
            }
        }

        return declared == Accessibility.Public && instance is not null && !IsPublic(instance) && (UnionSpecialization.OpenedIn(instance).Count == 0 || !ConfinedParts.IsPublicBeside(instance)) ? Accessibility.Internal : declared;
    }

    public static bool IsPublic(IMistType type)
    {
        return type switch
        {
            TypeAlias { AliasedType: { } aliased } => IsPublic(aliased),
            RefinedType refined => IsPublic(refined.BaseType),
            LiftedType lifted => IsPublic(lifted.Type),
            ConstructedType constructed => IsPublic(constructed.Definition) && constructed.TypeArguments.All(IsPublic)
                && (constructed.Enclosing is null || IsPublic(constructed.Enclosing)),
            ITupleType tuple => tuple.ElementTypes.All(IsPublic),
            UnionType union => union.Constituents.All(IsPublic),
            IFunctionType function => function.ParameterTypes.Append(function.ReturnType).All(IsPublic),
            IQualifiedType qualified => IsPublic(qualified.ReferentType),
            DeclaredType named => Declarations.ModifiersOf(named) is null or { Accessibility: Accessibility.Public }
                && (named.DeclaringType is null || IsPublic(named.DeclaringType)),
            _ => true,
        };
    }

    public static IEnumerable<Site> Restrictions(IMistType type, bool emitted = false)
    {
        type = BodyEmitter.Unaliased(type);
        var construction = type as ConstructedType;
        var definition = construction?.Definition ?? type;

        if(emitted && construction is not null && NestedUnionPlacement.For(construction) is { } placement)
        {
            var site = new Site(placement.Owner, placement.Construction, placement.Access, UnionSpecialization.GrantsAssemblyAccess(construction))
            {
                IsAssemblyOnly = UnionSpecialization.IsAssemblyOnly(construction),
            };
            foreach(var restriction in Restrictions((IMistType?)placement.Construction ?? placement.Owner, emitted).Prepend(site))
            {
                yield return restriction;
            }

            yield break;
        }

        if(definition is DeclaredType { DeclaringType: MemberType owner }
            && Declarations.ModifiersOf(definition)?.Accessibility is (Accessibility.Private or Accessibility.Protected) and var access)
        {
            yield return new Site(owner, construction?.Enclosing, access, UnionSpecialization.GrantsAssemblyAccess(type)) { IsAssemblyOnly = UnionSpecialization.IsAssemblyOnly(type) };
        }

        if(definition is DeclaredType { DeclaringType: MemberType declaring })
        {
            foreach(var restriction in Restrictions((IMistType?)construction?.Enclosing ?? declaring, emitted))
            {
                yield return restriction;
            }
        }

        foreach(var part in Parts(type))
        {
            foreach(var restriction in Restrictions(part, emitted))
            {
                yield return restriction;
            }
        }
    }

    public static IEnumerable<IMistType> Parts(IMistType type)
    {
        return type switch
        {
            ConstructedType constructed => constructed.TypeArguments.Where((_, ordinal) => SlotRoutes.ValueRoutedSlot(constructed.Definition, ordinal) is null),
            LiftedType { Value: TypePackValue pack } => pack.Elements,
            SpreadType spread => [spread.Operand],
            _ => Declarations.Parts(type),
        };
    }

    public static IEnumerable<IMistType> PartsAndSelf(IMistType type)
    {
        var parts = Parts(type);
        if(type is ConstructedType { Enclosing: { } enclosing })
        {
            parts = parts.Append(enclosing);
        }

        return parts.SelectMany(PartsAndSelf).Prepend(BodyEmitter.Unaliased(type));
    }

    internal sealed record Site(MemberType Owner, ConstructedType? Construction, Accessibility Access, bool AssemblyAccess = false)
    {
        public bool IsAssemblyOnly { get; init; }

        public string Specialization => UnionSpecialization.SpecializationPath(Construction);

        public bool IsOwnedBy(MemberType? definition, ConstructedType? construction)
        {
            return ReferenceEquals(Owner, definition) && Specialization == UnionSpecialization.SpecializationPath(construction);
        }

        public bool IsInheritedBy(IMistType type)
        {
            return Access == Accessibility.Protected && Owner is ClassType
                && ConversionRelation.Inherits(type, (IMistType?)Construction ?? Owner);
        }

        public bool CanName(Site other, Accessibility accessibility)
        {
            if(accessibility == Accessibility.Protected && other.AssemblyAccess)
            {
                return true;
            }

            for(var current = (IMistType?)Construction ?? Owner; current is not null;)
            {
                var enclosing = current as ConstructedType;
                var definition = (enclosing?.Definition ?? current) as MemberType;
                if(other.IsOwnedBy(definition, enclosing)
                    || (accessibility == Accessibility.Protected && other.IsInheritedBy(current)))
                {
                    return true;
                }

                current = (IMistType?)enclosing?.Enclosing ?? definition?.DeclaringType;
            }

            return false;
        }
    }
}