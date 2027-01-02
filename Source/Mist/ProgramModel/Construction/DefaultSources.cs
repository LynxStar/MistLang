using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction;

internal sealed class DefaultSources : IDefaultSources
{
    private DefaultSources()
    {
    }

    public static DefaultSources Instance { get; } = new();

    public IEnumerable<IMistType> ZeroSources(IConcreteType declaration)
    {
        return Defaultability.StorageZeroSources((ConcreteType)declaration);
    }

    public ITupleType? NewtypeShape(IMistType type)
    {
        return Defaultability.NewtypeShape(type);
    }

    public IReadOnlyList<IMistType>? PackElements(IMistType type)
    {
        return type is LiftedType { Value: TypePackValue closed } ? closed.Elements : null;
    }

    public IMistType? SpreadOperand(IMistType type)
    {
        return (type as SpreadType)?.Operand;
    }

    public ITypeParameter? PackOf(ITypeParameter parameter)
    {
        return (parameter as PackElementType)?.Pack;
    }

    public IDefaultClosing Closing(IConstructedType construction)
    {
        return new ReceiverClosing(TypeSubstitution.ForReceiver((ConstructedType)construction));
    }

    private sealed class ReceiverClosing(TypeSubstitution arguments) : IDefaultClosing
    {
        public IMistType ArgumentFor(ITypeParameter parameter)
        {
            return arguments.Apply((TypeParameter)parameter, interner: null);
        }
    }
}