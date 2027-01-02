using System.Collections.Immutable;

namespace Mist.Common.Diagnostics;

internal static class TemplateSlots
{
    public static IReadOnlyList<string> Placeholders(ImmutableArray<TemplateSegment> segments)
    {
        var names = new List<string>();
        Collect(segments, names);
        return names;
    }

    public static IReadOnlyList<string> Conditionals(ImmutableArray<TemplateSegment> segments)
    {
        return [.. segments.OfType<TemplateConditional>().Select(conditional => conditional.Name)];
    }

    public static bool ArePositional(ImmutableArray<TemplateSegment> segments)
    {
        var names = Placeholders(segments);
        return names.Count > 0 && names.All(TemplateName.IsIndex);
    }

    private static void Collect(ImmutableArray<TemplateSegment> segments, List<string> names)
    {
        foreach(var segment in segments)
        {
            switch(segment)
            {
                case TemplatePlaceholder placeholder:
                    names.Add(placeholder.Name);
                    break;
                case TemplateConditional conditional:
                    names.Add(conditional.Name);
                    Collect(conditional.Body, names);
                    break;
            }
        }
    }
}