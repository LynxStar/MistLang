using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class DelegateShape
{
    private static Facts Adapter { get; } = new();

    public static IFunctionType? Of(IMistType type)
    {
        return DelegateProjection.Of(type, Adapter);
    }

    public static IMistType Projected(IMistType type, TypeInterner interner)
    {
        return DelegateProjection.Projected(type, interner, Adapter);
    }

    public static bool UsesReferences(IMistType type)
    {
        return DelegateProjection.UsesReferences(type, Adapter);
    }

    public static bool SameShape(IFunctionType left, IFunctionType right)
    {
        return DelegateProjection.SameShape(left, right);
    }

    public static Method? InvokeOf(IMistType type)
    {
        return (Method?)DelegateProjection.InvokeOf(type, Adapter);
    }

    private sealed class Facts : IDelegateFacts
    {
        public IConstructedType? Construction(IMistType type)
        {
            return type as ConstructedType;
        }

        public IConcreteType? Concrete(IMistType type)
        {
            return type as ConcreteType;
        }

        public IClosingSubstitution ForReceiver(IMistType type)
        {
            return TypeSubstitution.ForReceiver(type as ConstructedType);
        }

        public IMistType Apply(IClosingSubstitution closing, IMistType type)
        {
            return ((TypeSubstitution)closing).Apply(type, interner: null);
        }

        public IFunctionType Function(IReadOnlyList<IMistType> inputs, IMistType result)
        {
            return new FunctionType(inputs, result);
        }

        public IFunctionType Intern(object interner, IFunctionType shape, IMistType original)
        {
            return ((TypeInterner)interner).GetOrCreateFunctionType(shape.ParameterTypes, shape.ReturnType, clrDelegateType: original);
        }
    }
}