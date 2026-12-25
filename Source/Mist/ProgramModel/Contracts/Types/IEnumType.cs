namespace Mist.ProgramModel.Contracts.Types;

public interface IEnumType : IMistType, IHasAttributes
{
    IMistType? UnderlyingType { get; }

    bool IsFlags { get; }

    IReadOnlyList<IEnumMember> Members { get; }
}