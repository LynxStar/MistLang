using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Types;

internal interface INewtypeEntities
{
    bool IsPack(ITypeParameter parameter);

    bool HasBody(IMethod method);

    bool SharesDeclaration(IMethod first, IMethod second);

    bool HasDerivedClone(IConcreteType declared);

    bool IsCloneConversion(ICastOperator conversion);

    IMistType SelfType(IConcreteType declared);

    IMistType Close(IMistType declared);
}

internal enum NewtypeConversionKind
{
    None,
    Wrapped,
    Copied,
    Cloned,
    Unheld,
    Derived,
}

internal sealed class UnheldSlot(string member, IMistType renamed, IMistType declared)
{
    public string Member { get; } = member;

    public IMistType Renamed { get; } = renamed;

    public IMistType Declared { get; } = declared;
}

internal sealed class NewtypeConversionPlan(
    NewtypeConversionKind kind, IConcreteType? source, IMistType? itself, IMethod? sourceClone, IMethod? renamedClone, UnheldSlot? unheld)
{
    public NewtypeConversionKind Kind { get; } = kind;

    public IConcreteType? Source { get; } = source;

    public IMistType? Itself { get; } = itself;

    public IMethod? SourceClone { get; } = sourceClone;

    public IMethod? RenamedClone { get; } = renamedClone;

    public UnheldSlot? Unheld { get; } = unheld;
}

internal static class NewtypeConversionRules
{
    public static NewtypeConversionPlan Plan(IConcreteType clone, IMistType sourceType, INewtypeEntities entities)
    {
        if(DefinitionOf(sourceType) is not { } source
            || (!source.Modifiers.IsIntrinsic && !IsWithinTheEmittersReach(clone, source, entities)))
        {
            return Nothing();
        }

        var itself = entities.SelfType(clone);

        if(!IsCopyable(source))
        {
            return ThroughClone(clone, itself, source, null, entities);
        }

        if(source.Modifiers.IsIntrinsic)
        {
            return Of(NewtypeConversionKind.Wrapped, source, itself);
        }

        return FirstUnheld(clone, source, entities) is { } unheld
            ? ThroughClone(clone, itself, source, unheld, entities)
            : Of(NewtypeConversionKind.Copied, source, itself);
    }

    public static NewtypeConversionPlan PlanDerived(IConcreteType clone, IMistType sourceType, INewtypeEntities entities)
    {
        return !clone.CastOperators.Any(entities.IsCloneConversion)
            && sourceType is not IConstructedType { Enclosing: not null }
            && DefinitionOf(sourceType) is { } source
            && entities.HasDerivedClone(source)
            && !IsCopyable(source)
            && IsWithinTheEmittersReach(clone, source, entities)
            && FirstUnheld(clone, source, entities) is null
                ? Of(NewtypeConversionKind.Derived, source, entities.SelfType(clone))
                : Nothing();
    }

    public static bool IsCopyable(IConcreteType source)
    {
        return source is IStructType || source.Modifiers.IsReadonly;
    }

    private static IConcreteType? DefinitionOf(IMistType sourceType)
    {
        return ((sourceType as IConstructedType)?.Definition ?? sourceType) as IConcreteType;
    }

    private static NewtypeConversionPlan Nothing()
    {
        return new NewtypeConversionPlan(NewtypeConversionKind.None, null, null, null, null, null);
    }

    private static NewtypeConversionPlan Of(NewtypeConversionKind kind, IConcreteType source, IMistType itself)
    {
        return new NewtypeConversionPlan(kind, source, itself, null, null, null);
    }

    private static bool IsWithinTheEmittersReach(IConcreteType clone, IConcreteType source, INewtypeEntities entities)
    {
        if(clone.TypeParameters.Any(entities.IsPack) || source.TypeParameters.Any(entities.IsPack))
        {
            return false;
        }

        var insideAGeneric = DeclaringChain.Outward(clone.DeclaringType).OfType<IMemberType>().Any(enclosing => enclosing.TypeParameters.Count > 0);

        return !insideAGeneric
            || DeclaringChain.Outward(source).OfType<IMemberType>()
                .All(enclosing => enclosing.Modifiers.Accessibility is Accessibility.Public or Accessibility.Internal);
    }

    private static NewtypeConversionPlan ThroughClone(
        IConcreteType clone, IMistType itself, IConcreteType source, UnheldSlot? unheld, INewtypeEntities entities)
    {
        if(DeclaredClone(source, entities) is { } sourceClone
            && clone.Methods.FirstOrDefault(method => entities.SharesDeclaration(method, sourceClone)) is { } renamedClone)
        {
            return new NewtypeConversionPlan(NewtypeConversionKind.Cloned, source, itself, sourceClone, renamedClone, null);
        }

        return unheld is null
            ? Nothing()
            : new NewtypeConversionPlan(NewtypeConversionKind.Unheld, source, itself, null, null, unheld);
    }

    private static IMethod? DeclaredClone(IConcreteType source, INewtypeEntities entities)
    {
        var itself = entities.SelfType(source);
        var clonable = source.BaseAbstractTypes.Any(abstractBase => abstractBase is IConstructedType { TypeArguments: [var argument] } constructed
            && constructed.Definition.FullyQualifiedName == WellKnownTypes.IClonable.FullyQualifiedName
            && argument.FullyQualifiedName == itself.FullyQualifiedName);

        return clonable
            ? source.Methods.FirstOrDefault(method => method is { Name: "Clone", Parameters.Count: 0, Modifiers.IsStatic: false } && entities.HasBody(method))
            : null;
    }

    private static UnheldSlot? FirstUnheld(IConcreteType clone, IConcreteType source, INewtypeEntities entities)
    {
        UnheldSlot? unheld(string member, IMistType renamed, IMistType declared)
        {
            var closed = entities.Close(declared);

            return renamed.FullyQualifiedName == closed.FullyQualifiedName ? null : new UnheldSlot(member, renamed, closed);
        }

        var fields = clone.Fields.Where(field => !field.Modifiers.IsStatic)
            .Zip(source.Fields.Where(field => !field.Modifiers.IsStatic))
            .Select(slot => unheld(slot.First.Name, slot.First.Type, slot.Second.Type));

        var properties = clone.Properties.Where(property => !property.Modifiers.IsStatic)
            .Zip(source.Properties.Where(property => !property.Modifiers.IsStatic))
            .Select(slot => unheld(slot.First.Name, slot.First.Type, slot.Second.Type));

        return fields.Concat(properties).FirstOrDefault(slot => slot is not null)
            ?? (clone.BaseType is { } renamedBase && source.BaseType is { } declaredBase
                ? unheld(declaredBase.Name, renamedBase, declaredBase)
                : null);
    }
}