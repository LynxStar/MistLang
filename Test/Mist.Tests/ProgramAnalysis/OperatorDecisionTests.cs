using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.HandBuiltRefinements;

namespace Mist.Tests.ProgramAnalysis;

public sealed class OperatorDecisionTests
{
    [Fact]
    [Trait("Tier", "1")]
    public void AUserUnaryOperatorTypesTheExpressionByItsReturnType()
    {
        var model = new HandBuiltModel();
        var money = Struct("Money");
        var boolean = model.Type("Boolean");
        var negation = new Operator(OperatorKind.Exclamation, boolean, [new Parameter("money", money)], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = money,
        };
        money.OperatorsList.Add(negation);

        var choice = OperatorAdmissibility.Unary(UnaryOperatorKind.LogicalNot, money, model.Interner);

        Assert.Same(boolean, choice.Type);
        Assert.Same(negation, choice.Selected?.Declaration);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Int32", "LessThan", "Int64")]
    [InlineData("Int32", "Equal", "Double")]
    [InlineData("String", "Equal", "String")]
    [InlineData("Boolean", "LogicalAnd", "Boolean")]
    [InlineData("Color", "Equal", "Color")]
    [InlineData("Color", "LessThan", "Color")]
    [InlineData("Money", "Equal", "Money")]
    [InlineData("Money", "Add", "Money")]
    [InlineData("anonymous", "Equal", "anonymous")]
    [InlineData("AdultAge", "Add", "Int32")]
    [InlineData("String", "Add", "Int32")]
    [InlineData("Int32", "Add", "String")]
    [InlineData("Int32", "Multiply", "Int64")]
    [InlineData("Int32", "Divide", "Double")]
    [InlineData("String", "LessThan", "Int32", "MIST0200")]
    public void TheOperandTypesDetermineBinaryAdmissibility(string left, string op, string right, string? expected = null)
    {
        var h = new HandBuiltRefinements();
        var money = Struct("Money");
        foreach(var (kind, result) in new[] { (OperatorKind.Plus, money), (OperatorKind.EqualEqual, h.Bool) })
        {
            money.OperatorsList.Add(new Operator(kind, result, [new Parameter("left", money), new Parameter("right", money)],
                new MemberModifiers { IsStatic = true })
            { DeclaringType = money });
        }

        var color = Enum("Color", h.Built.Type("Byte"));
        var box = new AnonymousType(["X"], [h.Int]);
        IMistType type(string name)
        {
            return name switch
            {
                "Color" => color,
                "Money" => money,
                "anonymous" => box,
                "AdultAge" => h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 18, "AdultAge"),
                _ => h.Built.Type(name),
            };
        }

        var binary = System.Enum.Parse<BinaryOperatorKind>(op);
        var finding = OperatorDecision.Binary(binary, type(left), type(right), known => h.Built.Type(known.Name), h.Built.Interner);

        Assert.Equal(expected, finding?.Number.Value);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnInvalidComparisonReportsAtTheBinaryExpression()
    {
        var model = new HandBuiltModel();
        var comparison = new BinaryExpression(Node(30), Local(model.Type("String"), "s"),
            BinaryOperatorKind.LessThan, Literal(model.Type("Int32"), 1), ErrorType.Instance);

        var finding = Assert.Single(model.Analyze(new OperatorAnalyzer(), comparison));

        Assert.Equal("MIST0200", finding.Number.Value);
        Assert.Equal(30, Assert.IsType<SourceRange>(finding.Location).Offset);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, null)]
    [InlineData(false, "MIST0205")]
    public void ConditionalAccessRequiresAnOptionalReceiver(bool optional, string? expected)
    {
        var model = new HandBuiltModel();
        var dog = Class("Dog");
        dog.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        var receiver = optional ? model.Interner.GetOrCreateUnionType([dog, model.Type("Void")]) : dog;

        Assert.Equal(expected, OperatorDecision.Conditional(receiver)?.Number.Value);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void CoalescingAssignmentAdmitsOptionalStorage()
    {
        var model = new HandBuiltModel();
        var optional = model.Interner.GetOrCreateUnionType([model.Type("Int32"), model.Type("Void")]);

        Assert.Null(OperatorDecision.Coalescing(optional, assigns: true));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("coalescing assignment", null)]
    [InlineData("local assignment", null)]
    [InlineData("static own parameter", null)]
    [InlineData("nested reads outer parameter", null)]
    [InlineData("nonstatic capture", null)]
    [InlineData("optional value", null)]
    [InlineData("static capture", "MIST0211")]
    public void APositionIsJudgedInItsBoundContext(string form, string? expected)
    {
        var h = new HandBuiltRefinements();
        var optional = h.Built.Interner.GetOrCreateUnionType([h.Int, h.Built.Type("Void")]);
        var one = h.Literal(1);
        var captured = Local(h.Int, "captured", 37);
        var x = Local(h.Int, "x");
        var y = Local(h.Int, "y");
        var functionType = h.Built.Interner.GetOrCreateFunctionType([h.Int], h.Int);
        var inner = new LambdaExpression(Node(), [y.Local], h.Binary(y, BinaryOperatorKind.Add, x, h.Int), null, false, functionType);
        var innerLocal = Local(functionType, "h");
        var invoke = new InvocationExpression(Node(), innerLocal, [one], h.Int, null, [h.Int]);
        var sum = h.Binary(x, BinaryOperatorKind.Add, one, h.Int);
        var own = Local(h.Int, "y");
        var k = Local(h.Int, "k");
        Statement root = form switch
        {
            "coalescing assignment" => Evaluate(new AssignmentExpression(Node(), Local(optional, "opt"), one, h.Int, isCoalescing: true)),
            "local assignment" => Block(Give(k, one), Evaluate(Assign(k, h.Literal(2)))),
            "static own parameter" => Give(Local(functionType, "f"), new LambdaExpression(Node(), [x.Local], null,
                Block(Give(own, sum), new ReturnStatement(own, h.Int)), true, functionType)),
            "nested reads outer parameter" => Give(Local(functionType, "g"), new LambdaExpression(Node(), [x.Local], null,
                Block(Give(innerLocal, inner), new ReturnStatement(invoke, h.Int)), true, functionType)),
            "nonstatic capture" or "static capture" => Block(Give(captured, one),
                Give(Local(functionType, "f"), new LambdaExpression(Node(), [x.Local], h.Binary(x, BinaryOperatorKind.Add, captured, h.Int),
                    null, form == "static capture", functionType))),
            "optional value" => Give(Local(optional, "o"), one),
            _ => throw new ArgumentOutOfRangeException(nameof(form)),
        };
        if(form == "optional value")
        {
            h.Built.Model.OptionalApplications.Record(h.Int, Node());
        }

        var findings = h.Built.Analyze(new PositionAnalyzer(), root);
        if(expected is null)
        {
            Assert.Empty(findings);
        }
        else
        {
            var finding = Assert.Single(findings);
            Assert.Equal(expected, finding.Number.Value);
            Assert.Equal(37, Assert.IsType<SourceRange>(finding.Location).Offset);
        }
    }

    [Fact]
    [Trait("Tier", "4")]
    public void BindingAnUnresolvedComparisonOperandDoesNotProduceAnAnalysisFinding()
    {
        using var probe = new ComparisonProbe();
        var model = probe.Build(out var binding);
        Assert.Equal("MIST0296", Assert.Single(binding.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)).Number.Value);
        var findings = new DiagnosticBag();

        _ = ProgramAnalysisRunner.Run(model, findings);

        Assert.Empty(findings.ToImmutableArray());
    }

    private sealed class ComparisonProbe() : ProgramModelProbe("MistOperator_")
    {
        protected override string Fixtures => "";
        protected override string Preamble => "";

        public ProgramModel.Model.ProgramModel Build(out System.Collections.Immutable.ImmutableArray<Diagnostic> binding)
        {
            return BuildModel("bool r = nothing < 1;", "", "", out binding);
        }
    }
}