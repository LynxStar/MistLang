using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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

    [Fact]
    public void AnIndexReadRetainsTheIndexersRefinedParameter()
    {
        var f = new BindingFragments();
        var list = HandBuiltModel.Class("List");
        var integer = f.Built.Type("Int32");
        var slot = HandBuiltModel.Refined(integer);
        var indexer = new Indexer(integer, [new Parameter("index", slot)], DeclarationFragments.Public)
        {
            DeclaringType = list,
            Getter = new PropertyAccessor { IsAuto = true },
        };
        list.IndexersList.Add(indexer);
        _ = f.Local("xs", list);
        var syntax = ParsedSyntax.Statement("var n = xs[1];");

        var declaration = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(syntax, f.Binding, f.Builder));

        Assert.Empty(f.Diagnostics.Admitted);
        var read = Assert.IsType<IndexExpression>(declaration.Initializer);
        Assert.Same(indexer, read.Indexer);
        Assert.Same(slot, read.ParameterType);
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