using System.Collections.Immutable;
using System.Text;

namespace Mist.Common.Diagnostics;

internal sealed class TemplateParse(ImmutableArray<TemplateSegment>? segments, string? error)
{
    public ImmutableArray<TemplateSegment>? Segments { get; } = segments;

    public string? Error { get; } = error;
}

internal sealed class TemplateParser
{
    private readonly string template;
    private int position;
    private string? error;

    private TemplateParser(string template)
    {
        this.template = template;
    }

    public static TemplateParse Parse(string template)
    {
        var parser = new TemplateParser(template);
        var segments = parser.ReadSegments(insideConditional: false);
        return new TemplateParse(segments, parser.error);
    }

    private ImmutableArray<TemplateSegment>? ReadSegments(bool insideConditional)
    {
        var segments = ImmutableArray.CreateBuilder<TemplateSegment>();
        var literal = new StringBuilder();

        while(position < template.Length && !(insideConditional && IsClosing()))
        {
            var current = template[position];
            if(current is not ('{' or '}'))
            {
                _ = literal.Append(current);
                position++;
            }
            else if(IsDoubled(current))
            {
                _ = literal.Append(current);
                position += 2;
            }
            else if(current == '}')
            {
                error = $"unescaped '}}' at offset {position}";
                return null;
            }
            else
            {
                Flush(literal, segments);
                if(ReadSlot(insideConditional) is not { } slot)
                {
                    return null;
                }

                segments.Add(slot);
            }
        }

        Flush(literal, segments);
        return segments.ToImmutable();
    }

    private TemplateSegment? ReadSlot(bool insideConditional)
    {
        var open = position;
        var close = template.IndexOfAny(['}', '?'], open + 1);
        if(close < 0)
        {
            error = $"unclosed '{{' at offset {open}";
            return null;
        }

        var name = template[(open + 1)..close];
        if(!TemplateName.IsValid(name))
        {
            error = $"placeholder '{name}' at offset {open} is not a slot name or a positional index";
            return null;
        }

        if(template[close] == '}')
        {
            position = close + 1;
            return new TemplatePlaceholder(name);
        }

        if(insideConditional)
        {
            error = $"conditional '{name}' at offset {open} is nested inside another conditional";
            return null;
        }

        position = close + 1;
        if(ReadSegments(insideConditional: true) is not { } body)
        {
            return null;
        }

        if(position == template.Length)
        {
            error = $"unclosed conditional '{name}'";
            return null;
        }

        position++;
        return new TemplateConditional(name, body);
    }

    private bool IsClosing()
    {
        return template[position] == '}' && !IsDoubled('}');
    }

    private bool IsDoubled(char brace)
    {
        return position + 1 < template.Length && template[position + 1] == brace;
    }

    private static void Flush(StringBuilder literal, ImmutableArray<TemplateSegment>.Builder segments)
    {
        if(literal.Length > 0)
        {
            segments.Add(new TemplateLiteral(literal.ToString()));
            _ = literal.Clear();
        }
    }
}