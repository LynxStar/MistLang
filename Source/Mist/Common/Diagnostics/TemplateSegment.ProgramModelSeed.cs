using System.Collections.Immutable;

namespace Mist.Common.Diagnostics;

internal class TemplateSegment
{
    protected TemplateSegment()
    {
    }
}

internal sealed class TemplateLiteral(string text) : TemplateSegment
{
    public string Text { get; } = text;
}

internal sealed class TemplatePlaceholder(string name) : TemplateSegment
{
    public string Name { get; } = name;
}

internal sealed class TemplateConditional(string name, ImmutableArray<TemplateSegment> body) : TemplateSegment
{
    public string Name { get; } = name;

    public ImmutableArray<TemplateSegment> Body { get; } = body;
}