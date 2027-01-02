using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction;

internal sealed class SlotAbstracts(TypeInterner? interner, Action<AbstractType>? complete = null) : ISlotAbstracts, IDisposable
{
    private IEnumerator<(IMistType Type, AbstractType Definition, TypeSubstitution Substitution)>? cursor;

    public void Start(IReadOnlyList<IMistType> roots)
    {
        cursor = AbstractInheritance.Reached(roots, interner, complete).GetEnumerator();
    }

    public bool MoveNext()
    {
        return cursor!.MoveNext();
    }

    public IAbstractType Definition => cursor!.Current.Definition;

    public IMistType Closing => cursor!.Current.Type;

    public void Dispose()
    {
        cursor?.Dispose();
    }
}

internal sealed class SlotBindings : ISlotBindings
{
    private readonly List<TypeParameter> slots = [];
    private readonly List<IMistType?> fillers = [];

    public void Add(ITypeSlot slot, IMistType? filler)
    {
        slots.Add((TypeSlot)slot);
        fillers.Add(filler);
    }

    public TypeSubstitution Build()
    {
        return TypeSubstitution.ForParameters(slots, fillers);
    }
}

internal sealed class SlotEntities(TypeInterner? interner) : ISlotEntities
{
    public static readonly SlotEntities Uninterned = new(null);

    public ITypeSlot Declared(ITypeSlot slot)
    {
        return ((TypeSlot)slot).Declared;
    }

    public IMistType? Optional(ITypeSlot slot)
    {
        return ((TypeSlot)slot).Optional;
    }

    public IMistType? CloneSource(IConcreteType type)
    {
        return ((ConcreteType)type).CloneSourceType;
    }

    public IMistType Apply(IMistType receiver, IMistType written)
    {
        return TypeSubstitution.ForReceiver(receiver as ConstructedType).Apply(written, interner);
    }

    public IMistType Expand(IMistType receiver, ITypeAlias alias, IReadOnlyList<IMistType> arguments, IMistType written)
    {
        return TypeSubstitution.ForReceiver(receiver as ConstructedType)
            .Extend(TypeSubstitution.ForParameters(((TypeAlias)alias).TypeParametersList, arguments)).Apply(written, interner);
    }

    public IMistType Construct(IMemberType nested, IReadOnlyList<IMistType> arguments, IMistType receiver)
    {
        return TypeSubstitution.Construct(nested, arguments, receiver as ConstructedType, interner);
    }

    public IMistType Substitute(ITypeSlot slot, IReadOnlyList<IMistType> arguments, IMistType written)
    {
        return TypeSubstitution.ForParameters(((TypeSlot)slot).TypeParametersList, arguments).Apply(written, interner);
    }

    public IMistType Replace(ITypeSlot slot, IMistType present, IMistType written)
    {
        return TypeSubstitution.ForParameters([(TypeSlot)slot], [present]).Apply(written, interner);
    }

    public IMistType Reference(ITypeParameter receiver, ITypeSlot slot, IMistType closing, IReadOnlyList<IMistType> arguments)
    {
        return TypeSlots.Reference((TypeParameter)receiver, (TypeSlot)slot, closing, arguments, interner);
    }
}