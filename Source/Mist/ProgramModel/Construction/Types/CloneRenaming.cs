using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Types;

/// <summary>
/// A generic source named with type arguments inside its clone's body names the newtype exactly when some
/// instance of the newtype is a clone of that construction (newtypes spec Requirement 3.2). In a newtype over
/// a Box of int, a Box of T is the newtype and a Box of string stays a Box; in a generic newtype over a Box
/// of its own V, a Box of string is that newtype of string.
/// </summary>
internal sealed class CloneRenaming : ICloneFacts
{
    private static CloneMatcher Matcher { get; } = new(new CloneRenaming());

    public static IMistType? Rename(Scope scope, IMistType definition, IReadOnlyList<IMistType> arguments, TypeInterner interner)
    {
        return Matcher.Rename(scope, definition, arguments, interner);
    }

    public object? Parent(object scope)
    {
        return ((Scope)scope).Parent;
    }

    public bool IsCloneScope(object scope)
    {
        return scope is CloneScope;
    }

    public IMistType Source(object scope)
    {
        return ((CloneScope)scope).Source;
    }

    public IMistType? Target(object scope)
    {
        return ((CloneScope)scope).Clone;
    }

    public IReadOnlyList<IMistType>? Pattern(object scope)
    {
        return ((CloneScope)scope).Arguments;
    }

    public IReadOnlyList<IMistType> Parameters(IMistType clone)
    {
        return ((ConcreteType)clone).TypeParametersList;
    }

    public bool IsParameter(IMistType entity)
    {
        return entity is TypeParameter;
    }

    public IConstructedType? Construction(IMistType entity)
    {
        return entity as ConstructedType;
    }

    public IUnionType? Union(IMistType entity)
    {
        return entity as UnionType;
    }

    public INamedTupleType? Named(IMistType entity)
    {
        return entity as NamedTupleType;
    }

    public ITupleType? Tuple(IMistType entity)
    {
        return entity as TupleType;
    }

    public IFunctionType? Signature(IMistType entity)
    {
        return entity as FunctionType;
    }

    public IReadOnlyList<IMistType>? PackElements(IMistType entity)
    {
        return entity is LiftedType { Value: TypePackValue pack } ? TypeParts.Elements(pack).Items : null;
    }

    public IMistType Domain(IMistType pack)
    {
        return ((LiftedType)pack).Type;
    }

    public IMistType Construct(object interner, IMistType definition, IReadOnlyList<IMistType> arguments, IMistType? enclosing)
    {
        return ((TypeInterner)interner).GetOrCreateConstructedType(definition, arguments, (ConstructedType?)enclosing);
    }

    public IMistType MakeUnion(object interner, IReadOnlyList<IMistType> parts)
    {
        return ((TypeInterner)interner).GetOrCreateUnionType(parts);
    }

    public IMistType NameTuple(IMistType underlying, INamedTupleType original)
    {
        return new NamedTupleType((TupleType)underlying, original.ElementNames);
    }

    public IMistType MakeTuple(object interner, IReadOnlyList<IMistType> elements)
    {
        return ((TypeInterner)interner).GetOrCreateTupleType(elements);
    }

    public IMistType MakeFunction(object interner, IReadOnlyList<IMistType> inputs, IMistType result, bool isPure)
    {
        return ((TypeInterner)interner).GetOrCreateFunctionType(inputs, result, isPure);
    }

    public IMistType Lift(object interner, IMistType domain, IReadOnlyList<IMistType> elements)
    {
        return ((TypeInterner)interner).LiftPack(domain, new TypePackValue(elements));
    }
}