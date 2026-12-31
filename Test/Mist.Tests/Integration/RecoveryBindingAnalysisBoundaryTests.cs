using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Integration;

[Trait("Tier", "4")]
public sealed class RecoveryBindingAnalysisBoundaryTests
{
    [Fact]
    public void AnUnreportedOperatorResultSurvivesBindingForItsAnalysisRefusal()
    {
        var f = new BindingFragments();
        _ = f.Local("box", HandBuiltModel.Class("Box"));
        _ = f.Local("one", f.Built.Type("Int32"));
        var syntax = ParsedSyntax.Statement("var result = box + one;");
        var statement = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(syntax, f.Binding, f.Builder));

        _ = Assert.IsType<BinaryExpression>(statement.Initializer);
        _ = Assert.IsType<ErrorType>(statement.Local.Type);
        Assert.False(statement.Local.IsFailed);
        Assert.False(PriorFailure.Of(f.Bind(ParsedSyntax.Postfix("result").Target)));
        Assert.Empty(f.Diagnostics.ToImmutableArray());

        var diagnostic = Assert.Single(f.Built.Analyze(new OperatorAnalyzer(), statement));
        Assert.Equal("MIST0200", diagnostic.Number.Value);
        Assert.Equal("fragment.mist", diagnostic.Location.Path);
        Assert.Equal(14, diagnostic.Position().Start.Column);
    }
}