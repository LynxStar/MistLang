using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class RefinementNeedsTests
{
    private readonly HandBuiltRefinements h = new();
    private readonly LocalReferenceExpression items;
    private readonly LocalDeclarationStatement threeItems;

    public RefinementNeedsTests()
    {
        items = HandBuiltRefinements.Local(h.Sequence(), "items");
        threeItems = HandBuiltRefinements.Give(items, h.Array(3L, erased: true));
    }

    [Theory]
    [InlineData(null, "MIST0275")]
    [InlineData(5L, "MIST0274")]
    [InlineData(1L, null)]
    public void AnIndexACompoundAssignmentWritesMustBeWithinBounds(long? position, string? id)
    {
        var compound = new CompoundAssignmentExpression(
            HandBuiltModel.Node(), h.At(items, Position(position)), BinaryOperatorKind.Add, h.Literal(1L), h.Int, null, IncrementForm.None);

        var findings = h.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(threeItems, HandBuiltRefinements.Evaluate(compound)));

        Assert.Equal(id, findings.SingleOrDefault()?.Number.Value);
    }

    [Theory]
    [InlineData("swap", null, "MIST0275")]
    [InlineData("swap", 1L, null)]
    [InlineData("replace", 5L, "MIST0274")]
    [InlineData("replace", 1L, null)]
    public void AnIndexAnExchangeWritesMustBeWithinBounds(string exchange, long? position, string? id)
    {
        var target = h.At(items, Position(position));
        Expression written = exchange == "swap"
            ? new SwapExpression(HandBuiltModel.Node(), target, HandBuiltRefinements.Local(h.Int, "other"), h.Int)
            : new ReplaceExpression(HandBuiltModel.Node(), target, h.Literal(0L), h.Int);

        var findings = h.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(threeItems, HandBuiltRefinements.Evaluate(written)));

        Assert.Equal(id, findings.SingleOrDefault()?.Number.Value);
    }

    [Theory]
    [InlineData(0L, null)]
    [InlineData(5L, "Index 5 is outside the bounds of 'items', which needs >= 0 and <= 2.")]
    public void AnIndexConvertedFromAnIntegerCountsFromTheStart(long position, string? message)
    {
        var converted = new ImplicitConversionExpression(HandBuiltModel.Node(), h.Literal(position), h.Index, []);

        Assert.Equal(message, Read(converted, h.Index).SingleOrDefault()?.Message);
    }

    [Fact]
    public void AnIndexTheFlowKnowsNothingOfIsUnproven()
    {
        var finding = Assert.Single(Read(HandBuiltRefinements.Local(h.Index, "where"), h.Index));

        Assert.Equal("MIST0275", finding.Number.Value);
    }

    [Theory]
    [InlineData("Int64", null)]
    [InlineData("Int32", "MIST0275")]
    public void AnIndexOfATypeTheSlotRefusesOwesNoBoundsProof(string type, string? id)
    {
        var findings = Read(HandBuiltRefinements.Local(h.Built.Type(type), "wide"), h.Int);

        Assert.Equal(id, findings.SingleOrDefault()?.Number.Value);
    }

    [Theory]
    [InlineData("declaration", "MIST0272", "Cannot assign 'int' to 'Odd' without proving its refinement 'not < Limit'")]
    [InlineData("argument", "MIST0277", "Argument 'slot' is not proven to satisfy the refinement constraint 'not < Limit' on parameter 'value'.")]
    public void AValueForAnUnreadablePredicateIsRefusedAsUnproven(string site, string id, string message)
    {
        var slot = HandBuiltRefinements.Local(h.Int, "slot");
        Statement need = site == "declaration"
            ? HandBuiltRefinements.Need(slot, Unreadable("Odd"))
            : HandBuiltRefinements.Evaluate(h.Call(slot, Unreadable(null)));

        var finding = Assert.Single(h.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(need)));

        Assert.Equal(id, finding.Number.Value);
        Assert.StartsWith(message, finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AListPatternPositionForAnUnreadableSlotIsUnproven()
    {
        var finding = Assert.Single(Match(count: 1L, elements: 1, Unreadable(null)));

        Assert.Equal("MIST0277", finding.Number.Value);
        Assert.Equal("Argument '0' is not proven to satisfy the refinement constraint 'not < Limit' on parameter 'at'.", finding.Message);
    }

    [Theory]
    [InlineData(2L, null)]
    [InlineData(3L, "Value '2' violates the refinement constraint '>= 0 and <= 1' on parameter 'at'.")]
    public void AListPatternTheCountCannotMatchReadsNoPosition(long count, string? message)
    {
        var findings = Match(count, elements: 3, h.Between(h.Int, 0L, 1L, null));

        Assert.Equal(message, findings.SingleOrDefault()?.Message);
    }

    [Theory]
    [InlineData(1L, null)]
    [InlineData(5L, "Value '2' violates the refinement constraint '>= 0 and <= 1' on parameter 'start'.")]
    public void AListPatternSliceTheCountCannotMatchReadsNoStart(long count, string? message)
    {
        var findings = MatchSlice(count, h.Between(h.Int, 0L, 1L, null));

        Assert.Equal(message, findings.SingleOrDefault()?.Message);
    }

    [Theory]
    [InlineData(true, 5L, "Value '5' violates the refinement constraint '>= 6' on parameter 'n' (fails when holder.Count == 5).")]
    [InlineData(true, 6L, null)]
    [InlineData(false, 4L, "Value '4' violates the refinement constraint '>= 5' on parameter 'n' (fails when holder.Count == 5).")]
    [InlineData(false, 5L, null)]
    public void AMemberBoundOfOneValueIsStatedAsThatValue(bool strict, long argument, string? message)
    {
        var holder = HandBuiltModel.Class("Holder");
        var target = h.Refine(h.Int, strict ? ComparisonKind.GreaterThan : ComparisonKind.GreaterThanOrEqual, new PropertyReferenceExpression(HandBuiltModel.Node(), Count(holder, 5L)), null);
        var method = new Method("Take", h.Int, [new Parameter("n", target)], new MemberModifiers()) { DeclaringType = holder };
        holder.MethodsList.Add(method);
        var receiver = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(holder, "holder"), "Take", h.Int);
        var call = new InvocationExpression(HandBuiltModel.Node(), receiver, [h.Literal(argument)], h.Int, method, [target]);

        var findings = h.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(HandBuiltRefinements.Evaluate(call)));

        Assert.Equal(message, findings.SingleOrDefault()?.Message);
    }

    private Expression Position(long? position)
    {
        return position is { } known ? h.Literal(known) : HandBuiltRefinements.Local(h.Int, "slot");
    }

    private IReadOnlyList<Diagnostic> Read(Expression position, IMistType slot)
    {
        var read = new IndexExpression(HandBuiltModel.Node(), items, position, h.Int) { ParameterType = slot };
        return h.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(threeItems, HandBuiltRefinements.Need(read, h.Int)));
    }

    private IReadOnlyList<Diagnostic> Match(long count, int elements, IMistType position)
    {
        var strip = HandBuiltModel.Class("Strip");
        var indexer = new Indexer(h.Int, [new Parameter("at", position)], new MemberModifiers()) { DeclaringType = strip };
        var read = Enumerable.Range(0, elements)
            .Select(i => new ListPatternElement(new CatchAllPattern(HandBuiltModel.Node(10 + i), h.Int, new LocalVariable($"e{i}", h.Int)), IsSlice: false, h.Int));
        var list = new ListPattern(HandBuiltModel.Node(3), [.. read], strip) { Reads = new CountedIndexer(indexer, position, Count(strip, count)) };
        return h.Built.Analyze(new RefinementAnalyzer(), new IsPatternExpression(HandBuiltModel.Node(3), HandBuiltRefinements.Local(strip, "strip"), list, h.Bool));
    }

    private IReadOnlyList<Diagnostic> MatchSlice(long count, IMistType start)
    {
        var strip = HandBuiltModel.Class("Strip");
        var slice = new Method("Slice", strip, [new Parameter("start", start), new Parameter("length", h.Int)], new MemberModifiers()) { DeclaringType = strip };
        strip.MethodsList.Add(slice);
        var elements = Enumerable.Range(0, 3)
            .Select(i => (Type: i == 2 ? strip : h.Int, IsSlice: i == 2, At: i))
            .Select(e => new ListPatternElement(new CatchAllPattern(HandBuiltModel.Node(10 + e.At), e.Type, new LocalVariable($"e{e.At}", e.Type)), e.IsSlice, h.Int));
        var list = new ListPattern(HandBuiltModel.Node(3), [.. elements], strip) { Slice = new CountedSlice(Count(strip, count), null, slice) };
        return h.Built.Analyze(new RefinementAnalyzer(), new IsPatternExpression(HandBuiltModel.Node(3), HandBuiltRefinements.Local(strip, "strip"), list, h.Bool));
    }

    private RefinedType Unreadable(string? name)
    {
        var limit = new Property("Limit", h.Int, new MemberModifiers { IsStatic = true }) { DeclaringType = HandBuiltModel.Class("Limits") };
        var below = h.Compare(h.Int, ComparisonKind.LessThan, new PropertyReferenceExpression(HandBuiltModel.Node(), limit));
        return HandBuiltRefinements.RefinePattern(h.Int, new NegatedPattern(HandBuiltModel.Node(), h.Int, below), name);
    }

    private Property Count(ClassType owner, long lifted)
    {
        var count = new Property("Count", h.Int, new MemberModifiers())
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(new ReturnStatement(h.Literal(lifted), h.Int)) },
        };
        owner.PropertiesList.Add(count);
        return count;
    }
}