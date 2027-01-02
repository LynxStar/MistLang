using System.Collections.Immutable;

namespace Mist.Common.Diagnostics;

internal sealed class DescriptorArguments(MistDiagnostic descriptor, ImmutableArray<SlotValue> arguments) : ITemplateArguments
{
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
}