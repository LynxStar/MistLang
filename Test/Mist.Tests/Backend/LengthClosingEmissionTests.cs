using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Construction.Resolution;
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
/// The witness of an array closing (runtime-dependent-values Requirement 10.1): static storage is found by the lengths it
/// holds, a body passes them on, and a test still compares the values alone, so it answers as it does without them.
/// </summary>
[Trait("Tier", "2")]
public sealed class LengthClosingEmissionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType box = Generic("Box<>");
    private readonly TypeParameter t;
    private readonly Field hits;

    public LengthClosingEmissionTests()
    {
        t = box.TypeParametersList[0];
        hits = new Field("hits", slots.Int, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true }) { DeclaringType = box };
        box.FieldsList.Add(hits);
    }

    [Fact]
    public void AStaticIsFoundByTheLengthTheClosingIsWrittenWith()
    {
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = ClosingWitnesses.Enter([t], sizedParameters: [t]);

        Assert.Equal("Probe.Box<int[]>.__StaticsOf(MistClosing<int[]>.Plain.At([(int)(3)])).hits", Emit(Hits(slots.ArrayOf(slots.Literal(3)))));
        Assert.Equal("Probe.Box<int>.__StaticsOf(MistClosing<int>.Plain).hits", Emit(Hits(slots.Int)));
    }

    [Fact]
    public void AStaticIsFoundByTheValueARunTimeLengthHoldsAndByTheValuesARefinementAdmits()
    {
        var capture = slots.Capture(new LocalVariable("n", slots.Int));
        var small = new RefinementArgument(slots.Int, slots.Refinements.Between(slots.Int, 5L, 10L, "Small"), null);
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = ClosingWitnesses.Enter([t], sizedParameters: [t]);
        using var kept = Kept((capture, 0, 9));

        Assert.Equal("Probe.Box<int[]>.__StaticsOf(MistClosing<int[]>.Plain.At([(int)(n)])).hits", Emit(Hits(slots.ArrayOf(capture.Value), capture)));
        Assert.Equal("Probe.Box<int[]>.__StaticsOf(MistClosing<int[]>.Plain.At([\"5..10\"])).hits", Emit(Hits(slots.ArrayOf(small))));
    }

    [Fact]
    public void ALengthStandsBesideTheSlotValuesOfTheSameClosing()
    {
        var ring = Ring(slots, out var capacity);
        TypeParameterDomainResolver.ProjectValues(ring);
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t], sizedParameters: [t]);

        var emitted = Emit(Hits(new TupleType([slots.Closed(ring, slots.Literal(7)), slots.ArrayOf(slots.Literal(3))])));

        Assert.Contains("([(int)(7)], ", emitted, StringComparison.Ordinal);
        Assert.EndsWith(", null).At([(int)(3)])).hits", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ABodyPassesItsLengthsOnInsideTheClosingItBuilds()
    {
        var outer = Generic("Outer<>");
        var o = new TypeParameter("U", 0, outer.Scope, outer);
        outer.TypeParametersList[0] = o;
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = ClosingWitnesses.Enter([t, o], sizedParameters: [t, o]);

        Assert.Equal("Probe.Box<U>.__StaticsOf(__closing_U).hits", Emit(Hits(o)));
        Assert.EndsWith(".At([..__closing_U.Lengths, (int)(3)])).hits", Emit(Hits(slots.Closed(slots.Array, o, slots.Literal(3)))), StringComparison.Ordinal);
    }

    [Fact]
    public void ATestAgainstTheGenericComparesTheValuesAndNotTheLengths()
    {
        using var routes = SlotRoutes.Enter([]);
        var test = Is(slots, HandBuiltRefinements.Local(UnknownType.Instance, "x"), Tested(slots.Closed(box, t), null));

        using(ClosingWitnesses.Enter([t], sizedParameters: [t]))
        {
            Assert.Equal("(x is Probe.Box<T> __e1 && __e1.__closing_T.Same(__closing_T.Values))", Emit(test));
        }

        using(ClosingWitnesses.Enter([t]))
        {
            Assert.Equal("(x is Probe.Box<T> __e1 && __e1.__closing_T.Equals(__closing_T))", Emit(test));
        }
    }

    [Fact]
    public void TheRuntimeHoldsLengthsOnlyWhereAParameterIsSplitByThem()
    {
        Assert.Contains("return other != null && Same(other.Values) && System.Linq.Enumerable.SequenceEqual(Lengths, other.Lengths);", Runtime([t]));
        Assert.Contains("hash.Add(length);", Runtime([t]));
        Assert.Contains("return other != null && Same(other.Values);", Runtime([]));
        Assert.DoesNotContain(Runtime([]), line => line.Contains("Lengths", StringComparison.Ordinal));
    }

    private List<string> Runtime(IReadOnlyList<TypeParameter> sized)
    {
        using var witnesses = ClosingWitnesses.Enter([t], sizedParameters: sized);
        var writer = new CSharpWriter();
        ClosingWitnesses.Emit(writer);
        return [.. writer.ToString().Split('\n').Select(line => line.Trim())];
    }

    private MemberAccessExpression Hits(IMistType argument, params SlotCapture[] captures)
    {
        var closing = slots.Closed(box, argument);
        return new MemberAccessExpression(
            HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), closing), "hits", slots.Int, member: new FieldResult(hits, closing, []))
        { Captures = captures };
    }
}