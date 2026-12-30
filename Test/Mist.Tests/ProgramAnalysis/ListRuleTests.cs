using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ListRuleTests
{
    [Theory]
    [InlineData("Add", 1, "MIST0277")]
    [InlineData("Clear", 0, "MIST0277")]
    [InlineData("guard", 0, null)]
    public void CountMustStillProveTheIndexAtTheRead(string operation, int at, string? expected)
    {
        var h = new HandBuiltRefinements();
        var f = new ListIndexFragments(h.Built);
        var creation = operation == "Add"
            ? new NewExpression(ParsedSyntax.Expression("new List<int>()"), f.Integers, [], f.Constructor, [], [])
            : SingletonList(f, h);
        var xs = new LocalVariable("xs", f.Integers) { InfersOwnership = true, FailureSource = creation };
        var fresh = new LocalDeclarationStatement(xs, creation);
        var syntax = ParsedSyntax.Postfix($"xs[{at}]");
        var suffix = Assert.IsType<IndexSuffixPostfixSuffixNode>(Assert.Single(syntax.Suffix));
        var index = new LiteralExpression(suffix.Index, at, h.Int);
        var read = new IndexExpression(suffix, new LocalReferenceExpression(syntax.Target, xs), index, h.Int)
        {
            Indexer = f.Indexer,
            ParameterType = f.IndexType,
        };
        var observed = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(xs), "Count", h.Int,
            member: new PropertyResult(f.Count, f.List, []));
        var guard = h.Binary(observed, BinaryOperatorKind.GreaterThan, h.Literal(0));
        var target = new LocalVariable("a", h.Int) { InfersOwnership = true, FailureSource = read };
        var access = new LocalDeclarationStatement(target, read);
        var body = operation switch
        {
            "Add" => HandBuiltModel.Block(fresh, Call(f.Add, xs, h.Literal(1)), access),
            "Clear" => HandBuiltModel.Block(fresh, HandBuiltRefinements.If(guard, Call(f.Clear, xs), access)),
            "guard" => HandBuiltModel.Block(fresh, HandBuiltRefinements.If(guard, access)),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };

        var findings = h.Built.Analyze(new RefinementAnalyzer(), body);
        if(expected is null)
        {
            Assert.Empty(findings);
            return;
        }

        var error = Assert.Single(findings);
        Assert.Equal(expected, error.Number.Value);
        Assert.Equal(DiagnosticHelper.ResolveLocation(index.Node).Location, error.Location);
    }

    private static NewExpression SingletonList(ListIndexFragments f, HandBuiltRefinements h)
    {
        var syntax = ParsedSyntax.Postfix("new List<int> { 1 }");
        var creation = Assert.IsType<ObjectCreationExpressionNoArgsPrimaryNode>(syntax.Target);
        var element = new ObjectInitializerAssignment(creation.Initializer.Assignments!.PropertyAssignment, null, h.Literal(1), null, f.Add)
        {
            AddParameterTypes = [h.Int],
        };
        return new NewExpression(creation, f.Integers, [], f.Constructor, [element], []);
    }

    private static ExpressionStatement Call(Method method, LocalVariable xs, params Expression[] arguments)
    {
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(xs), method.Name, method.ReturnType,
            member: new MethodGroupResult([method]));
        return HandBuiltRefinements.Evaluate(new InvocationExpression(HandBuiltModel.Node(), callee, arguments,
            method.ReturnType, method, [.. arguments.Select(argument => argument.Type)]));
    }

    [Fact]
    public void CountCannotBeReadAfterMovingTheList()
    {
        var model = new HandBuiltModel();
        var f = new ListTransferFragments(model);
        var creation = new NewExpression(ParsedSyntax.Expression("new List<Page>()"), f.Pages, [], f.Constructor, [], []);
        var xs = new LocalVariable("xs", f.Pages) { InfersOwnership = true, FailureSource = creation };
        var fresh = new LocalDeclarationStatement(xs, creation);
        var call = ParsedSyntax.Postfix("Shelf.Take(xs)");
        var method = Assert.IsType<MethodCallSuffixPostfixSuffixNode>(Assert.Single(call.Suffix));
        var callee = new MemberAccessExpression(method, new TypeReferenceExpression(call.Target, f.Shelf),
            "Take", f.Take.ReturnType, member: new MethodGroupResult([f.Take]));
        var transfer = new InvocationExpression(call, callee, [new LocalReferenceExpression(method.Arguments!.Argument, xs)],
            f.Take.ReturnType, f.Take, [f.Pages]);

        var access = ParsedSyntax.Postfix("xs.Count");
        var read = new MemberAccessExpression(access, new LocalReferenceExpression(access.Target, xs), "Count", f.Count.Type,
            member: new PropertyResult(f.Count, f.List, []));
        var target = new LocalVariable("a", f.Count.Type) { InfersOwnership = true, FailureSource = read };
        var body = HandBuiltModel.Block(fresh, new ExpressionStatement(transfer), new LocalDeclarationStatement(target, read));

        var error = Assert.Single(model.Analyze(new OwnershipCheckAnalyzer(), body, [f.List, f.Page, f.Shelf]));
        Assert.Equal("MIST0227", error.Number.Value);
        Assert.Equal(DiagnosticHelper.ResolveLocation(access.Target).Location, error.Location);
    }
}