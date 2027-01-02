using System.Collections.Immutable;
using System.Text;

namespace Mist.Common.Diagnostics;

internal interface ITemplateArguments
{
    int SlotCount { get; }

    int ArgumentCount { get; }

    string SlotName(int slot);

    bool IsSupplied(int argument);

    bool IsAbsent(int argument);

    string Text(int argument);
}

internal static class TemplateExpansion
{
    public static string? Expand(ImmutableArray<TemplateSegment> segments, ITemplateArguments arguments)
    {
        var text = new StringBuilder();
        return Append(text, segments, arguments) ? text.ToString() : null;
    }

    private static bool Append(StringBuilder text, ImmutableArray<TemplateSegment> segments, ITemplateArguments arguments)
    {
        foreach(var segment in segments)
        {
            switch(segment)
            {
                case TemplateLiteral literal:
                    _ = text.Append(literal.Text);
                    break;

                case TemplatePlaceholder placeholder:
                    if(ArgumentOf(placeholder.Name, arguments) is not { } argument)
                    {
                        return false;
                    }

                    _ = text.Append(arguments.Text(argument));
                    break;

                case TemplateConditional conditional:
                    if(ArgumentOf(conditional.Name, arguments) is not { } carrier)
                    {
                        return false;
                    }

                    if(!arguments.IsAbsent(carrier) && !Append(text, conditional.Body, arguments))
                    {
                        return false;
                    }

                    break;
            }
        }

        return true;
    }

    private static int? ArgumentOf(string name, ITemplateArguments arguments)
    {
        var position = TemplateName.IndexOf(name) ?? SlotOf(name, arguments);
        return position is { } found && found < arguments.ArgumentCount && arguments.IsSupplied(found) ? found : null;
    }

    private static int? SlotOf(string name, ITemplateArguments arguments)
    {
        for(var slot = 0; slot < arguments.SlotCount; slot++)
        {
            if(arguments.SlotName(slot) == name)
            {
                return slot;
            }
        }

        return null;
    }
}