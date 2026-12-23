using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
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
public sealed class RecordedUnionEntryTests
{
    private readonly HandBuiltRefinements h = new();
    private readonly RefinedType small;
    private readonly RefinedType big;
    private readonly RefinedType bigPos;
    private readonly IMistType wide;

    public RecordedUnionEntryTests()
    {
        small = h.Refine(h.Int, ComparisonKind.LessThan, 5L, "Small");
        big = h.Refine(h.Int, ComparisonKind.GreaterThan, 10L, "Big");
        wide = h.Built.Type("Int64");
        bigPos = h.Refine(wide, ComparisonKind.GreaterThan, 0L, "BigPos");
    }

    [Theory]
    [InlineData(30L, "BigPos")]
    [InlineData(3L, null)]
    public void ADefaultEntryNamesTheRefinementItSatisfiesWhereCSharpWouldSelectAnother(long written, string? expected)
    {
        var value = h.Literal(written);
        var field = new Field("F", Union(bigPos, wide, small), default, new MemberModifiers());
        var root = new SourceRoot(value, null, MistAssembly.Synthetic, Member: null) { Initializes = field, DefaultOverridePath = ["F"] };

        Assert.Equal(expected, Entered(value, root));
    }

    [Theory]
    [InlineData("Big", "BigPos")]
    [InlineData("Small", null)]
    public void ADeconstructedElementNamesTheRefinementItsTypeSatisfiesWhereCSharpWouldSelectAnother(string element, string? expected)
    {
        var target = new LocalVariable("a", Union(bigPos, wide, small));
        var pair = h.Built.Interner.GetOrCreateTupleType([element == "Big" ? big : small, h.Int]);
        var statement = new TupleDeconstructionStatement([target, new LocalVariable("b", h.Int)], HandBuiltRefinements.Local(pair, "pair")) { HasExplicitTypes = true };

        Assert.Equal(expected, Entered(target, new SourceRoot(statement, null, MistAssembly.Synthetic, Member: null)));
    }

    private UnionType Union(params IMistType[] constituents)
    {
        return (UnionType)h.Built.Interner.GetOrCreateUnionType(constituents);
    }

    private string? Entered(object position, SourceRoot root)
    {
        var diagnostics = new DiagnosticBag();
        var analyzer = new RefinementAnalyzer();
        var context = h.Built.Context(analyzer, diagnostics, [root]);
        analyzer.Analyze(context);
        Assert.Empty(diagnostics.ToImmutableArray());
        return context.Refinements.EnteredAs(position)?.Constituent.Name;
    }
}