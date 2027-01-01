using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Contracts;

internal enum SuppliedBase
{
    None,
    Object,
    ValueType,
    Array,
}

internal interface IUnionRepresentation
{
    SuppliedBase Base(ClassType type);
    bool Supplies(IMistType held, AbstractType contract);
    bool ResolvesAmbiguity(IMistType source, List<IMistType> fits);
    ConversionEvidence Check(Expression written, IMistType slot);
    ConversionEvidence Check(IMistType from, IMistType to);
    bool Rooted(IMistType type);
    bool Spelt(IMistType left, IMistType right);
}