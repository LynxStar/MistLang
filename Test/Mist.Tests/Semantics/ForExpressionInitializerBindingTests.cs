using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ForExpressionInitializerBindingTests
{
    private readonly BindingFragments fragments = new();

    public ForExpressionInitializerBindingTests()
    {
        fragments.Register(Int);
        fragments.Register(Bool);
    }

    private IMistType Int => fragments.Built.Type("Int32");

    private IMistType Bool => fragments.Built.Type("Boolean");

    [Fact]
    public void AnExpressionInitializerIsBoundOnceAsAStatementAheadOfTheCondition()
    {
        var counter = Assert.IsType<LocalReferenceExpression>(fragments.Local("i", Int)).Local;
        var running = Assert.IsType<LocalReferenceExpression>(fragments.Local("running", Bool)).Local;
        var syntax = ParsedSyntax.Statement("for (i = 0; running;) { }");

        var loop = Assert.IsType<ForStatement>(StatementBinder.BindStatement(syntax, fragments.Binding, fragments.Builder));

        var statement = Assert.IsType<ExpressionStatement>(loop.Initializer);
        var assignment = Assert.IsType<AssignmentExpression>(statement.Expression);
        Assert.Same(counter, Assert.IsType<LocalReferenceExpression>(assignment.Target).Local);
        Assert.Equal(0, Convert.ToInt32(Assert.IsType<LiteralExpression>(assignment.Value).Value, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Same(running, Assert.IsType<LocalReferenceExpression>(loop.Condition).Local);
        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AnExpressionInitializerDeclaresNoLoopLocal()
    {
        var counter = Assert.IsType<LocalReferenceExpression>(fragments.Local("i", Int)).Local;
        var syntax = ParsedSyntax.Statement("for (i = 3;;) { i; }");

        var loop = Assert.IsType<ForStatement>(StatementBinder.BindStatement(syntax, fragments.Binding, fragments.Builder));

        var inBody = Assert.IsType<ExpressionStatement>(Assert.Single(loop.Body.Statements));
        Assert.Same(counter, Assert.IsType<LocalReferenceExpression>(inBody.Expression).Local);
    }
}