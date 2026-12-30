using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ListRuleTests
{
    [Theory]
    [InlineData("Add", 1L, "MIST0277")]
    [InlineData("Clear", 0L, "MIST0277")]
    [InlineData("guard", 0L, null)]
    public void CountMustStillProveTheIndexAtTheRead(string operation, long at, string? expected)
    {
        var f = new FieldEffectFragments();
        var h = f.H;
        var count = new Property("Count", h.Int, new MemberModifiers { IsLocal = true, IsReadonly = true })
        {
            DeclaringType = f.Owner,
            Getter = FieldEffectFragments.Accessor(HandBuiltModel.Block(new ReturnStatement(new FieldReferenceExpression(HandBuiltModel.Node(), f.Count), h.Int))),
        };
        var bounds = new ConjunctionPattern(HandBuiltModel.Node(), h.Int, [
            h.Compare(h.Int, ComparisonKind.GreaterThanOrEqual, 0L),
            h.Compare(h.Int, ComparisonKind.LessThan, new PropertyReferenceExpression(HandBuiltModel.Node(), count)),
        ]);
        var slot = HandBuiltRefinements.RefinePattern(h.Int, bounds, null);
        var indexer = new Indexer(h.Int, [new Parameter("index", slot)], new MemberModifiers { IsLocal = true })
        {
            DeclaringType = f.Owner,
            Getter = new PropertyAccessor
            {
                OwnModifiers = new MemberModifiers { IsReadonly = true, IsLocal = true },
                Body = f.Reads(),
            },
        };
        var xs = HandBuiltRefinements.Local(f.Owner, "xs");
        var creation = new NewExpression(HandBuiltModel.Node(), f.Owner, [], null, [], null);
        var read = new IndexExpression(ParsedSyntax.Expression($"xs[{at}]"), HandBuiltRefinements.Read(xs.Local), h.Literal(at), h.Int)
        {
            Indexer = indexer,
            ParameterType = slot,
        };
        var observed = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(xs.Local), "Count", h.Int,
            member: new PropertyResult(count, f.Owner, []));
        var guard = h.Binary(observed, BinaryOperatorKind.GreaterThan, h.Literal(0L));
        var access = HandBuiltRefinements.Evaluate(read);
        var fresh = HandBuiltRefinements.Give(xs, creation);

        var body = operation switch
        {
            "Add" => HandBuiltModel.Block(fresh, WriteCount(f, xs, "Add"), access),
            "Clear" => HandBuiltModel.Block(fresh, HandBuiltRefinements.If(guard, WriteCount(f, xs, "Clear"), access)),
            _ => HandBuiltModel.Block(fresh, HandBuiltRefinements.If(guard, access)),
        };

        var findings = h.Built.Analyze(new RefinementAnalyzer(), body);
        Assert.Equal(expected, findings.SingleOrDefault()?.Number.Value);
    }

    private static ExpressionStatement WriteCount(FieldEffectFragments f, LocalReferenceExpression xs, string name)
    {
        var add = name == "Add";
        var change = HandBuiltRefinements.Assign(new FieldReferenceExpression(HandBuiltModel.Node(), f.Count), f.H.Literal(add ? 1L : 0L));
        var method = new Method(name, f.H.Built.Type("Void"), add ? [new Parameter("item", f.H.Int)] : [], new MemberModifiers { IsLocal = true })
        {
            DeclaringType = f.Owner,
            Body = HandBuiltModel.Block(HandBuiltRefinements.Evaluate(change)),
        };
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(xs.Local), name, method.ReturnType,
            member: new MethodGroupResult([method]));
        return HandBuiltRefinements.Evaluate(new InvocationExpression(HandBuiltModel.Node(), callee, add ? [f.H.Literal(1L)] : [],
            method.ReturnType, method, add ? [f.H.Int] : []));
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