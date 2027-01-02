using System.Collections.Immutable;
using System.Reflection;
using Mist.Common.Diagnostics;

namespace Mist.Tests.Common.Diagnostics;

[Trait("Tier", "1")]
public sealed class DiagnosticTemplateContractTests
{
    [Theory]
    [InlineData("", "")]
    [InlineData("a {name} b", "'a '<name>' b'")]
    [InlineData("{{{name}}}", "'{'<name>'}'")]
    [InlineData("{a?{b}}", "<a?<b>>")]
    [InlineData("{a?}", "<a?>")]
    [InlineData("x{a? {{y}} {b}!}z", "'x'<a?' {y} '<b>'!'>'z'")]
    [InlineData("{_a1}{00}{0000000000000000000007}", "<_a1><00><0000000000000000000007>")]
    public void ATemplateParsesIntoItsSegmentsInOrder(string template, string expected)
    {
        var parse = TemplateParser.Parse(template);

        Assert.Null(parse.Error);
        Assert.Equal(expected, Shape(parse.Segments!.Value));
    }

    [Theory]
    [InlineData("ab}", "unescaped '}' at offset 2")]
    [InlineData("{{}", "unescaped '}' at offset 2")]
    [InlineData("ab{name", "unclosed '{' at offset 2")]
    [InlineData("ab{", "unclosed '{' at offset 2")]
    [InlineData("a{}", "placeholder '' at offset 1 is not a slot name or a positional index")]
    [InlineData("a{1b}", "placeholder '1b' at offset 1 is not a slot name or a positional index")]
    [InlineData("a{b-c}", "placeholder 'b-c' at offset 1 is not a slot name or a positional index")]
    [InlineData("a{\u00e9}", "placeholder '\u00e9' at offset 1 is not a slot name or a positional index")]
    [InlineData("a{\u0661}", "placeholder '\u0661' at offset 1 is not a slot name or a positional index")]
    [InlineData("a{2147483648?b}", "placeholder '2147483648' at offset 1 is not a slot name or a positional index")]
    [InlineData("{a?b{c?d}}", "conditional 'c' at offset 4 is nested inside another conditional")]
    [InlineData("{a?b{c", "unclosed '{' at offset 4")]
    [InlineData("{a?b{}}", "placeholder '' at offset 4 is not a slot name or a positional index")]
    [InlineData("{a? b", "unclosed conditional 'a'")]
    [InlineData("{a? b}}", "unclosed conditional 'a'")]
    public void AMalformedTemplateNamesItsFaultAndOffset(string template, string expected)
    {
        var parse = TemplateParser.Parse(template);

        Assert.Null(parse.Segments);
        Assert.Equal(expected, parse.Error);
    }

    [Fact]
    public void SlotsAreListedInWrittenOrderWithRepeatsAndConditionalBodies()
    {
        var segments = TemplateParser.Parse("{b}{a?{b}{c}}{d?}{b}").Segments!.Value;

        Assert.Equal(["b", "a", "b", "c", "d", "b"], TemplateSlots.Placeholders(segments));
        Assert.Equal(["a", "d"], TemplateSlots.Conditionals(segments));
    }

    [Theory]
    [InlineData("{1?{0}}", true)]
    [InlineData("{0?{name}}", false)]
    public void AConditionalBodyCountsTowardsAPositionalTemplate(string template, bool positional)
    {
        Assert.Equal(positional, TemplateSlots.ArePositional(TemplateParser.Parse(template).Segments!.Value));
    }

    [Fact]
    public void AnEmptyValueKeepsItsConditionalBodyAndAnAbsentOneDropsIt()
    {
        var descriptor = DiagnosticFixtures.Descriptor("FIXTURE_EMPTY", "[{note?<{note}>}]", slots: [new Slot("note", SlotKind.Optional, SlotKind.Text)]);

        Assert.Equal("[<>]", DiagnosticRenderer.Render(descriptor, [new OptionalValue(SlotKind.Text, new TextValue(""))]));
        Assert.Equal("[]", DiagnosticRenderer.Render(descriptor, [new OptionalValue(SlotKind.Text, null)]));
    }

    [Fact]
    public void AnAbsentConditionalNeverReadsTheSlotsOfItsBody()
    {
        var descriptor = DiagnosticFixtures.Descriptor("FIXTURE_SKIPPED", "[{note?{ghost}}]", slots: [new Slot("note", SlotKind.Optional, SlotKind.Text)]);

        Assert.Equal("[]", DiagnosticRenderer.Render(descriptor, [new OptionalValue(SlotKind.Text, null)]));
        Assert.Equal(DiagnosticRenderer.Fallback(descriptor), DiagnosticRenderer.Render(descriptor, [new OptionalValue(SlotKind.Text, new TextValue("x"))]));
    }

    [Theory]
    [InlineData("{0}")]
    [InlineData("{0?text}")]
    public void ANullArgumentRendersTheFallback(string template)
    {
        var descriptor = DiagnosticFixtures.Descriptor("FIXTURE_NULL", template);

        Assert.Equal(DiagnosticRenderer.Fallback(descriptor), DiagnosticRenderer.Render(descriptor, [null!]));
    }

    [Fact]
    public void TheFirstSlotOfARepeatedNameIsRead()
    {
        var descriptor = DiagnosticFixtures.Descriptor("FIXTURE_REPEATED", "{a}{01}", slots: [new Slot("a", SlotKind.Text), new Slot("a", SlotKind.Text)]);

        Assert.Equal("xy", DiagnosticRenderer.Render(descriptor, [new TextValue("x"), new TextValue("y")]));
    }

    [Fact]
    public void TheSelectedTargetHoldsTheTemplateDecisions()
    {
        var target = typeof(DiagnosticTemplateContractTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        Assert.True(TemplateSyntax.TryParse("a{b?{c}}", out var segments, out _));

        Assert.All(
            [typeof(TemplateParser), typeof(TemplateName), typeof(TemplateSlots), typeof(TemplateExpansion), .. segments.Select(segment => segment.GetType())],
            type => Assert.Equal(target, type.Assembly.GetName().Name));
        Assert.Equal(
            target == typeof(DiagnosticRenderer).Assembly.GetName().Name,
            typeof(DiagnosticRenderer).Assembly.GetTypes().Any(type => type.Name.StartsWith(nameof(TemplateParser), StringComparison.Ordinal)));
    }

    private static string Shape(ImmutableArray<TemplateSegment> segments)
    {
        return string.Concat(segments.Select(segment => segment switch
        {
            TemplateLiteral literal => $"'{literal.Text}'",
            TemplatePlaceholder placeholder => $"<{placeholder.Name}>",
            TemplateConditional conditional => $"<{conditional.Name}?{Shape(conditional.Body)}>",
            _ => "unknown",
        }));
    }
}