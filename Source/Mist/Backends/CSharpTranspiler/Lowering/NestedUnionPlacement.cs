using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed record NestedUnionPlacement(MemberType Owner, ConstructedType? Construction, string Name, Accessibility Access)
{
    public static NestedUnionPlacement? For(ConstructedType instance)
    {
        return UnionSpecialization.DependencyPlacement(instance) ?? ForPayload(instance);
    }

    public static NestedUnionPlacement? ForPayload(ConstructedType instance)
    {
        return ForPayload(instance, UnionSpecialization.MovesFurther(instance) ? FurtherNames.Counted : FurtherNames.Ignored);
    }

    public static NestedUnionPlacement? ForPayload(ConstructedType instance, FurtherNames further, Func<CarrierVisibility.Site, bool>? isConfined = null)
    {
        if(instance.Definition is not MemberType { DeclaringType: MemberType parent } definition
            || definition.Modifiers.Accessibility == Accessibility.Private
            || parent.DeclaringType is null)
        {
            return null;
        }

        var restrictions = CarrierVisibility.Restrictions(instance)
            .OrderByDescending(site => site.Access == Accessibility.Private).ToList();
        if(restrictions.Count == 0)
        {
            return null;
        }

        NestedUnionPlacement? placement = null;
        var settled = false;
        var sheltering = new List<IMistType>();
        var skipped = new List<string>();
        var enclosing = instance.Enclosing;
        var parentType = (IMistType?)enclosing ?? parent;
        var childAccess = definition.Modifiers.Accessibility;
        for(var owner = parent; owner is not null; owner = owner.DeclaringType as MemberType)
        {
            if(UnionSpecialization.Specializes(owner) && enclosing is null)
            {
                break;
            }

            var owned = restrictions.Where(site => site.IsOwnedBy(owner, enclosing)).ToList();
            if(skipped.Count == 0 && owned.Any(site => site.Access == Accessibility.Private))
            {
                break;
            }

            var leading = owned.FirstOrDefault();
            bool exposed(CarrierVisibility.Site site)
            {
                return (!settled && site == leading && Names(instance, DeclaredTypes(definition, exposedOnly: true, copy: null), site))
                    || (!sheltering.Exists(site.IsInheritedBy) && isConfined?.Invoke(site) != true && NamesFurther(instance, definition, site, further));
            }

            if(skipped.Count > 0 && owned.FirstOrDefault(exposed) is { } restriction)
            {
                if(restriction.Access == Accessibility.Private)
                {
                    return new(owner, enclosing, RelocatedName(skipped, instance), Accessibility.Private);
                }

                if(!settled && (placement is null || restriction == leading)
                    && childAccess != Accessibility.Protected && !restriction.IsInheritedBy(parentType))
                {
                    placement = new(owner, enclosing, RelocatedName(skipped, instance), Accessibility.Protected);
                    settled = restriction == leading;
                }
            }

            if(owner.Modifiers.Accessibility == Accessibility.Private)
            {
                break;
            }

            skipped.Add(Segment(owner, enclosing));
            enclosing = enclosing?.Enclosing;
            childAccess = owner.Modifiers.Accessibility;
            if(childAccess == Accessibility.Protected)
            {
                sheltering.Add((IMistType?)enclosing ?? owner.DeclaringType!);
            }
        }

        return placement;
    }

    public static NestedUnionPlacement? ForDependency(ConstructedType instance, NestedUnionPlacement caller)
    {
        if(instance.Definition is not MemberType { DeclaringType: MemberType parent, Modifiers.Accessibility: Accessibility.Private })
        {
            return null;
        }

        var skipped = new List<string>();
        var enclosing = instance.Enclosing;
        for(var owner = parent; owner is not null; owner = owner.DeclaringType as MemberType)
        {
            if(ReferenceEquals(owner, caller.Owner))
            {
                var site = new CarrierVisibility.Site(owner, enclosing, Accessibility.Private);
                return skipped.Count > 0 && site.IsOwnedBy(caller.Owner, caller.Construction)
                    ? new(owner, enclosing, RelocatedName(skipped, instance), Accessibility.Private)
                    : null;
            }

            skipped.Add(Segment(owner, enclosing));
            enclosing = enclosing?.Enclosing;
        }

        return null;
    }

    public static IMistType? SkippedOwner(MemberType declaring)
    {
        for(var copy = UnionSpecialization.Current(); copy is not null;)
        {
            if(UnsafeReach.DerivesFrom(copy, declaring))
            {
                return null;
            }

            if(For(copy) is not { } placement)
            {
                copy = copy.Enclosing;
                continue;
            }

            var enclosing = copy.Enclosing;
            for(var owner = ((MemberType)copy.Definition).DeclaringType; owner is not null && !ReferenceEquals(owner, placement.Owner); owner = owner.DeclaringType)
            {
                var closing = (IMistType?)enclosing ?? owner;
                if(UnsafeReach.DerivesFrom(closing, declaring))
                {
                    return UnsafeReach.ClosedOwner(declaring, closing);
                }

                enclosing = enclosing?.Enclosing;
            }

            copy = placement.Construction;
        }

        return null;
    }

    public static IEnumerable<IMistType> Exposed(ConstructedType instance, CarrierVisibility.Site site)
    {
        var copy = new EmittedCopy(instance, site);
        return SignatureTypes((MemberType)instance.Definition, exposedOnly: true, copy).Select(type => copy.Substitution.Apply(type, interner: null));
    }

    private static bool NamesFurther(ConstructedType instance, MemberType definition, CarrierVisibility.Site site, FurtherNames further)
    {
        bool named(bool exported, bool widened)
        {
            return Names(instance, SignatureTypes(definition, exposedOnly: true, new(instance, site, exported)), site, widened);
        }

        return further switch
        {
            FurtherNames.Ignored => false,
            FurtherNames.Counted => named(exported: false, widened: true),
            FurtherNames.RefusedInAssembly => named(exported: false, widened: false),
            _ => named(exported: false, widened: false) || named(exported: true, widened: true),
        };
    }

    private static bool Names(ConstructedType instance, IEnumerable<IMistType> types, CarrierVisibility.Site restriction, bool widened = true)
    {
        var substitution = TypeSubstitution.ForReceiver(instance);
        return types.Select(type => substitution.Apply(type, interner: null))
            .SelectMany(type => CarrierVisibility.Restrictions(type))
            .Any(site => site.Access == restriction.Access && (widened || !site.AssemblyAccess) && site.IsOwnedBy(restriction.Owner, restriction.Construction));
    }

    internal static IEnumerable<IMistType> SignatureTypes(MemberType definition, bool exposedOnly, EmittedCopy? copy = null)
    {
        return DeclaredTypes(definition, exposedOnly, copy).Concat(ConstructorInputs(definition, exposedOnly, copy));
    }

    private static IEnumerable<IMistType> DeclaredTypes(MemberType definition, bool exposedOnly, EmittedCopy? copy)
    {
        bool included(Accessibility access)
        {
            return !exposedOnly || !IsHidden(definition, access, copy);
        }

        var methods = definition.EnumerateDelegates()
            .Where(method => included(method.Modifiers.Accessibility) && (copy is null || IsEmitted(method, copy.Substitution))
                && !(copy is { Exported: true } && UnionSpecialization.Specializes(method)));
        var properties = definition.PropertiesList.Where(property => included(property.Modifiers.Accessibility));
        var indexers = definition.IndexersList.Where(indexer => included(indexer.Modifiers.Accessibility));
        var constraints = copy is not null && UnionSpecialization.Specializes(definition) ? []
            : definition.TypeParametersList.SelectMany(parameter => parameter.ConstraintsList);
        var derivedClone = (definition as ConcreteType)?.DerivedCloneConformance;
        var conformances = copy is { Restriction: not null } or { Exported: true } && definition is ConcreteType conformer ? RestatedTypes(conformer, copy)
            : definition.BaseAbstractTypes.Where(basis => basis.FullyQualifiedName != derivedClone?.FullyQualifiedName);
        var types = conformances.Concat(methods.SelectMany(method => WrittenTypes(method, copy)))
            .Concat(properties.Select(property => property.Type))
            .Concat(indexers.SelectMany(indexer => indexer.ParametersList.Select(parameter => parameter.Type).Append(indexer.Type)))
            .Concat(constraints.OfType<TypeConstraint>().Select(constraint => constraint.ConstraintType))
            .Concat(definition.NestedTypes.OfType<MemberType>()
                .Where(nested => included(nested.Modifiers.Accessibility) && !(copy is not null && UnionSpecialization.Specializes(nested)))
                .SelectMany(nested => DeclaredTypes(nested, exposedOnly, copy)));
        if(definition is not ConcreteType concrete)
        {
            return types;
        }

        var fields = concrete.FieldsList.Where(field => included(field.Modifiers.Accessibility));
        return types.Concat(fields.Select(field => field.Type)).Concat(concrete.BaseType is { } basis ? [basis] : []);
    }

    private static IEnumerable<IMistType> WrittenTypes(Method method, EmittedCopy? copy)
    {
        var inputs = method.ParametersList.Select(parameter => parameter.Type);
        return method is Constructor ? inputs
            : copy is not null && UnionSpecialization.Specializes(method) ? inputs.Append(method.ReturnType)
            : MethodEmitter.SignatureTypes(method);
    }

    private static IEnumerable<IMistType> RestatedTypes(ConcreteType definition, EmittedCopy copy)
    {
        return copy is { Restriction: { } restriction, Instance: ConstructedType instance } && !Names(instance, definition.BaseAbstractTypes, restriction) ? []
            : DefaultMemberDuplication.For(definition, DefaultMemberDuplication.Emitted(definition))
                .Where(entry => entry is { Explicit: false, GeneratedName: null, NeedsAsyncStorage: false }
                    && (!UnionSpecialization.Specializes(entry.Method) || UnionSpecialization.InstancesOf(entry.Method).Count > 0))
                .SelectMany(entry =>
                {
                    var closing = TypeSubstitution.ForPath(receiver: null, entry.Path, interner: null);
                    return WrittenTypes(entry.Method, copy).Select(type => closing.Apply(type, interner: null));
                });
    }

    private static IEnumerable<IMistType> ConstructorInputs(MemberType definition, bool exposedOnly, EmittedCopy? copy)
    {
        var constraints = UnionSpecialization.Specializes(definition) ? []
            : definition.TypeParametersList.SelectMany(parameter => parameter.ConstraintsList).OfType<ConstructorConstraint>();
        var factories = definition is ConcreteType concrete && TakesFactories(concrete, exposedOnly, copy) ? ConstructorWitnesses.Stored(concrete) : [];
        return constraints.SelectMany(constraint => constraint.ParameterTypes).Concat(factories.SelectMany(factory => factory.Signature.Append(factory.Parameter)))
            .Concat(definition.NestedTypes.OfType<MemberType>()
                .Where(nested => !(exposedOnly && IsHidden(definition, nested.Modifiers.Accessibility, copy)) && !UnionSpecialization.Specializes(nested))
                .SelectMany(nested => ConstructorInputs(nested, exposedOnly, copy)));
    }

    private static bool TakesFactories(ConcreteType definition, bool exposedOnly, EmittedCopy? copy)
    {
        return !definition.ConstructorsList.Exists(constructor => !constructor.Modifiers.IsStatic)
            || definition.EnumerateDelegates().Any(method => (method is Constructor) != method.Modifiers.IsStatic && IsEmitted(method, copy?.Substitution)
                && !(exposedOnly && IsHidden(definition, method.Modifiers.Accessibility, copy)));
    }

    private static bool IsHidden(MemberType declaring, Accessibility access, EmittedCopy? copy)
    {
        return access == Accessibility.Private
            || (copy is { Exported: true } && (access == Accessibility.Internal || (access == Accessibility.Protected && declaring is StructType)))
            || (access == Accessibility.Protected && copy?.Restriction?.IsInheritedBy(
                copy.Instance is ConstructedType instance && ReferenceEquals(declaring, instance.Definition) ? instance : declaring) == true);
    }

    internal static bool IsEmitted(Method method, TypeSubstitution? copy)
    {
        var admitted = method.EnclosingConditions.Count == 0
            || (copy is not null && OverloadResolution.AdmitsConstraintOverload(method, copy, new()));
        return admitted && (!UnionSpecialization.Specializes(method) || UnionSpecialization.InstancesOf(method).Count > 0);
    }

    private static string Segment(MemberType owner, ConstructedType? enclosing)
    {
        var segment = enclosing is not null && UnionSpecialization.Specializes(owner)
            ? UnionSpecialization.Name(enclosing)
            : MistType.StripArity(owner.Name);
        return $"{segment.Length}_{segment}";
    }

    public static string InheritedName(ConstructedType instance)
    {
        var space = IdentifierSpelling.Namespace(((MemberType)instance.Definition).NamespaceName);
        var name = UnionSpecialization.Name(instance);
        return DistinctNames.Of(IdentifierSpelling.Generated("__MistUnion", $"{DistinctNames.Letters(space)}_{name}"), $"{space}.{name}");
    }

    private static string RelocatedName(List<string> skipped, ConstructedType instance)
    {
        return IdentifierSpelling.Generated("__MistUnion", $"{string.Join("_", Enumerable.Reverse(skipped))}_{UnionSpecialization.Name(instance)}");
    }

    /// <param name="Restriction">
    /// The restricted type a placement is judged by. A name of it counts only where C# checks accessibility, which it does not do for the
    /// conformances of a class or struct, nor for a protected declaration of a type deriving from the restricted type's owner.
    /// </param>
    internal sealed record EmittedCopy(IMistType Instance, CarrierVisibility.Site? Restriction = null, bool Exported = false)
    {
        public TypeSubstitution Substitution { get; } = TypeSubstitution.ForReceiver(Instance as ConstructedType);
    }

    internal enum FurtherNames
    {
        Ignored,
        Counted,
        RefusedInAssembly,
        RefusedBeyondAssembly,
    }
}