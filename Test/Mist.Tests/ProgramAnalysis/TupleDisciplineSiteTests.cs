using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class TupleDisciplineSiteTests
{
    private readonly DeclarationTierFragments f = new();

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void ADisciplinedTupleLiteralMustBeSplitAtOnce(bool disciplined, bool split, bool refused)
    {
        var item = disciplined ? (IMistType)f.Token : f.Int32;
        var type = new TupleType([f.Int32, item]);
        var tuple = new TupleLiteralExpression(HandBuiltModel.Node(37), [HandBuiltModel.Literal(f.Int32), HandBuiltModel.Literal(item)], [null, null], type);
        Statement statement = split
            ? new TupleDeconstructionStatement([new LocalVariable("n", f.Int32), new LocalVariable("value", item)], tuple)
            : new ExpressionStatement(tuple);

        var findings = f.Model.Analyze(new TupleDisciplineAnalyzer(), HandBuiltModel.Block(statement));

        if(refused)
        {
            var diagnostic = Assert.Single(findings);
            Assert.Equal("MIST0567", diagnostic.Number.Value);
            Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Fact]
    public void ADisciplinedTupleTypeIsRefusedInAnExplicitLocalDeclaration()
    {
        var type = new TupleType([f.Int32, f.Token]);
        var local = new LocalVariable("pair", type) { DeclarationNode = DeclarationFragments.At<TypedVariableDeclarationVariableDeclarationStatementNode>(37) };
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(local, null));

        var finding = Assert.Single(f.Model.Analyze(new TupleDisciplineAnalyzer(), body));

        Assert.Equal("MIST0567", finding.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(finding.Location).Offset);
    }
}