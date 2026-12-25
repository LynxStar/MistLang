using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramModel.Contracts.Types;

public interface IQualifiedType : IMistType
{
    IMistType ReferentType { get; }

    OwnershipKind Ownership { get; }

    bool IsReadonlyRef { get; }
}