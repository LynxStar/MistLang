using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "2")]
public sealed class TupleLiteralClosingProofTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly MemberType ring;
    private readonly LocalVariable n;
    private readonly LocalVariable m;

    public TupleLiteralClosingProofTests()
    {
        n = new LocalVariable("n", slots.Refinements.Between(slots.Int, 11L, 29L, "Range"));
        m = new LocalVariable("m", slots.Refinements.Between(slots.Int, 11L, 19L, "Small"));
        ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
    }

    public static TheoryData<bool> Targets { get; } = [false, true];

    private IReadOnlyList<Diagnostic> Analyze(IProgramAnalyzer analyzer, params Statement[] statements)
    {
        return slots.Refinements.Built.Analyze(analyzer, HandBuiltModel.Block(statements));
    }

    private LocalDeclarationStatement Declared(LocalVariable made, LocalVariable written, bool inUnion)
    {
        var ofMade = slots.Capture(made, slots.Int);
        var ofWritten = slots.Capture(written, slots.Int);
        var interner = slots.Refinements.Built.Interner;
        var tuple = interner.GetOrCreateTupleType([slots.Closed(ring, ofWritten.Value), slots.Int]);
        var creation = new NewExpression(HandBuiltModel.Node(), slots.Closed(ring, ofMade.Value), [], null, [], []) { Captures = [ofMade] };
        var literal = new TupleLiteralExpression(HandBuiltModel.Node(), [creation, slots.Refinements.Literal(1L)], [null, null], tuple) { IsTargetTyped = !inUnion };
        var target = inUnion ? interner.GetOrCreateUnionType([tuple, slots.Refinements.String]) : tuple;

        return HandBuiltSlots.Declare(new LocalVariable("t", target), literal, ofWritten);
    }

    private LocalDeclarationStatement Nested(LocalVariable made, LocalVariable written)
    {
        var ofMade = slots.Capture(made, slots.Int);
        var ofWritten = slots.Capture(written, slots.Int);
        var interner = slots.Refinements.Built.Interner;
        var tuple = interner.GetOrCreateTupleType([slots.Closed(ring, ofWritten.Value), slots.Int]);
        var outer = interner.GetOrCreateTupleType([tuple, slots.Int]);
        var creation = new NewExpression(HandBuiltModel.Node(), slots.Closed(ring, ofMade.Value), [], null, [], []) { Captures = [ofMade] };
        var inner = new TupleLiteralExpression(HandBuiltModel.Node(), [creation, slots.Refinements.Literal(1L)], [null, null], tuple);
        var literal = new TupleLiteralExpression(HandBuiltModel.Node(), [inner, slots.Refinements.Literal(2L)], [null, null], outer);

        return HandBuiltSlots.Declare(new LocalVariable("t", interner.GetOrCreateUnionType([outer, slots.Refinements.String])), literal, ofWritten);
    }

    [Fact]
    public void AnElementOfATupleLiteralNestedInAUnionsTupleIsProvenAgainstItsDeclaredElement()
    {
        var refused = Assert.Single(Analyze(new RefinementAnalyzer(), Nested(n, m)));

        Assert.Equal("MIST0627", refused.Number.Value);
        Assert.Contains("'Ring<n>' is not proven to be 'Ring<m>'", refused.Message, StringComparison.Ordinal);
        Assert.Empty(Analyze(new RefinementAnalyzer(), Nested(m, m)));
        Assert.Empty(Analyze(new AssignabilityAnalyzer(), Nested(n, m)));
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public void ATupleLiteralsElementTypedByTheDeclaredTupleIsProvenAgainstItsDeclaredElement(bool inUnion)
    {
        var refused = Assert.Single(Analyze(new RefinementAnalyzer(), Declared(n, m, inUnion)));

        Assert.Equal("MIST0627", refused.Number.Value);
        Assert.Contains("'Ring<n>' is not proven to be 'Ring<m>': 'n' is not proven to lie in 'int >= 11 and <= 19' (fails when n >= 20)", refused.Message, StringComparison.Ordinal);
        Assert.Empty(Analyze(new RefinementAnalyzer(), Declared(m, m, inUnion)));
        Assert.Empty(Analyze(new RefinementAnalyzer(), HandBuiltRefinements.If(slots.Refinements.Binary(HandBuiltRefinements.Read(n), BinaryOperatorKind.Equal, HandBuiltRefinements.Read(m)), Declared(n, m, inUnion))));
        Assert.Empty(Analyze(new AssignabilityAnalyzer(), Declared(n, m, inUnion)));
    }
}