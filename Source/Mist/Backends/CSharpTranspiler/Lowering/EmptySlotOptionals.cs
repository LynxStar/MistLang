using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The empty value of an optional of an associated type slot, in the abstract that declares the slot. The optional is
/// spelled as the bare C# type parameter, whose <c>default</c> is null only at a reference type. Where a conformer fills
/// the slot with anything else, <c>default</c> would be a present value, so the empty value stays <c>null</c>, which C#
/// refuses there.
/// </summary>
internal sealed class EmptySlotOptionals : IDisposable
{
    [ThreadStatic]
    private static EmptySlotOptionals? current;

    private readonly Lazy<HashSet<TypeSlot>> valued;

    private EmptySlotOptionals(IEnumerable<ConcreteType> conformers)
    {
        valued = new(() => conformers.SelectMany(Valued).ToHashSet<TypeSlot>(ReferenceEqualityComparer.Instance));
    }

    public static IDisposable Enter(IEnumerable<ConcreteType> conformers)
    {
        current = new EmptySlotOptionals(conformers);
        return current;
    }

    public static string Spelled(IMistType optional)
    {
        return OptionalUnion.InnerType(optional) is TypeSlot { TypeParametersList.Count: 0 } slot && current is { } scope
            && !TypeNameEmitter.IsValueKind(slot) && !TypeNameEmitter.IsHeldByReference(slot) && !scope.valued.Value.Contains(slot)
            ? $"default({TypeNameEmitter.Emit(slot)})!"
            : "null";
    }

    private static IEnumerable<TypeSlot> Valued(ConcreteType conformer)
    {
        return AbstractInheritance.Reached(SlotLift.Reached(conformer), interner: null)
            .SelectMany(reached => reached.Definition.TypeSlotsList)
            .Where(slot => slot.TypeParametersList.Count == 0 && TypeSlots.Filler(slot, conformer) is { } filler && !TypeNameEmitter.IsHeldByReference(filler));
    }

    public void Dispose()
    {
        current = null;
    }
}