using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;

namespace Mist.Common.Diagnostics;

/// Uses invariant culture and slot-free fallback text so rendering failures still yield a stable message.
public static class DiagnosticRenderer
{
    private static readonly ConcurrentDictionary<MistDiagnostic, TemplateParse> Parsed =
        new(ReferenceEqualityComparer.Instance);

    public static string Render(Diagnostic diagnostic)
    {
        if(diagnostic.LegacyText is not null)
        {
            return diagnostic.LegacyText;
        }

        return diagnostic.RendersFallback
            ? Fallback(diagnostic.Descriptor)
            : Render(diagnostic.Descriptor, diagnostic.Arguments);
    }

    public static string Render(MistDiagnostic descriptor, ImmutableArray<SlotValue> arguments)
    {
        try
        {
            return Parsed.GetOrAdd(descriptor, Parse).Segments is { } segments
                && TemplateExpansion.Expand(segments, new DescriptorArguments(descriptor, arguments)) is { } text
                ? text
                : Fallback(descriptor);
        }
        catch(Exception exception) when(exception is not OutOfMemoryException)
        {
            return Fallback(descriptor);
        }
    }

    public static string Fallback(MistDiagnostic descriptor)
    {
        return descriptor.Title + ". The message could not be rendered; an internal compiler error reported alongside says why.";
    }

    public static string Render(SlotValue value)
    {
        return value switch
        {
            NameValue name => name.Name,
            TypeValue type => type.Spelling,
            SymbolValue symbol => symbol.Spelling,
            PathValue path => path.Path,
            QuantityValue integer => integer.Value.ToString(CultureInfo.InvariantCulture),
            BooleanValue boolean => boolean.Value ? "true" : "false",
            EnumValue token => token.Token,
            TextValue text => text.Text,
            SequenceValue sequence => string.Join(sequence.Separator, sequence.Items.Select(item => sequence.ItemPrefix + Render(item) + sequence.ItemSuffix)),
            OptionalValue optional => optional.Value is null ? "" : Render(optional.Value),
            _ => "",
        };
    }

    private static TemplateParse Parse(MistDiagnostic descriptor)
    {
        return TemplateParser.Parse(descriptor.Template);
    }
}