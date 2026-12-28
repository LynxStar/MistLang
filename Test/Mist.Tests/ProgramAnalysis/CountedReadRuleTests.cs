using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

// A from-end index, a list pattern and a counted slice call a count, an indexer or Slice that no expression in
// the model spells. Each rule that judges a call judges these from the recorded CountedIndexer or CountedSlice.
[Trait("Tier", "2")]
public sealed class CountedReadRuleTests
{
    private readonly PurityFragments fixture = new();

    [Theory]
    [InlineData("private-slice", "'Slice' is inaccessible")]
    [InlineData("private-count", "'Count' is inaccessible")]
    [InlineData("private-range-indexer-in-a-pattern", "'this[]' is inaccessible")]
    [InlineData("private-count-read-from-the-end", "'Count' is inaccessible")]
    [InlineData("private-count-read-by-a-list-pattern", "'Count' is inaccessible")]
    [InlineData("private-indexer-read-by-a-list-pattern", "'this[]' is inaccessible")]
    public void AMemberACountedReadCallsOutOfReachIsRefused(string shape, string message)
    {
        var fragment = Access(shape);

        var diagnostic = Assert.Single(fragment.Run(new AccessibilityAnalyzer()));

        Assert.Equal("MIST0159", diagnostic.Number.Value);
        Assert.StartsWith(message, diagnostic.Message, StringComparison.Ordinal);
        Assert.Empty(Access(shape.Replace("private", "public", StringComparison.Ordinal)).Run(new AccessibilityAnalyzer()));
    }

    [Theory]
    [InlineData("count-with-a-private-getter", "MIST0216")]
    [InlineData("range-indexer-without-a-getter-in-a-pattern", "MIST0214")]
    [InlineData("count-with-a-private-getter-read-from-the-end", "MIST0216")]
    [InlineData("count-with-a-private-getter-read-by-a-list-pattern", "MIST0216")]
    public void AnAccessorACountedReadCallsMustBeReadable(string shape, string id)
    {
        var diagnostic = Assert.Single(Access(shape).Run(new AccessorAnalyzer()));

        Assert.Equal(id, diagnostic.Number.Value);
    }

    [Theory]
    [InlineData("1..3", null)]
    [InlineData("..", null)]
    [InlineData("1..^1", null)]
    [InlineData("3..1", "MIST0276")]
    [InlineData("^1..^3", "MIST0276")]
    public void SlicesArgumentsAreTheOffsetsTheRangeDecodesAgainstTheCount(string range, string? id)
    {
        var h = new HandBuiltRefinements();
        var (strip, read) = Guarded(h, liftedCount: 4L);

        var findings = h.Built.Analyze(new RefinementAnalyzer(), Sliced(h, strip, read, Range(h, range)));

        if(id is null)
        {
            Assert.Empty(findings);
        }
        else
        {
            var finding = Assert.Single(findings);
            Assert.Equal(id, finding.Number.Value);
            Assert.EndsWith("on parameter 'length'.", finding.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ARangeWithNothingKnownLeavesBothArgumentsUnproven()
    {
        var h = new HandBuiltRefinements();
        var (strip, read) = Guarded(h, liftedCount: null);

        var findings = h.Built.Analyze(new RefinementAnalyzer(), Sliced(h, strip, read, HandBuiltRefinements.Local(h.Range, "window")));

        Assert.Equal(
            ["Argument 'the start of window' is not proven to satisfy the refinement constraint '>= 0' on parameter 'start'.",
             "Argument 'the length of window' is not proven to satisfy the refinement constraint '>= 0' on parameter 'length'."],
            findings.Select(finding => finding.Message));
    }

    [Theory]
    [InlineData(0L, null)]
    [InlineData(1L, "MIST0277")]
    public void APatternSlicesArgumentsAreItsLeadingCountAndWhatTheMatchLeaves(long atLeast, string? id)
    {
        var h = new HandBuiltRefinements();
        var (strip, read) = Guarded(h, liftedCount: null, lengthAtLeast: atLeast);
        var elements = new List<ListPatternElement>
        {
            new(new CatchAllPattern(HandBuiltModel.Node(), h.Int, null), IsSlice: false, h.Int),
            new(new CatchAllPattern(HandBuiltModel.Node(24), h.String, new LocalVariable("rest", h.String)), IsSlice: true, h.String),
            new(new CatchAllPattern(HandBuiltModel.Node(), h.Int, null), IsSlice: false, h.Int),
        };
        var list = new ListPattern(HandBuiltModel.Node(3), elements, strip) { Slice = read };

        var findings = h.Built.Analyze(new RefinementAnalyzer(), new IsPatternExpression(HandBuiltModel.Node(3), HandBuiltRefinements.Local(strip), list, h.Bool));

        Assert.Equal(id, findings.SingleOrDefault()?.Number.Value);
    }

    [Fact]
    public void PureMethodSlicesThroughAnImpureSlice()
    {
        PurityAssertions.Refused(fixture.SliceRead(new PurityAnalyzer(), PurityFragments.PureStatic, impureSlice: true, impureCount: false), "MIST0139", "call 'Slice'");
    }

    [Fact]
    public void PureMethodSlicesThroughAnImpureCount()
    {
        PurityAssertions.Refused(fixture.SliceRead(new PurityAnalyzer(), PurityFragments.PureStatic, impureSlice: false, impureCount: true), "MIST0139", "read 'Count'");
    }

    [Fact]
    public void PureMethodMatchesASliceThroughAnImpureSlice()
    {
        PurityAssertions.Refused(fixture.SliceMatch(new PurityAnalyzer(), PurityFragments.PureStatic), "MIST0139", "call 'Slice'");
    }

    [Fact]
    public void ReadonlyMethodSlicesThroughAMutableSlice()
    {
        PurityAssertions.Refused(fixture.SliceRead(new ReadonlyAnalyzer(), PurityFragments.ReadonlyStatic, impureSlice: true, impureCount: false), "MIST0257", "'Slice'");
    }

    [Fact]
    public void ReadonlyMethodMatchesASliceThroughAMutableSlice()
    {
        PurityAssertions.Refused(fixture.SliceMatch(new ReadonlyAnalyzer(), PurityFragments.ReadonlyStatic), "MIST0257", "'Slice'");
    }

    [Fact]
    public void ReadonlyParameterSlicedThroughAMutableSlice()
    {
        PurityAssertions.Refused(fixture.ReadonlyParameterSliced(), "MIST0253", "'Slice'");
    }

    [Fact]
    public void PureMethodSlicesThroughAPureSlice()
    {
        Assert.Empty(fixture.SliceRead(new PurityAnalyzer(), PurityFragments.PureStatic, impureSlice: false, impureCount: false));
    }

    [Fact]
    public void ReadonlyMethodSlicesThroughAReadonlySlice()
    {
        Assert.Empty(fixture.SliceRead(new ReadonlyAnalyzer(), PurityFragments.ReadonlyStatic, impureSlice: false, impureCount: false));
    }

    private static DeclarationFragments Access(string shape)
    {
        var fragment = new DeclarationFragments();
        var integer = fragment.Built.Type("Int32");
        var owner = fragment.Class("Strip");
        fragment.Owner = fragment.Class("Probe");
        var hidden = DeclarationFragments.Public with { Accessibility = shape.StartsWith("private", StringComparison.Ordinal) ? Accessibility.Private : Accessibility.Public };
        var count = new Property("Count", integer, shape.Contains("count", StringComparison.Ordinal) ? hidden : DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true, Accessibility = shape.Contains("private-getter", StringComparison.Ordinal) ? Accessibility.Private : Accessibility.Public },
        };
        var receiver = new ThisExpression(HandBuiltModel.Node(), owner);

        if(shape.Contains("from-the-end", StringComparison.Ordinal) || shape.Contains("read-by-a-list-pattern", StringComparison.Ordinal))
        {
            var element = new Indexer(integer, [new Parameter("at", integer)], shape.Contains("private-indexer", StringComparison.Ordinal) ? hidden : DeclarationFragments.Public)
            {
                DeclaringType = owner,
                Getter = new PropertyAccessor { IsAuto = true },
            };
            var reads = new CountedIndexer(element, integer, count);
            var last = new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.FromEnd, HandBuiltModel.Literal(integer, 1L), fragment.Built.Type("Index"));
            var first = new ListPatternElement(new CatchAllPattern(HandBuiltModel.Node(), integer, null), IsSlice: false, integer);
            fragment.Root = shape.Contains("from-the-end", StringComparison.Ordinal)
                ? new IndexExpression(HandBuiltModel.Node(30), receiver, last, integer) { Indexer = element, FromEnd = reads }
                : new ListPattern(HandBuiltModel.Node(30), [first], owner) { Reads = reads };
            return fragment;
        }

        if(shape.Contains("pattern", StringComparison.Ordinal))
        {
            var indexer = new Indexer(integer, [new Parameter("range", fragment.Built.Type("Range"))], shape.Contains("range-indexer", StringComparison.Ordinal) ? hidden : DeclarationFragments.Public)
            {
                DeclaringType = owner,
                Getter = shape.Contains("without-a-getter", StringComparison.Ordinal) ? null : new PropertyAccessor { IsAuto = true },
                Setter = new PropertyAccessor { IsAuto = true },
            };
            var middle = new ListPatternElement(new CatchAllPattern(HandBuiltModel.Node(), integer, null), IsSlice: true, integer);
            fragment.Root = new ListPattern(HandBuiltModel.Node(30), [middle], owner) { Slice = new CountedSlice(count, indexer, null) };
            return fragment;
        }

        var slice = new Method("Slice", integer, [new Parameter("start", integer), new Parameter("length", integer)], shape.Contains("slice", StringComparison.Ordinal) ? hidden : DeclarationFragments.Public)
        {
            DeclaringType = owner,
        };
        var range = new RangeExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(integer, 0L), HandBuiltModel.Literal(integer, 1L), fragment.Built.Type("Range"));
        fragment.Root = new IndexExpression(HandBuiltModel.Node(30), receiver, range, integer) { Slice = new CountedSlice(count, null, slice) };
        return fragment;
    }

    private static (ClassType Strip, CountedSlice Read) Guarded(HandBuiltRefinements h, long? liftedCount, long lengthAtLeast = 0L)
    {
        var strip = HandBuiltModel.Class("Strip");
        var count = new Property("Count", liftedCount is null ? h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 0L, "Size") : h.Int, new MemberModifiers())
        {
            DeclaringType = strip,
            Getter = liftedCount is { } lifted
                ? new PropertyAccessor { Body = HandBuiltModel.Block(new ProgramModel.Model.Statements.ReturnStatement(h.Literal(lifted), h.Int)) }
                : new PropertyAccessor { IsAuto = true },
        };
        strip.PropertiesList.Add(count);
        var start = new Parameter("start", h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 0L, null));
        var length = new Parameter("length", h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, lengthAtLeast, null));
        var slice = new Method("Slice", h.String, [start, length], new MemberModifiers()) { DeclaringType = strip };
        strip.MethodsList.Add(slice);
        return (strip, new CountedSlice(count, null, slice));
    }

    private static IndexExpression Sliced(HandBuiltRefinements h, ClassType strip, CountedSlice read, Expression range)
    {
        return new IndexExpression(HandBuiltModel.Node(3), HandBuiltRefinements.Local(strip, "strip"), range, h.String) { Slice = read };
    }

    private static RangeExpression Range(HandBuiltRefinements h, string spelled)
    {
        var bounds = spelled.Split("..");
        return h.Slice(Bound(h, bounds[0]), Bound(h, bounds[1]));
    }

    private static Expression? Bound(HandBuiltRefinements h, string spelled)
    {
        if(spelled.Length == 0)
        {
            return null;
        }

        return spelled.StartsWith('^')
            ? new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.FromEnd, h.Literal(long.Parse(spelled[1..], System.Globalization.CultureInfo.InvariantCulture)), h.Index)
            : h.Literal(long.Parse(spelled, System.Globalization.CultureInfo.InvariantCulture));
    }
}