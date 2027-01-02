using System.Collections.Immutable;
using System.Reflection;
using System.Text;
using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Text = Mist.Common.Source.SourceText;

namespace Mist.Tests.Common.Diagnostics;

[Trait("Tier", "1")]
public sealed class DiagnosticProjectionContractTests
{
    private static readonly SourceIdentity File = new(new Text("a.mist", "ab\r\ncd\nef"));
    private static readonly SourceRange Range = new(File, 1, 5);

    [Fact]
    public void TheSelectedTargetAloneHoldsTheProjectionDecisions()
    {
        var target = typeof(DiagnosticProjectionContractTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var core = typeof(DiagnosticJsonWriter).Assembly;

        Type[] helpers =
        [
            typeof(DocumentProjection), typeof(OccurrenceProjection), typeof(SlotProjection), typeof(LocationProjection),
            typeof(FrameProjection), typeof(SeverityTally), typeof(JsonFields),
        ];
        Assert.All(helpers, helper =>
        {
            Assert.Equal(target, helper.Assembly.GetName().Name);
            Assert.Equal(target == core.GetName().Name, core.GetType(helper.FullName!) is not null);
        });
    }

    [Fact]
    public void ADocumentWritesItsCountsOccurrencesAndNativeEntriesInOrder()
    {
        var promoted = Occurrence(
            new Absent(AbsenceReason.TestOrigin), severity: DiagnosticSeverity.Error, reason: "promoted", cause: 4,
            native: new ProviderCode("roslyn", "CS0001", DiagnosticSeverity.Warning),
            related: [new(RelatedRole.PreviousDeclaration, new FileOnly("b.mist")), new(RelatedRole.Move, new SourcePoint(File, 4))]);
        var hidden = Occurrence(new FileOnly("c.mist"), severity: DiagnosticSeverity.Info);
        var document = new DiagnosticDocument(
            "mist \"1\"", "build", "<p>", "failed", [promoted, hidden],
            [new NativeDiagnostic("roslyn", "CS8019", "Hidden", "unused", new FileOnly("o.cs"))], DiagnosticSeverity.Warning);

        Assert.Equal(
            OneLine("""
                {"schemaVersion":"1.0","compiler":"mist \u00221\u0022","command":"build","project":"\u003Cp\u003E","outcome":"failed",
                "counts":{"admitted":2,"errors":1,"warnings":0,"info":1,"hidden":1},"diagnostics":[
                {"ordinal":3,"code":"MIST9001","title":"Test fixture","category":"INT","policy":"promotable",
                "severity":{"default":"warning","effective":"error","reason":"promoted"},"message":"text","arguments":{},
                "location":{"kind":"absent","reason":"testOrigin"},
                "related":[{"role":"previousDeclaration","location":{"kind":"fileOnly","path":"b.mist"}},
                {"role":"move","location":{"kind":"sourcePoint","path":"a.mist","line":2,"column":1,"endLine":2,"endColumn":1,"offset":4}}],
                "frames":[],"cause":4,"native":{"provider":"roslyn","code":"CS0001","severity":"warning"},
                "stage":"semanticModelConstruction","visible":true},
                {"ordinal":3,"code":"MIST9001","title":"Test fixture","category":"INT","policy":"promotable",
                "severity":{"default":"warning","effective":"info","reason":null},"message":"text","arguments":{},
                "location":{"kind":"fileOnly","path":"c.mist"},"related":[],"frames":[],"cause":null,"native":null,
                "stage":"semanticModelConstruction","visible":false}],
                "native":[{"provider":"roslyn","code":"CS8019","severity":"Hidden","message":"unused","location":{"kind":"fileOnly","path":"o.cs"}}]}
                """),
            Json(document));
    }

    [Theory]
    [InlineData("range", """{"kind":"sourceRange","path":"a.mist","line":1,"column":2,"endLine":2,"endColumn":3,"offset":1,"length":5}""")]
    [InlineData("keyed", """{"kind":"project","path":"mist.toml","keySpan":{"kind":"sourceRange","path":"a.mist","line":1,"column":2,"endLine":2,"endColumn":3,"offset":1,"length":5}}""")]
    [InlineData("unkeyed", """{"kind":"project","path":"mist.toml","keySpan":null}""")]
    [InlineData("external", """{"kind":"external","assembly":"System.Runtime","symbol":"System.String"}""")]
    [InlineData("mapped", """{"kind":"generated","path":"o.cs","line":7,"column":8,"endLine":9,"endColumn":10,"mapped":{"kind":"sourceRange","path":"a.mist","line":1,"column":2,"endLine":2,"endColumn":3,"offset":1,"length":5}}""")]
    [InlineData("unmapped", """{"kind":"generated","path":"o.cs","line":7,"column":8,"endLine":9,"endColumn":10,"mapped":null}""")]
    [InlineData("pathless", """{"kind":"fileOnly"}""")]
    public void ALocationWritesExactlyItsOwnFields(string shape, string expected)
    {
        var native = new LinePositionSpan(new(7, 8), new(9, 10));
        Location location = shape switch
        {
            "range" => Range,
            "keyed" => new ProjectLocation("mist.toml", Range),
            "unkeyed" => new ProjectLocation("mist.toml", null),
            "external" => new ExternalLocation("System.Runtime", "System.String"),
            "mapped" => new GeneratedLocation("o.cs", native, Range),
            "unmapped" => new GeneratedLocation("o.cs", native, null),
            _ => new FileOnly(null!),
        };

        Assert.Contains($"\"arguments\":{{}},\"location\":{expected},\"related\"", Json(Document(Occurrence(location))), StringComparison.Ordinal);
    }

    [Fact]
    public void EachFrameWritesExactlyItsOwnFields()
    {
        var member = new SymbolValue("T.M", "M");
        var occurrence = Occurrence(new FileOnly("a"), frames:
        [
            new LoweringFrame("await"), new SynthesisFrame("clone"), new OperationFrame("p", ["r1", "r2"], null),
            new InvariantFrame(new EnumValue("Binary Operator"), new NameValue("Power")), new StormEntryFrame(12, 3, "@"),
            new WithholdingFrame(member, new EnumValue("NonPublic"), new TypeValue("S.T", "T")),
            new WithholdingFrame(member, new EnumValue("IOFault")), new TruncatedFrame(100, Cyclic: true),
        ]);

        Assert.Contains(
            OneLine("""
                "frames":[{"kind":"lowering","reason":"await"},{"kind":"synthesis","reason":"clone"},
                {"kind":"operation","project":"p","referenceChain":["r1","r2"],"package":null},
                {"kind":"invariant","operation":"Binary Operator","detail":"Power"},
                {"kind":"stormEntry","offset":12,"length":3,"spelling":"@"},
                {"kind":"withholding","member":{"spelling":"M","identity":"T.M"},"reason":"nonPublic","offending":{"spelling":"T","identity":"S.T"}},
                {"kind":"withholding","member":{"spelling":"M","identity":"T.M"},"reason":"ioFault","offending":null},
                {"kind":"truncated","depth":100,"cyclic":true}],
                """),
            Json(Document(occurrence)), StringComparison.Ordinal);
    }

    [Fact]
    public void SlotValuesRecurseAndKeepEveryDigit()
    {
        var nested = new SequenceValue(SlotKind.Optional,
        [
            new OptionalValue(SlotKind.Name, null), null!,
            new OptionalValue(SlotKind.Sequence, new SequenceValue(SlotKind.Type, [new TypeValue("S.Int32", "int")])),
        ]);

        Assert.Equal(
            OneLine("""
                {"s0":"Name","s1":{"spelling":"int","identity":"S.Int32"},"s2":{"spelling":"M","identity":"T.M"},"s3":"Path",
                "s4":-170141183460469231731687303715884105728,"s5":false,"s6":"urlValue","s7":null,
                "s8":[null,[{"spelling":"int","identity":"S.Int32"}]],"s9":"Inner"}
                """),
            Arguments(
                new NameValue("Name"), new TypeValue("S.Int32", "int"), new SymbolValue("T.M", "M"), new PathValue("Path"),
                new QuantityValue(Int128.MinValue), new BooleanValue(false), new EnumValue("URLValue"), new TextValue(null!),
                nested, new OptionalValue(SlotKind.Name, new NameValue("Inner"))));
    }

    [Theory]
    [InlineData(1, 2, """{"s0":"x"}""")]
    [InlineData(2, 1, """{"s0":"x"}""")]
    public void OnlyPositionsWithBothASlotAndAnArgumentAreWritten(int slots, int arguments, string expected)
    {
        var values = Enumerable.Repeat<SlotValue>(new NameValue("x"), arguments);

        Assert.Equal(expected, Arguments(slots, [.. values]));
    }

    [Theory]
    [InlineData(DiagnosticSeverity.Info, 0)]
    [InlineData(DiagnosticSeverity.Warning, 1)]
    [InlineData(DiagnosticSeverity.Error, 3)]
    [InlineData((DiagnosticSeverity)3, 3)]
    public void CountsReadEachOccurrenceOnceAndNeverHideAnError(DiagnosticSeverity minimum, int hidden)
    {
        var reads = 0;
        DiagnosticSeverity[] severities =
        [
            DiagnosticSeverity.Info, DiagnosticSeverity.Warning, DiagnosticSeverity.Warning,
            DiagnosticSeverity.Error, DiagnosticSeverity.Error, DiagnosticSeverity.Error, (DiagnosticSeverity)7,
        ];
        var occurrences = severities.Select(severity =>
        {
            reads++;
            return Occurrence(new FileOnly("a"), severity: severity);
        });

        Assert.Equal(new DiagnosticCounts(7, 3, 2, 1, hidden), DiagnosticCounts.From(occurrences, minimum));
        Assert.Equal(7, reads);
    }

    [Fact]
    public void TheSlicesNumbersNameTheSameKindsAndSeverities()
    {
        Assert.Equal(Enum.GetNames<SlotKind>(), Enum.GetNames<SlotShape>());
        Assert.Equal(Enum.GetNames<DiagnosticSeverity>(), Enum.GetNames<SeverityRank>());
    }

    [Fact]
    public void AnUninitializedOccurrenceListIsRefused()
    {
        var document = new DiagnosticDocument("mist", "build", ".", "failed", default, []);

        _ = Assert.Throws<InvalidOperationException>(() => DiagnosticJsonWriter.Serialize(document));
    }

    private static string OneLine(string json)
    {
        return json.ReplaceLineEndings("");
    }

    private static string Arguments(params SlotValue[] values)
    {
        return Arguments(values.Length, values);
    }

    private static string Arguments(int slots, SlotValue[] values)
    {
        var json = Json(Document(Occurrence(
            new FileOnly("a"), arguments: [.. values], slots: [.. Enumerable.Range(0, slots).Select(i => new Slot($"s{i}", SlotKind.Name))])));
        var start = json.IndexOf("\"arguments\":", StringComparison.Ordinal) + "\"arguments\":".Length;
        return json[start..json.IndexOf(",\"location\":", StringComparison.Ordinal)];
    }

    private static DiagnosticDocument Document(Diagnostic occurrence)
    {
        return new DiagnosticDocument("mist", "build", ".", "failed", [occurrence], []);
    }

    private static string Json(DiagnosticDocument document)
    {
        return Encoding.UTF8.GetString(DiagnosticJsonWriter.Serialize(document));
    }

    private static Diagnostic Occurrence(
        Location location,
        DiagnosticSeverity severity = DiagnosticSeverity.Error,
        string? reason = null,
        int? cause = null,
        ProviderCode? native = null,
        ImmutableArray<RelatedLocation> related = default,
        ImmutableArray<Frame> frames = default,
        ImmutableArray<SlotValue> arguments = default,
        Slot[]? slots = null)
    {
        var descriptor = DiagnosticFixtures.Descriptor(
            "MIST9001", "text", DiagnosticSeverity.Warning, DiagnosticCategory.Interop, PolicyClass.Promotable, slots: slots ?? []);
        var occurrence = new Diagnostic(
            descriptor, arguments.IsDefault ? [] : arguments, DiagnosticSeverity.Warning, PipelineStage.SemanticModelConstruction, location, related, frames,
            analyzerName: null, native, rendersFallback: false, legacyText: "text", cause);
        occurrence.Admit(3, severity, reason);
        return occurrence;
    }
}