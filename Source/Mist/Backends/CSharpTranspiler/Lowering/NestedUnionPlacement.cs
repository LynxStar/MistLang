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

            // Copies of a nested type place themselves, so its names never add a move to the one the leading restriction makes.
            var leading = owned.FirstOrDefault();
            if(skipped.Count > 0
                && owned.FirstOrDefault(site => Exposes(definition, instance, site, emittedOnly: settled || site != leading)) is { } restriction)
            {
                if(restriction.Access == Accessibility.Private)
                {
                    return new(owner, enclosing, RelocatedName(skipped, instance), Accessibility.Private);
                }

                // Types deriving from an inner owner may name the copy placed there, so only a private type moves it further out.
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

    private static bool Exposes(MemberType definition, ConstructedType instance, CarrierVisibility.Site restriction, bool emittedOnly)
    {
        var substitution = TypeSubstitution.ForReceiver(instance);
        return SignatureTypes(definition, exposedOnly: true, emittedOnly ? substitution : null).Select(type => substitution.Apply(type, interner: null))
            .SelectMany(type => CarrierVisibility.Restrictions(type))
            .Any(site => site.Access == restriction.Access && site.IsOwnedBy(restriction.Owner, restriction.Construction));
    }

    /// <param name="copy">The closing of the copy to read, which leaves out every declaration that copy does not emit.</param>
    internal static IEnumerable<IMistType> SignatureTypes(MemberType definition, bool exposedOnly, TypeSubstitution? copy = null)
    {
        return DeclaredTypes(definition, exposedOnly, copy).Concat(ConstructorInputs(definition, exposedOnly, copy));
    }

    private static IEnumerable<IMistType> DeclaredTypes(MemberType definition, bool exposedOnly, TypeSubstitution? copy)
    {
        bool included(Accessibility access)
        {
            return !exposedOnly || access != Accessibility.Private;
        }

        var methods = definition.EnumerateDelegates()
            .Where(method => included(method.Modifiers.Accessibility) && (copy is null || IsEmitted(method, copy)));
        var properties = definition.PropertiesList.Where(property => included(property.Modifiers.Accessibility));
        var indexers = definition.IndexersList.Where(indexer => included(indexer.Modifiers.Accessibility));
        var constraints = copy is not null && UnionSpecialization.Specializes(definition) ? []
            : definition.TypeParametersList.SelectMany(parameter => parameter.ConstraintsList);
        var derivedClone = (definition as ConcreteType)?.DerivedCloneConformance;
        var types = definition.BaseAbstractTypes.Where(basis => basis.FullyQualifiedName != derivedClone?.FullyQualifiedName).Cast<IMistType>()
            .Concat(methods.SelectMany(method => method is Constructor
                ? method.ParametersList.Select(parameter => parameter.Type) : MethodEmitter.SignatureTypes(method)))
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

    private static IEnumerable<IMistType> ConstructorInputs(MemberType definition, bool exposedOnly, TypeSubstitution? copy)
    {
        // A copy has no parameters left to constrain, so only the factories its members take write the types of its constraints.
        var constraints = UnionSpecialization.Specializes(definition) ? []
            : definition.TypeParametersList.SelectMany(parameter => parameter.ConstraintsList).OfType<ConstructorConstraint>();
        var factories = definition is ConcreteType concrete && TakesFactories(concrete, exposedOnly, copy) ? ConstructorWitnesses.Stored(concrete) : [];
        return constraints.SelectMany(constraint => constraint.ParameterTypes).Concat(factories.SelectMany(factory => factory.Signature))
            .Concat(definition.NestedTypes.OfType<MemberType>()
                .Where(nested => !(exposedOnly && nested.Modifiers.Accessibility == Accessibility.Private) && !UnionSpecialization.Specializes(nested))
                .SelectMany(nested => ConstructorInputs(nested, exposedOnly, copy)));
    }

    private static bool TakesFactories(ConcreteType definition, bool exposedOnly, TypeSubstitution? copy)
    {
        return !definition.ConstructorsList.Exists(constructor => !constructor.Modifiers.IsStatic)
            || definition.EnumerateDelegates().Any(method => (method is Constructor) != method.Modifiers.IsStatic && IsEmitted(method, copy)
                && !(exposedOnly && method.Modifiers.Accessibility == Accessibility.Private));
    }

    private static bool IsEmitted(Method method, TypeSubstitution? copy)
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

    private static string RelocatedName(List<string> skipped, ConstructedType instance)
    {
        return IdentifierSpelling.Generated("__MistUnion", $"{string.Join("_", Enumerable.Reverse(skipped))}_{UnionSpecialization.Name(instance)}");
    }
}