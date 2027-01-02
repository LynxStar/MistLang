using System.Collections.Immutable;

namespace Mist.Common.Diagnostics;

/// Shared parsing keeps registry validation and rendering aligned: {name} and positional {0} substitute slots,
/// {{ and }} escape braces, and {name?text} includes its body only when the named Optional slot carries a value.
internal static class TemplateSyntax
{
    public static bool TryParse(string template, out ImmutableArray<TemplateSegment> segments, out string? error)
    {
        var parse = TemplateParser.Parse(template);
        segments = parse.Segments ?? [];
        error = parse.Error;
        return parse.Segments is not null;
    }

    public static bool IsPositional(ImmutableArray<TemplateSegment> segments)
    {
        return TemplateSlots.ArePositional(segments);
    }

    public static IEnumerable<string> Placeholders(ImmutableArray<TemplateSegment> segments)
    {
        return TemplateSlots.Placeholders(segments);
    }

    public static IEnumerable<string> ConditionalNames(ImmutableArray<TemplateSegment> segments)
    {
        return TemplateSlots.Conditionals(segments);
    }
}