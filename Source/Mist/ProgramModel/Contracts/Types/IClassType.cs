namespace Mist.ProgramModel.Contracts.Types;

public interface IClassType : IConcreteType
{
    bool IsAbstract { get; }
}