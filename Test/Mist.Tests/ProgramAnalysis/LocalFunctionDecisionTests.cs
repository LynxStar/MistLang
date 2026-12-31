using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltRefinements;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class LocalFunctionDecisionTests
{
    [Theory]
    [InlineData(Accessibility.Public)]
    [InlineData(Accessibility.Internal)]
    public void AStaticLocalFunctionCanReadItsDeclaredParameter(Accessibility accessibility)
    {
        var h = new HandBuiltRefinements();
        var input = new Parameter("x", h.Int);
        var local = new LocalVariable("x", h.Int) { Parameter = input };
        var product = h.Binary(Read(local), BinaryOperatorKind.Multiply, Read(local), h.Int);
        var method = new Method("Sq", h.Int, [input], new MemberModifiers { IsStatic = true, Accessibility = accessibility })
        {
            Body = HandBuiltModel.Block(new ReturnStatement(product, h.Int)),
        };
        var declaration = new LocalFunctionStatement(method, [local]);
        var node = HandBuiltModel.Node();
        var call = new InvocationExpression(node, new MethodReferenceExpression(node, method), [h.Literal(2)], h.Int, method, [h.Int]);
        var body = HandBuiltModel.Block(declaration, Give(Local(h.Int, "r"), call));

        Assert.Empty(h.Built.Analyze(new PositionAnalyzer(), body));
    }

    [Fact]
    public void ANonStaticLocalFunctionCanReadItsEnclosingParameter()
    {
        var h = new HandBuiltRefinements();
        var node = HandBuiltModel.Node();
        var x = new Parameter("x", h.Int);
        var outerLocal = new LocalVariable("x", h.Int) { Parameter = x };
        var y = new Parameter("y", h.Int);
        var innerLocal = new LocalVariable("y", h.Int) { Parameter = y };
        var result = h.Binary(Read(innerLocal), BinaryOperatorKind.Add, Read(outerLocal), h.Int);
        var inner = new Method("Inner", h.Int, [y], default)
        {
            Body = HandBuiltModel.Block(new ReturnStatement(result, h.Int)),
        };
        var innerCall = new InvocationExpression(node, new MethodReferenceExpression(node, inner), [h.Literal(1)], h.Int, inner, [h.Int]);
        var outer = new Method("Outer", h.Int, [x], default)
        {
            Body = HandBuiltModel.Block(new LocalFunctionStatement(inner, [innerLocal]), new ReturnStatement(innerCall, h.Int)),
        };
        var call = new InvocationExpression(node, new MethodReferenceExpression(node, outer), [h.Literal(1)], h.Int, outer, [h.Int]);
        var root = HandBuiltModel.Block(new LocalFunctionStatement(outer, [outerLocal]), Give(Local(h.Int, "r"), call));

        Assert.Empty(h.Built.Analyze(new PositionAnalyzer(), root));
    }

    [Fact]
    public void ALocalFunctionInALambdaCanBeCalledWithTheLambdaParameter()
    {
        var h = new HandBuiltRefinements();
        var node = HandBuiltModel.Node();
        var v = new LocalVariable("v", h.Int);
        var w = new Parameter("w", h.Int);
        var local = new LocalVariable("w", h.Int) { Parameter = w };
        var product = h.Binary(Read(local), BinaryOperatorKind.Multiply, h.Literal(3), h.Int);
        var function = new Method("L", h.Int, [w], default)
        {
            Body = HandBuiltModel.Block(new ReturnStatement(product, h.Int)),
        };
        var innerCall = new InvocationExpression(node, new MethodReferenceExpression(node, function), [Read(v)], h.Int, function, [h.Int]);
        var body = HandBuiltModel.Block(new LocalFunctionStatement(function, [local]), new ReturnStatement(innerCall, h.Int));
        var type = h.Built.Interner.GetOrCreateFunctionType([h.Int], h.Int);
        var g = Local(type, "g");
        var lambda = new LambdaExpression(node, [v], null, body, false, type) { IsTargetTyped = true };
        var call = new InvocationExpression(node, Read(g.Local), [h.Literal(1)], h.Int, null, [h.Int]);
        var root = HandBuiltModel.Block(Give(g, lambda), Give(Local(h.Int, "r"), call));

        Assert.Empty(h.Built.Analyze(new DefiniteAssignmentAnalyzer(), root));
    }

    [Theory]
    [InlineData("assigned before call")]
    [InlineData("assigned before call and declaration")]
    [InlineData("written inside and then outside")]
    [InlineData("assigned on both arms")]
    [InlineData("turned into a function value after assignment")]
    public void AReachableFunctionReadsOnlyAlreadyAssignedCaptures(string form)
    {
        Assert.Empty(Findings(form));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInitializedCaptureCanBeReadOrReassigned(bool writes)
    {
        var h = new HandBuiltRefinements();
        var captured = Local(h.Int, writes ? "count" : "seed");
        var incremented = h.Binary(Read(captured.Local), BinaryOperatorKind.Add, h.Literal(1), h.Int);
        var returnType = writes ? h.Built.Type("Void") : h.Int;
        var function = new Method(writes ? "Bump" : "Grow", returnType, [], default)
        {
            Body = HandBuiltModel.Block(writes ? Evaluate(Assign(Read(captured.Local), incremented)) : new ReturnStatement(incremented, h.Int)),
        };
        var site = HandBuiltModel.Node(40);
        var call = new InvocationExpression(site, new MethodReferenceExpression(site, function), [], returnType, function, []);
        var initialized = Give(captured, h.Literal(writes ? 0 : 1));
        var declaration = new LocalFunctionStatement(function, []);
        var root = writes
            ? HandBuiltModel.Block(initialized, declaration, Evaluate(call), Need(Read(captured.Local), h.Int))
            : HandBuiltModel.Block(initialized, declaration, Need(call, h.Int));

        Assert.Empty(h.Built.Analyze(new DefiniteAssignmentAnalyzer(), root));
    }

    [Fact]
    public void AFunctionInAWithTailReadsItsIntroducedBinding()
    {
        var h = new HandBuiltRefinements();
        var binding = Local(h.Int, "w");
        var input = new Parameter("x", h.Int);
        var local = new LocalVariable("x", h.Int) { Parameter = input };
        var returned = h.Binary(Read(local), BinaryOperatorKind.Multiply, Read(binding.Local), h.Int);
        var function = new Method("Twice", h.Int, [input], default)
        {
            Body = HandBuiltModel.Block(new ReturnStatement(returned, h.Int)),
        };
        var site = HandBuiltModel.Node();
        var call = new InvocationExpression(site,
            new MethodReferenceExpression(site, function), [h.Literal(2)], h.Int, function, [h.Int]);
        var tail = HandBuiltModel.Block(new LocalFunctionStatement(function, [local]), Need(call, h.Int));
        var with = new WithBlockStatement(h.Literal(1), tail, binding.Local);

        Assert.Empty(h.Built.Analyze(new DefiniteAssignmentAnalyzer(), HandBuiltModel.Block(with)));
    }

    [Fact]
    public void AnAssignmentInsideTheFunctionDoesNotCountAtTheCall()
    {
        var finding = Assert.Single(Findings("written only inside"));

        Assert.Equal("MIST0220", finding.Number.Value);
        Assert.Equal(41, finding.Position().Start.Column);
    }

    [Fact]
    public void AnUnassignedCaptureIsReportedOncePerPath()
    {
        var finding = Assert.Single(Findings("two calls before assignment"));

        Assert.Equal("MIST0221", finding.Number.Value);
        Assert.Equal(41, finding.Position().Start.Column);
    }

    private static IReadOnlyList<Diagnostic> Findings(string form)
    {
        var h = new HandBuiltRefinements();
        var x = Local(h.Int, "x");
        var voidType = h.Built.Type("Void");
        var writing = form.StartsWith("written", StringComparison.Ordinal);
        var passedAsValue = form == "turned into a function value after assignment";
        var returned = passedAsValue ? h.Int : voidType;
        var function = new Method(writing ? "Set" : passedAsValue ? "Peek" : "Show", returned, [], default)
        {
            Body = HandBuiltModel.Block(writing ? set(1) : passedAsValue
                ? new ReturnStatement(Read(x.Local, 60), h.Int) : Need(Read(x.Local, 60), h.Int)),
        };
        var declared = new LocalFunctionStatement(function, []);
        var statements = new List<Statement> { new LocalDeclarationStatement(x.Local, null) };
        var atCall = HandBuiltModel.Node(40);
        var call = Evaluate(new InvocationExpression(atCall, new MethodReferenceExpression(atCall, function), [], returned, function, []));
        switch(form)
        {
            case "assigned before call":
                statements.AddRange([declared, set(1), call]);
                break;
            case "assigned before call and declaration":
                statements.AddRange([set(1), call, declared]);
                break;
            case "written inside and then outside":
                statements.AddRange([declared, call, set(2), Need(Read(x.Local), h.Int)]);
                break;
            case "assigned on both arms":
                var flag = Local(h.Bool, "flag");
                statements.Insert(0, Give(flag, h.Literal(true)));
                statements.AddRange([declared, new IfStatement(Read(flag.Local), HandBuiltModel.Block(set(1)), HandBuiltModel.Block(set(2))), call]);
                break;
            case "turned into a function value after assignment":
                var type = h.Built.Interner.GetOrCreateFunctionType([], returned);
                var held = Local(type, "f");
                statements.AddRange([declared, set(1), Give(held, new FunctionReferenceExpression(atCall, null, function, type)),
                    Need(new InvocationExpression(atCall, held, [], returned, null, []), returned)]);
                break;
            case "written only inside":
                statements.AddRange([declared, call, Need(Read(x.Local, 40), h.Int)]);
                break;
            case "two calls before assignment":
                var second = HandBuiltModel.Node(50);
                statements.AddRange([declared, call, Evaluate(new InvocationExpression(second, new MethodReferenceExpression(second, function),
                    [], returned, function, [])), set(1)]);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(form));
        }

        return h.Built.Analyze(new DefiniteAssignmentAnalyzer(), HandBuiltModel.Block([.. statements]));

        ExpressionStatement set(int value)
        {
            return Evaluate(Assign(Read(x.Local), h.Literal(value)));
        }
    }
}