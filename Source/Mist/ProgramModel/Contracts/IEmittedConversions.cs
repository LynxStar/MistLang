using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Contracts;

internal interface IEmittedArgument
{
    bool Contains<T>() where T : Expression;
    ConversionEvidence To(IMistType target);
    ConversionEvidence ToPresentValue(IMistType held);
    ConversionEvidence StandardTo(IMistType target, Func<IFunctionType, bool> accepts);
}

internal interface IEmittedConversions
{
    IUnionRepresentation Unions { get; }
    IEmittedArgument Describe(Expression value, TypeInterner interner);
    bool IsSame(IMistType left, IMistType right, TypeInterner? interner);
    bool HasStandardConversion(IMistType from, IMistType to, TypeInterner? interner);
    IMistType Stored(IMistType type, TypeInterner interner);
    IMistType? Definition(IMistType type);
    IMistType? NullableValue(IMistType type);
    IReadOnlyList<IMistType>? Elements(IMistType type);
    bool IsValue(IMistType type);
    bool IsReference(IMistType type);
    bool IsRoot(IMistType type);
    bool IsDynamic(IMistType type);
    bool IsForeign(IMistType type);

    bool HasEquality(IMistType newtype, IMistType constant, TypeInterner interner);
    bool JoinsText(IMistType operand, TypeInterner interner);
    bool FitsTextHole(IMistType held, TypeInterner interner);
    IReadOnlyList<ConversionFunction> TextRivals(IMistType held);
}