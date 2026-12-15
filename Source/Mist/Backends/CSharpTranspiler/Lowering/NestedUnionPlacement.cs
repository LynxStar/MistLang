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

        var skipped = new List<string>();
        var enclosing = instance.Enclosing;
        var parentType = (IMistType?)enclosing ?? parent;
        var childAccess = definition.Modifiers.Accessibility;
        for(var owner = parent; owner is not null; owner = owner.DeclaringType as MemberType)
        {
            if(UnionSpecialization.Specializes(owner) && enclosing is null)
            {
                return null;
            }

            if(restrictions.FirstOrDefault(site => site.IsOwnedBy(owner, enclosing)) is { } restriction)
            {
                if(restriction.Access == Accessibility.Private && skipped.Count == 0)
                {
                    return null;
                }

                var alreadyRestricted = skipped.Count == 0
                    || (restriction.Access == Accessibility.Protected && childAccess == Accessibility.Protected)
                    || restriction.IsInheritedBy(parentType);
                if(!alreadyRestricted && Exposes(definition, instance, restriction))
                {
                    return new(owner, enclosing, RelocatedName(skipped, instance), restriction.Access);
                }
            }

            if(owner.Modifiers.Accessibility == Accessibility.Private)
            {
                return null;
            }

            var segment = enclosing is not null && UnionSpecialization.Specializes(owner)
                ? UnionSpecialization.Name(enclosing)
                : MistType.StripArity(owner.Name);
            skipped.Add($"{segment.Length}_{segment}");
            enclosing = enclosing?.Enclosing;
            childAccess = owner.Modifiers.Accessibility;
        }

        return null;
    }

    private static bool Exposes(MemberType definition, ConstructedType instance, CarrierVisibility.Site restriction)
    {
        var substitution = TypeSubstitution.ForReceiver(instance);
        return ExposedTypes(definition).Select(type => substitution.Apply(type, interner: null))
            .SelectMany(CarrierVisibility.Restrictions)
            .Any(site => site.Access == restriction.Access && site.IsOwnedBy(restriction.Owner, restriction.Construction));
    }

    private static IEnumerable<IMistType> ExposedTypes(MemberType definition)
    {
        var methods = definition.EnumerateDelegates().Where(method => method.Modifiers.Accessibility != Accessibility.Private);
        var properties = definition.PropertiesList.Where(property => property.Modifiers.Accessibility != Accessibility.Private);
        var indexers = definition.IndexersList.Where(indexer => indexer.Modifiers.Accessibility != Accessibility.Private);
        var derivedClone = (definition as ConcreteType)?.DerivedCloneConformance;
        var types = definition.BaseAbstractTypes.Where(basis => basis.FullyQualifiedName != derivedClone?.FullyQualifiedName).Cast<IMistType>()
            .Concat(methods.SelectMany(method => method is Constructor
                ? method.ParametersList.Select(parameter => parameter.Type) : MethodEmitter.SignatureTypes(method)))
            .Concat(properties.Select(property => property.Type))
            .Concat(indexers.SelectMany(indexer => indexer.ParametersList.Select(parameter => parameter.Type).Append(indexer.Type)))
            .Concat(definition.TypeParametersList.SelectMany(parameter => parameter.ConstraintsList)
                .OfType<TypeConstraint>().Select(constraint => constraint.ConstraintType))
            .Concat(definition.NestedTypes.OfType<MemberType>()
                .Where(nested => nested.Modifiers.Accessibility != Accessibility.Private).SelectMany(ExposedTypes));
        if(definition is not ConcreteType concrete)
        {
            return types;
        }

        var fields = concrete.FieldsList.Where(field => field.Modifiers.Accessibility != Accessibility.Private);
        return types.Concat(fields.Select(field => field.Type)).Concat(concrete.BaseType is { } basis ? [basis] : []);
    }

    private static string RelocatedName(List<string> skipped, ConstructedType instance)
    {
        // The payload's owner supplies the access domain for every member of the copy.
        skipped.Reverse();
        return IdentifierSpelling.Generated("__MistUnion", $"{string.Join("_", skipped)}_{UnionSpecialization.Name(instance)}");
    }
}