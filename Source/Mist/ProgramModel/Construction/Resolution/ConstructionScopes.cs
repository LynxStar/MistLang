using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Resolution;

internal static class ConstructionScopes
{
    public static IEnumerable<Scope> Static(ConcreteType type)
    {
        if(type.FieldsList.Exists(field => field.Modifiers.IsStatic && field.Initializer is not null)
            || type.PropertiesList.Exists(property => property.Modifiers.IsStatic && property.Initializer is not null))
        {
            yield return type.StaticInitializers;
        }

        foreach(var constructor in type.ConstructorsList)
        {
            if(constructor.Modifiers.IsStatic && constructor.Scope is { } scope)
            {
                yield return scope;
            }
        }
    }

    public static IEnumerable<Scope> Initializers(ConcreteType type, bool usesDefault)
    {
        foreach(var scope in Static(type))
        {
            yield return scope;
        }

        if(type.FieldsList.Exists(field => !field.Modifiers.IsStatic && field.Initializer is not null)
            || type.PropertiesList.Exists(property => !property.Modifiers.IsStatic && property.Initializer is not null))
        {
            yield return type.InstanceInitializers;
        }

        if(usesDefault && (type.DefaultBlock is not null || type.BaseType is not null || StorageDefaults(type).Any()))
        {
            yield return type.DefaultInitializers;
        }
    }

    public static IEnumerable<(InstanceStorage Slot, IMistType Type)> StorageDefaults(ConcreteType type)
    {
        return Defaultability.StatesAZero(type)
            ? Defaultability.StorageZeroSources(type).Where(source => source.Type is TypeParameter || Defaultability.DeclarationOf(source.Type) is not null)
            : [];
    }

    public static bool Owns(ConcreteType type, Scope scope)
    {
        return scope is InitializerScope || type.ConstructorsList.Exists(constructor => ReferenceEquals(constructor.Scope, scope));
    }
}