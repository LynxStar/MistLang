using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class AnalysisInputBindingTests
{
    [Fact]
    public void ABreakRetainsItsWrittenSiteForLoopAnalysis()
    {
        var f = new BindingFragments();
        var syntax = ParsedSyntax.Statement("break;");

        var statement = StatementBinder.BindStatement(syntax, f.Binding, f.Builder);

        Assert.Same(syntax, Assert.IsType<BreakStatement>(statement).Node);
        Assert.Empty(f.Diagnostics.Admitted);
    }

    [Theory]
    [InlineData("p + 1")]
    [InlineData("u.Length")]
    [InlineData("p?.Describe()")]
    public void AnUnreportedInitializerSurvivesInTheLocal(string text)
    {
        var f = new BindingFragments();
        var box = HandBuiltModel.Class("Box");
        box.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        _ = BindingFragments.Member(box, "Describe", f.Built.Type("String"));
        _ = f.Local("p", box);
        _ = f.Local("u", UnknownType.Instance);
        var syntax = ParsedSyntax.Statement($"var n = {text};");

        var declaration = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(syntax, f.Binding, f.Builder));

        Assert.Empty(f.Diagnostics.Admitted);
        var initializer = Assert.IsAssignableFrom<Expression>(declaration.Initializer);
        Assert.Same(initializer, declaration.Local.FailureSource);
        Assert.False(declaration.Local.IsFailed);
        Assert.True(FailureDependency.NeedsAnalysis(initializer));
        var owner = initializer switch
        {
            InvocationExpression call => call.Receiver,
            ErrorExpression pending => Assert.Single(pending.FallbackInputs),
            _ => initializer,
        };
        Assert.Same(ErrorType.Instance, owner.Type);
        Assert.True(text switch
        {
            "p + 1" => owner is BinaryExpression { OperatorKind: BinaryOperatorKind.Add },
            "u.Length" => owner is MemberAccessExpression { Receiver.Type: UnknownType, MemberName: "Length" },
            "p?.Describe()" => owner is MemberAccessExpression { IsConditional: true, MemberName: "Describe" },
            _ => false,
        });
    }

    [Theory]
    [InlineData("new List<int>()", "xs.Add(1);", 1)]
    [InlineData("new List<int> { 1 }", "xs.Clear();", 0)]
    public void AnIndexReadRetainsTheIndexersRefinedParameter(string initializer, string operation, int at)
    {
        var f = new BindingFragments();
        var types = new ListIndexFragments(f.Built);
        f.Register(types.List);
        var creation = ParsedSyntax.Statement($"var xs = {initializer};");
        var xs = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(creation, f.Binding, f.Builder));
        var count = ParsedSyntax.Statement("var length = xs.Count;");
        var length = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(count, f.Binding, f.Builder));
        var write = Assert.IsType<ExpressionStatement>(StatementBinder.BindStatement(ParsedSyntax.Statement(operation), f.Binding, f.Builder));
        var syntax = ParsedSyntax.Statement($"var n = xs[{at}];");

        var declaration = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(syntax, f.Binding, f.Builder));

        Assert.Empty(f.Diagnostics.Admitted);
        var created = Assert.IsType<NewExpression>(xs.Initializer);
        Assert.Same(types.Constructor, created.Constructor);
        var call = Assert.IsType<InvocationExpression>(write.Expression);
        if(operation == "xs.Clear();")
        {
            var item = Assert.Single(created.Initializer);
            Assert.Same(types.Add, item.Add);
            Assert.Same(f.Built.Type("Int32"), Assert.Single(item.AddParameterTypes!));
            Assert.Same(types.Clear, call.Method);
        }
        else
        {
            Assert.Same(types.Add, call.Method);
            Assert.Same(f.Built.Type("Int32"), Assert.Single(call.ParameterTypes!));
        }

        var callee = Assert.IsType<MemberAccessExpression>(call.Receiver);
        Assert.Same(xs.Local, Assert.IsType<LocalReferenceExpression>(callee.Receiver).Local);
        var access = Assert.IsType<MemberAccessExpression>(length.Initializer);
        Assert.Same(xs.Local, Assert.IsType<LocalReferenceExpression>(access.Receiver).Local);
        Assert.Same(types.Count, Assert.IsType<PropertyResult>(access.Member).Property);
        var read = Assert.IsType<IndexExpression>(declaration.Initializer);
        Assert.Same(xs.Local, Assert.IsType<LocalReferenceExpression>(read.Receiver).Local);
        Assert.Same(types.Integers, read.Receiver.Type);
        Assert.Equal(at, Assert.IsType<int>(Assert.IsType<LiteralExpression>(read.Index).Value));
        Assert.Same(types.Indexer, read.Indexer);
        Assert.Same(types.IndexType, read.ParameterType);
        Assert.Null(read.ParameterTypes);
        Assert.Same(f.Built.Type("Int32"), read.Type);
    }

    [Fact]
    public void AnInferredListOfLinearPagesReachesTheOwnedParameterAsTheSameLocal()
    {
        var f = new BindingFragments();
        var types = new ListTransferFragments(f.Built);
        f.Register(types.Page);
        f.Register(types.List);
        f.Register(types.Shelf);

        var creation = ParsedSyntax.Statement("var xs = new List<Page>();");
        var declaration = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(creation, f.Binding, f.Builder));
        var transfer = ParsedSyntax.Statement("Shelf.Take(xs);");
        var statement = Assert.IsType<ExpressionStatement>(StatementBinder.BindStatement(transfer, f.Binding, f.Builder));

        Assert.Empty(f.Diagnostics.Admitted);
        Assert.Same(types.Constructor, Assert.IsType<NewExpression>(declaration.Initializer).Constructor);
        Assert.True(declaration.Local.InfersOwnership);
        Assert.Equal(OwnershipKind.Unrestricted, declaration.Local.Ownership);
        Assert.Same(types.Pages, declaration.Local.Type);
        var call = Assert.IsType<InvocationExpression>(statement.Expression);
        Assert.Same(types.Take, call.Method);
        Assert.NotNull(call.ParameterTypes);
        Assert.Same(types.Pages, Assert.Single(call.ParameterTypes));
        Assert.Same(declaration.Local, Assert.IsType<LocalReferenceExpression>(Assert.Single(call.Arguments)).Local);
    }
}