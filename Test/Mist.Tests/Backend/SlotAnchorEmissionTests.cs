using System.Numerics;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Backend.ValueRouteProbes;

namespace Mist.Tests.Backend;

/// <summary>
/// A value-routed struct closing's C# type per refinement over hand-built declarations (runtime-dependent-values
/// design, <em>The refinement meaning</em> and <em>The value route</em>): each refinement is its own carrier, whose
/// value is the member nearest zero, the slot is stored relative to that anchor, a value entering a place of another
/// refinement is copied and re-encoded, the statics are one table whichever carrier reaches them, and narrowing a value
/// that came back from CLR code as <c>T | void</c> checks its slot.
/// </summary>
[Trait("Tier", "2")]
public sealed class SlotAnchorEmissionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly StructType cell;
    private readonly TypeParameter n;

    public SlotAnchorEmissionTests()
    {
        cell = Cell(slots, out n);
    }

    [Theory]
    [InlineData("literal", "Const_7", "7")]
    [InlineData("11 to 29", "Anchor_Integral_11_29", "11")]
    [InlineData("-9 to -3", "Anchor_Integral_Neg9_Neg3", "-3")]
    [InlineData("0 to 4", "Anchor_Integral_0_4", "0")]
    [InlineData("5 alone", "Const_5", "5")]
    [InlineData("1 to 3 or above 6", "Anchor_Integral_1_3_or_7_Max", "1")]
    [InlineData("unknown", "Anchor_Integral_Min_Max", "0")]
    public void EachRefinementIsItsOwnCarrierWhoseValueIsTheMemberNearestZero(string written, string carrier, string anchor)
    {
        var refinements = new SlotRefinements();
        var argument = Argument(written, refinements);
        using var routes = SlotRoutes.Enter([n]);
        using var store = SlotPredicates.Enter(refinements);
        using var anchors = SlotAnchors.Enter([]);
        var directory = Directory.CreateTempSubdirectory("mist-anchors-");

        try
        {
            Assert.Equal(carrier, SlotAnchors.Carrier(n, argument));
            Assert.Equal($"Probe.Cell<{carrier}>", TypeNameEmitter.Emit(slots.Closed(cell, argument)));

            var files = new List<string>();
            SlotAnchors.Emit(directory.FullName, files);

            Assert.Equal(
                $"public readonly struct {carrier} : IConstIntegral {{ public static System.Int128 Value => {anchor}; }}",
                File.ReadAllText(Assert.Single(files)).Trim());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void ACarrierTheProgramAlreadyDeclaresIsNotDeclaredAgain()
    {
        using var routes = SlotRoutes.Enter([n]);
        using var anchors = SlotAnchors.Enter(["Const_7"]);
        var files = new List<string>();

        Assert.Equal("Const_7", SlotAnchors.Carrier(n, slots.Literal(7)));
        SlotAnchors.Emit(Path.GetTempPath(), files);

        Assert.Empty(files);
    }

    [Fact]
    public void TheSlotIsStoredRelativeToTheAnchorSoAZeroedStructReadsTheAnchor()
    {
        var flag = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Flag<>"), "B", slots.Refinements.Bool);
        var letter = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Letter<>"), "C", slots.Refinements.Built.Type("Char"));
        var b = flag.TypeParametersList[0];
        var c = letter.TypeParametersList[0];

        Assert.Equal("unchecked((int)(stored + (int)TN.Value))", SlotAnchors.Decode(n, "stored"));
        Assert.Equal("unchecked((int)(value - (int)TNǀ.Value))", SlotAnchors.Encode(n, "value", "TNǀ"));
        Assert.Equal("(stored ^ TB.Value)", SlotAnchors.Decode(b, "stored"));
        Assert.Equal("(value ^ TB.Value)", SlotAnchors.Encode(b, "value", "TB"));
        Assert.Equal("unchecked((char)(stored + TC.Value))", SlotAnchors.Decode(c, "stored"));
        Assert.Equal("unchecked((char)(value - TC.Value))", SlotAnchors.Encode(c, "value", "TC"));
    }

    [Fact]
    public void TheStructDeclaresItsStoredSlotTheReadThroughTheAnchorAndTheReEncodingCopy()
    {
        using var routes = SlotRoutes.Enter([n]);

        var lines = TypeBody(cell);

        Assert.Contains("public struct Cell<TN>", lines);
        Assert.Contains("where TN : IConstIntegral", lines);
        Assert.Contains("public readonly int __Nǀ;", lines);
        Assert.Contains("public readonly int __N => unchecked((int)(__Nǀ + (int)TN.Value));", lines);
        Assert.Contains("public readonly Cell<TNǀ> ǀAs<TNǀ>()", lines);
        Assert.Contains("where TNǀ : IConstIntegral", lines);
        Assert.Contains("var copy = this;", lines);
        Assert.Contains("ref var target = ref System.Runtime.CompilerServices.Unsafe.As<Cell<TN>, Cell<TNǀ>>(ref copy);", lines);
        Assert.Contains("System.Runtime.CompilerServices.Unsafe.AsRef(in target.__Nǀ) = unchecked((int)(this.__N - (int)TNǀ.Value));", lines);
        Assert.DoesNotContain(lines, line => line.Contains("GetType", StringComparison.Ordinal) || line.Contains("typeof", StringComparison.Ordinal));
    }

    [Fact]
    public void AValueEnteringAPlaceOfAnotherRefinementIsReEncodedAndOneOfTheSameRefinementIsNot()
    {
        var refinements = new SlotRefinements();
        var range = slots.Closed(cell, Argument("11 to 29", refinements));
        var fifteen = slots.Closed(cell, slots.Literal(15));
        using var routes = SlotRoutes.Enter([n]);
        using var store = SlotPredicates.Enter(refinements);

        Assert.Equal(
            ["Probe.Cell<Anchor_Integral_11_29> r = c.ǀAs<Anchor_Integral_11_29>();"],
            Statements(HandBuiltSlots.Declare(new LocalVariable("r", range), HandBuiltRefinements.Local(fifteen, "c"))));
        Assert.Equal(
            ["Probe.Cell<Const_15> d = c;"],
            Statements(HandBuiltSlots.Declare(new LocalVariable("d", fifteen), HandBuiltRefinements.Local(fifteen, "c"))));
    }

    [Fact]
    public void AStructsStaticsAreOneTableWhicheverCarrierReachesThem()
    {
        var counter = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Counter<>"), "N", slots.Int);
        counter.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        var k = counter.TypeParametersList[0];
        var hits = new Field("hits", slots.Int, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true })
        {
            DeclaringType = counter,
        };
        counter.FieldsList.Add(hits);
        var closing = slots.Closed(counter, slots.Literal(4));
        var through = new MemberAccessExpression(
            HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), closing), "hits", slots.Int, member: new FieldResult(hits, closing, []));
        using var routes = SlotRoutes.Enter([k]);

        var lines = TypeBody(counter);

        Assert.Contains("public static Counter<Anchor_Integral_Min_Max>.__Statics __StaticsOf(int __N)", lines);
        Assert.Contains("return Counter<Anchor_Integral_Min_Max>.__statics.Of(__N);", lines);
        Assert.Equal("Probe.Counter<Const_4>.__StaticsOf(4).hits", Emit(through));
    }

    [Fact]
    public void NarrowingAClosingThatCameBackFromClrCodeChecksItsSlotAndNarrowingTheClosingItselfDoesNot()
    {
        var ring = Ring(slots, out var capacity);
        var capture = slots.Capture(new LocalVariable("k", slots.Int));
        var closing = slots.Closed(ring, capture.Value);
        var crossed = slots.Refinements.Built.Interner.GetOrCreateUnionType([closing, slots.Refinements.Built.Type("Void")]);
        using var routes = SlotRoutes.Enter([capacity]);
        using var kept = Kept((capture, 1, 9));

        Assert.Equal(
            "(got is Probe.Ring r && r.__Capacity >= 1 && r.__Capacity <= 9)",
            Emit(Is(slots, HandBuiltRefinements.Local(crossed, "got"), Tested(closing, "r", capture))));
        Assert.Equal(
            "got is Probe.Ring r",
            Emit(Is(slots, HandBuiltRefinements.Local(closing, "got"), Tested(closing, "r", capture))));
    }

    private IMistType Argument(string written, SlotRefinements refinements)
    {
        switch(written)
        {
            case "literal":
                return slots.Literal(7);

            case "unknown":
                return slots.Refinements.Built.Interner.GetOrCreateUnknownValue(slots.Int);

            case "0 to 4":
            case "1 to 3 or above 6":
                var capture = slots.Capture(new LocalVariable("k", slots.Int));
                refinements.Keep(capture, written == "0 to 4"
                    ? new IntegralSet([new IntegralInterval(BigInteger.Zero, new BigInteger(4))])
                    : new IntegralSet([new IntegralInterval(BigInteger.One, new BigInteger(3)), new IntegralInterval(new BigInteger(7), null)]));
                return capture.Value;

            default:
                var (low, high) = written switch
                {
                    "11 to 29" => (11L, 29L),
                    "-9 to -3" => (-9L, -3L),
                    _ => (5L, 5L),
                };
                return new RefinementArgument(slots.Int, slots.Refinements.Between(slots.Int, low, high, "Range"), null);
        }
    }

    private List<string> TypeBody(MemberType type)
    {
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        TypeEmitter.EmitTypeBody(type, ConstraintClosureMap.Build(slots.Refinements.Built.Model, diagnostics), slots.Refinements.Built.Model.VariadicUses, writer, diagnostics);
        Assert.False(diagnostics.HasErrors, string.Join("\n", diagnostics.ToImmutableArray().Select(diagnostic => diagnostic.Message)));
        return [.. writer.ToString().Split('\n').Select(line => line.Trim())];
    }
}