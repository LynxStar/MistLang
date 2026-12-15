using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class RefRebindAnalysisTests
{
    private readonly HandBuiltModel model = new();

    [Theory]
    [InlineData(false, false, false, "MIST0644")]
    [InlineData(true, false, true, "MIST0207")]
    [InlineData(true, true, true, null)]
    [InlineData(true, false, false, null)]
    public void RebindingRequiresARefLocalAndPreservesQualification(bool byRef, bool readOnly, bool readonlySource, string? number)
    {
        var type = model.Type("Int32");
        var alias = new LocalVariable("alias", type) { IsRef = byRef, IsReadonly = readOnly };
        var source = new LocalVariable("source", type) { IsReadonly = readonlySource };
        var diagnostics = model.Analyze(new PositionAnalyzer(), Rebind(alias, Ref(source, 25)));
        if(number is null)
        {
            Assert.Empty(diagnostics);
            return;
        }

        var refusal = Assert.Single(diagnostics);
        Assert.Equal(number, refusal.Number.Value);
        Assert.Equal(byRef ? 26 : 21, refusal.Position().Start.Column);
    }

    [Fact]
    public void RebindingARefToATemporaryIsRefused()
    {
        var type = model.Type("Int32");
        var rebind = Rebind(new LocalVariable("alias", type) { IsRef = true }, HandBuiltModel.Literal(type, 4L, 25));

        var refusal = Assert.Single(model.Analyze(new PositionAnalyzer(), rebind));

        Assert.Equal("MIST0209", refusal.Number.Value);
        Assert.Equal(26, refusal.Position().Start.Column);
    }

    [Fact]
    public void AConversionBetweenStorageTypesDoesNotSuffice()
    {
        var alias = new LocalVariable("alias", model.Type("Int64")) { IsRef = true };
        var source = new LocalVariable("source", model.Type("Int32"));

        var refusal = Assert.Single(model.Analyze(new AssignabilityAnalyzer(), Rebind(alias, Ref(source, 25))));

        Assert.Equal("MIST0157", refusal.Number.Value);
        Assert.Equal(26, refusal.Position().Start.Column);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StorageMustOutliveTheAliasAndMayBeUsedFromAnInnerBlock(bool inner)
    {
        var integer = model.Type("Int32");
        var original = new LocalVariable("original", integer);
        var alias = new LocalVariable("alias", integer) { IsRef = true };
        var source = new LocalVariable("source", integer);
        var declaration = new LocalDeclarationStatement(source, HandBuiltModel.Literal(integer, 7L));
        var aliasDeclaration = new LocalDeclarationStatement(alias, Ref(original, 10));
        var rebind = Rebind(alias, Ref(source, 25));
        var body = inner
            ? HandBuiltModel.Block(aliasDeclaration, HandBuiltModel.Block(declaration, rebind))
            : HandBuiltModel.Block(aliasDeclaration, declaration, HandBuiltModel.Block(rebind));

        var diagnostics = model.Analyze(new EscapeAnalyzer(), body);

        if(inner)
        {
            var refusal = Assert.Single(diagnostics);
            Assert.Equal("MIST0645", refusal.Number.Value);
            Assert.Equal(26, refusal.Position().Start.Column);
        }
        else
        {
            Assert.Empty(diagnostics);
        }
    }

    private static RefRebindStatement Rebind(LocalVariable alias, Expression source)
    {
        return new RefRebindStatement(HandBuiltModel.Node(16), Ref(alias, 20), source);
    }

    private static LocalReferenceExpression Ref(LocalVariable local, int offset)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(offset), local);
    }
}