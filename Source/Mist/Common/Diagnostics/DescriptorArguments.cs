using System.Collections.Immutable;

namespace Mist.Common.Diagnostics;

internal sealed class DescriptorArguments(MistDiagnostic descriptor, ImmutableArray<SlotValue> arguments) : ISchemaArguments
{
    public string Template => descriptor.Template;

    public int SlotCount => descriptor.Slots.Length;

    public int ArgumentCount => arguments.Length;

    public string SlotName(int slot)
    {
        return descriptor.Slots[slot].Name;
    }

    public bool IsSupplied(int argument)
    {
        return arguments[argument] is not null;
    }

    public bool IsAbsent(int argument)
    {
        return arguments[argument] is OptionalValue { Value: null };
    }

    public string Text(int argument)
    {
        return DiagnosticRenderer.Render(arguments[argument]);
    }

    public int SlotKind(int slot)
    {
        return (int)descriptor.Slots[slot].Kind;
    }

    public int? SlotElementKind(int slot)
    {
        return (int?)descriptor.Slots[slot].ElementKind;
    }

    public ISlotValueReading? Argument(int argument)
    {
        return SlotValueReading.Of(arguments[argument]);
    }

    public string KindName(int kind)
    {
        return ((SlotKind)kind).ToString();
    }
}