using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider.Conversions;

internal readonly struct CSharpConversions : IEmittedConversions
{
    public IUnionRepresentation Unions => UnionRepresentation.Instance;

    public IEmittedArgument Describe(Expression value, TypeInterner interner)
    {
        return new EmittedArgument(value, interner);
    }

    public bool SameTarget(IMistType left, IMistType right, TypeInterner interner)
    {
        return EmittedConversion.SameTarget(left, right, interner);
    }

    public IReadOnlyList<IMistType>? Best(
        List<IReadOnlyList<IMistType>> signatures, IReadOnlyList<IEmittedArgument> arguments, TypeInterner interner)
    {
        return ConstraintSignatureOrder.Best(signatures, arguments, interner);
    }

    public bool MayBeBest(
        IReadOnlyList<IMistType> signature, List<IReadOnlyList<IMistType>> others, IReadOnlyList<IEmittedArgument> arguments, TypeInterner interner)
    {
        return ConstraintSignatureOrder.MayBeBest(signature, others, arguments, interner);
    }

    public bool IsSame(IMistType left, IMistType right, TypeInterner? interner)
    {
        return EmittedType.IsSame(left, right, interner);
    }

    public bool HasStandardConversion(IMistType from, IMistType to, TypeInterner? interner)
    {
        return StandardConversion.Exists(from, to, interner);
    }

    public IMistType Stored(IMistType type, TypeInterner interner)
    {
        return EmittedType.Stored(type, interner);
    }

    public IMistType? Definition(IMistType type)
    {
        return EmittedType.Definition(type);
    }

    public IMistType? NullableValue(IMistType type)
    {
        return EmittedType.NullableValue(type);
    }

    public IReadOnlyList<IMistType>? Elements(IMistType type)
    {
        return EmittedType.Elements(type);
    }

    public bool IsValue(IMistType type)
    {
        return EmittedType.IsValue(type);
    }

    public bool IsPrimitive(IMistType type)
    {
        return EmittedType.IsPrimitive(type);
    }

    public bool IsRoot(IMistType type)
    {
        return EmittedType.IsRoot(type);
    }

    public bool IsDynamic(IMistType type)
    {
        return EmittedType.IsDynamic(type);
    }

    public bool IsForeign(IMistType type)
    {
        return EmittedType.IsForeign(type);
    }

    public bool IsReference(IMistType type)
    {
        return StandardConversion.IsReference(type);
    }

    public bool HasEquality(IMistType newtype, IMistType constant, TypeInterner interner)
    {
        return EmittedEquality.Exists(newtype, constant, interner);
    }

    public bool JoinsText(IMistType operand, TypeInterner interner)
    {
        return RefStructText.Joins(operand, interner);
    }

    public bool FitsTextHole(IMistType held, TypeInterner interner)
    {
        return RefStructText.IsCharacters(held) || RefStructText.InHole(held, interner) is not null;
    }

    public IReadOnlyList<ConversionFunction> TextRivals(IMistType held)
    {
        return RefStructText.Rivals(held);
    }
}