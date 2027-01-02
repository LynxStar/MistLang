using System.Collections.Immutable;
using System.Reflection;
using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Text = Mist.Common.Source.SourceText;

namespace Mist.Tests.Common.Diagnostics;

[Trait("Tier", "1")]
public sealed class OccurrenceContractTests
{
    private static readonly SourceIdentity File = new(new Text("probe.mist", "ab\ncd\nef"));
    private static readonly MistDiagnostic Probe = DiagnosticFixtures.Descriptor("FIXTURE_OCCURRENCE", "placed {0}");

    private sealed record ForeignOrigin : NodeOrigin;

    [Fact]
    public void TheSelectedTargetAloneHoldsTheOccurrenceDecisions()
    {
        var target = typeof(OccurrenceContractTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var core = typeof(DiagnosticFactory).Assembly;

        foreach(var helper in new[] { typeof(LocationRules), typeof(OriginChain), typeof(ArgumentSchema), typeof(OccurrenceValidation) })
        {
            Assert.Equal(target, helper.Assembly.GetName().Name);
            Assert.Equal(target == core.GetName().Name, core.GetType(helper.FullName!) is not null);
        }
    }

    [Theory]
    [InlineData("range", 0, 9, "span [0, +9) does not fit 'probe.mist' (8 characters)")]
    [InlineData("range", int.MaxValue, int.MaxValue, "span [2147483647, +2147483647) does not fit 'probe.mist' (8 characters)")]
    [InlineData("point", -1, 0, "span [-1, +0) does not fit 'probe.mist' (8 characters)")]
    [InlineData("project", int.MaxValue, 1, "span [2147483647, +1) does not fit 'probe.mist' (8 characters)")]
    [InlineData("generated", 1, int.MaxValue, "span [1, +2147483647) does not fit 'probe.mist' (8 characters)")]
    [InlineData("generated", 2, -1, "span [2, +-1) does not fit 'probe.mist' (8 characters)")]
    public void AMisfitNamesItsSpanWithoutOverflow(string shape, int start, int length, string expected)
    {
        var placed = DiagnosticHelper.Place(MakeLocation(shape, start, length));

        Assert.Equal(new Absent(AbsenceReason.OutOfBounds), placed.Location);
        Assert.Equal(expected, placed.BoundsFault);
        Assert.True(placed.Frames.IsDefault);
    }

    [Fact]
    public void LocationsWithoutASpanAreNotBoundsChecked()
    {
        Location[] locations =
        [
            new FileOnly("a.mist"),
            new ProjectLocation("mist.toml", null),
            new GeneratedLocation("out.cs", default, null),
            new ExternalLocation("System.Runtime", "System.String"),
            new Absent(AbsenceReason.TestOrigin),
        ];

        Assert.All(locations, location => Assert.Equal((location, null), (DiagnosticHelper.Place(location).Location, DiagnosticHelper.Place(location).BoundsFault)));
    }

    [Fact]
    public void ContainmentDoesNotOverflowOrReadAMappedRange()
    {
        var outer = new SourceRange(File, 0, 5);
        var mapped = MakeLocation("generated", 1, 1);

        Assert.False(outer.Contains(new SourceRange(File, int.MaxValue, 1)));
        Assert.True(new SourceRange(File, 1, int.MaxValue).Contains(outer with { Offset = 2 }));
        Assert.False(outer.Contains(mapped));
        Assert.True(mapped.Contains(MakeLocation("generated", 1, 1)));
    }

    [Fact]
    public void AChainAtTheDepthLimitStillReachesItsRoot()
    {
        var resolved = Resolve(Chain(new ParsedOrigin(File.Text), 100), 3, 2);

        Assert.Equal(new SourceRange(File, 3, 2), resolved.Location);
        Assert.Equal(100, resolved.Frames.Length);
        Assert.All(resolved.Frames, frame => Assert.Equal(new SynthesisFrame("link"), frame));
    }

    [Fact]
    public void AChainOneLinkPastTheLimitKeepsAFramePerVisitedLink()
    {
        var resolved = Resolve(Chain(new ParsedOrigin(File.Text), 101), 3, 2);

        Assert.Equal(new Absent(AbsenceReason.SyntheticWithoutRoot), resolved.Location);
        Assert.Equal(102, resolved.Frames.Length);
        Assert.Equal(new TruncatedFrame(100, Cyclic: false), resolved.Frames[^1]);
    }

    [Theory]
    [InlineData("none", AbsenceReason.SyntheticWithoutRoot)]
    [InlineData("foreign", AbsenceReason.Unavailable)]
    [InlineData("misfit", AbsenceReason.OutOfBounds)]
    public void AnUnusableRootKeepsTheFramesThatReachedIt(string root, AbsenceReason expected)
    {
        NodeOrigin? end = root switch
        {
            "none" => null,
            "foreign" => new ForeignOrigin(),
            _ => new ParsedOrigin(File.Text),
        };

        var resolved = Resolve(Chain(end, 2), 7, 2);

        Assert.Equal(new Absent(expected), resolved.Location);
        Assert.Equal<Frame>([new SynthesisFrame("link"), new SynthesisFrame("link")], resolved.Frames);
        Assert.Equal(root == "misfit" ? "span [7, +2) does not fit 'probe.mist' (8 characters)" : null, resolved.BoundsFault);
    }

    [Fact]
    public void AForeignOriginIsUnavailableWithoutFrames()
    {
        var resolved = Resolve(new ForeignOrigin(), 0, 1);

        Assert.Equal(new Absent(AbsenceReason.Unavailable), resolved.Location);
        Assert.Empty(resolved.Frames);
    }

    [Theory]
    [InlineData("broken template", "the template does not parse: unclosed '{' at offset 0")]
    [InlineData("missing position", "placeholder {2} has no argument (1 supplied)")]
    [InlineData("argument count", "2 slots declared but 1 arguments supplied")]
    [InlineData("slot kind", "slot 'a' is Name but the argument is Quantity")]
    [InlineData("no element kind", "slot 'a' carries Name but the argument carries ")]
    [InlineData("first slot wins", "slot 'a' is null")]
    [InlineData("nested sequence", "slot 'a' item 1 its value item 0 carries Name but its value is Text")]
    [InlineData("unused position", "argument 1 has a null item 0")]
    public void ASchemaBreachIsReportedExactly(string shape, string expected)
    {
        var (template, slots, values) = Breach(shape);
        var descriptor = DiagnosticFixtures.Descriptor("FIXTURE_BREACH", template, slots: slots);

        var admission = DiagnosticFactory.Create(descriptor, new FileOnly("a.mist"), PipelineStage.Lexing, values.AsSpan());

        Assert.Equal(DiagnosticRenderer.Fallback(descriptor), admission.Occurrence.Message);
        Assert.Equal<SlotValue>(
            [new NameValue("FIXTURE_BREACH"), new EnumValue("Lexing"), new TextValue(expected)], Assert.Single(admission.Breaches).Arguments);
    }

    [Fact]
    public void ATemplateWithoutSlotsAcceptsAnyArguments()
    {
        var descriptor = DiagnosticFixtures.Descriptor("FIXTURE_PLAIN", "plain", slots: [new Slot("a", SlotKind.Name)]);

        Assert.Empty(DiagnosticFactory.Create(descriptor, new FileOnly("a.mist"), PipelineStage.Analysis, [null!]).Breaches);
    }

    [Theory]
    [InlineData("existing", "existing")]
    [InlineData("", "")]
    [InlineData(null, "span [-1, +1) does not fit 'probe.mist' (8 characters)")]
    public void TheSchemaBreachPrecedesTheFirstBoundsFault(string? resolvedFault, string expected)
    {
        var native = new ProviderCode("roslyn", "CS0001", DiagnosticSeverity.Error);
        ImmutableArray<RelatedLocation> related = [new(RelatedRole.Import, new SourcePoint(File, 20)), new(RelatedRole.Move, new SourcePoint(File, 1))];
        var origin = new OriginResolution(new SourceRange(File, -1, 1), [new SynthesisFrame("link")], resolvedFault);

        var admission = DiagnosticFactory.Create(Probe, origin, PipelineStage.Analysis, [], related, cause: 4, native: native, analyzerName: "rule");

        var occurrence = admission.Occurrence;
        Assert.Equal((4, native, "rule"), (occurrence.Cause, occurrence.Native, occurrence.AnalyzerName));
        Assert.Equal([new Absent(AbsenceReason.OutOfBounds), new SourcePoint(File, 1)], occurrence.Related.Select(item => item.Location));
        Assert.Equal([InternalDiagnostics.ArgumentSchemaBreach, InternalDiagnostics.LocationOutOfBounds], admission.Breaches.Select(breach => breach.Descriptor));
        Assert.Equal<SlotValue>([new EnumValue("Analysis"), new NameValue("FIXTURE_OCCURRENCE"), new TextValue(expected)], admission.Breaches[1].Arguments);
        Assert.All(admission.Breaches, breach => Assert.Equal((null, null, "rule"), (breach.Cause, breach.Native, breach.AnalyzerName)));
    }

    [Fact]
    public void TheFirstMisplacedRelatedLocationIsTheOneReported()
    {
        ImmutableArray<RelatedLocation> related = [new(RelatedRole.Import, new SourcePoint(File, 20)), new(RelatedRole.Move, new SourcePoint(File, 30))];

        var admission = DiagnosticFactory.Create(Probe, new SourcePoint(File, 8), PipelineStage.Analysis, [new TextValue("x")], related);

        Assert.Equal(new TextValue("span [20, +0) does not fit 'probe.mist' (8 characters)"), Assert.Single(admission.Breaches).Arguments[2]);
    }

    private static (string Template, Slot[] Slots, ImmutableArray<SlotValue> Values) Breach(string shape)
    {
        var inner = new SequenceValue(SlotKind.Optional, [new OptionalValue(SlotKind.Name, new TextValue("x"))]);
        var nested = new SequenceValue(SlotKind.Optional, [new OptionalValue(SlotKind.Name, null), new OptionalValue(SlotKind.Sequence, inner)]);
        return shape switch
        {
            "broken template" => ("{a", [], []),
            "missing position" => ("{2}{0}", [], [null!]),
            "argument count" => ("{a}", [new("a", SlotKind.Name), new("b", SlotKind.Name)], [null!]),
            "slot kind" => ("{a}", [new("a", SlotKind.Name, SlotKind.Name)], [new QuantityValue(1)]),
            "no element kind" => ("{a}", [new("a", SlotKind.Name, SlotKind.Name)], [new NameValue("x")]),
            "first slot wins" => ("{b}", [new("a", SlotKind.Name), new("b", SlotKind.Name)], [null!, new QuantityValue(1)]),
            "nested sequence" => ("{a}", [new("a", SlotKind.Sequence, SlotKind.Optional)], [nested]),
            "unused position" => ("{0}", [], [new TextValue("x"), new SequenceValue(SlotKind.Name, [null!])]),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
    }

    private static NodeOrigin Chain(NodeOrigin? root, int links)
    {
        var origin = root;
        for(var i = 0; i < links; i++)
        {
            origin = new SyntheticOrigin(origin!, "link");
        }

        return origin!;
    }

    private static OriginResolution Resolve(NodeOrigin origin, int start, int length)
    {
        return DiagnosticHelper.ResolveLocation(new BlockNode { Origin = origin, Span = new Storm.Runtime.SourceSpan(start, length) });
    }

    private static Location MakeLocation(string shape, int start, int length)
    {
        var range = new SourceRange(File, start, length);
        return shape switch
        {
            "range" => range,
            "point" => new SourcePoint(File, start),
            "project" => new ProjectLocation("mist.toml", range),
            "generated" => new GeneratedLocation("out.cs", default, range),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
    }
}