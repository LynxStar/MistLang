using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ReadonlyOperatorCallDecisionTests
{
    private readonly HandBuiltModel model = new();
    private readonly ClassType counter = HandBuiltModel.Class("Counter");
    private readonly ClassType wrapped = HandBuiltModel.Class("Wrapped");
    private readonly ClassType integer;
    private readonly Field count;

    public ReadonlyOperatorCallDecisionTests()
    {
        integer = model.Type("Int32");
        count = new Field("Count", integer, default, default) { DeclaringType = counter };
        counter.FieldsList.Add(count);
    }

    [Theory]
    [InlineData("binary", true, "operator +")]
    [InlineData("binary", false, null)]
    [InlineData("unary", true, "operator -")]
    [InlineData("unary", false, null)]
    [InlineData("cast", true, "operator Wrapped")]
    [InlineData("cast", false, null)]
    [InlineData("implicit conversion", true, "operator Wrapped")]
    [InlineData("implicit conversion", false, null)]
    public void AnUndeclaredOperatorIsJudgedByWhetherItsBodyWrites(string form, bool writes, string? refused)
    {
        var findings = Peek(form, writes ? Writes() : Reads());

        Assert.Equal(
            refused is null
                ? []
                : [$"MIST0257: Cannot call '{refused}' from readonly method 'Peek': it is not readonly. A non-readonly call requires a local member on an owned receiver."],
            findings.Select(finding => $"{finding.Number.Value}: {finding.Message}"));
    }

    private IReadOnlyList<Diagnostic> Peek(string form, Block operatorBody)
    {
        var undeclared = new MemberModifiers { IsStatic = true };
        Expression expression = form switch
        {
            "binary" => new BinaryExpression(HandBuiltModel.Node(37), Handed(), BinaryOperatorKind.Add, Handed(), counter)
            {
                Operator = new Operator(OperatorKind.Plus, counter, [new Parameter("a", counter), new Parameter("b", counter)], undeclared) { Body = operatorBody, DeclaringType = counter },
            },
            "unary" => new UnaryExpression(HandBuiltModel.Node(37), UnaryOperatorKind.Negate, Handed(), counter)
            {
                Operator = new Operator(OperatorKind.Minus, counter, [new Parameter("a", counter)], undeclared) { Body = operatorBody, DeclaringType = counter },
            },
            "cast" => new CastExpression(HandBuiltModel.Node(37), Handed(), wrapped, [Conversion(isImplicit: false, undeclared, operatorBody)], wrapped),
            "implicit conversion" => new ImplicitConversionExpression(HandBuiltModel.Node(37), Handed(), wrapped, [Conversion(isImplicit: true, undeclared, operatorBody)]),
            _ => throw new ArgumentOutOfRangeException(nameof(form)),
        };
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(new LocalVariable("result", expression.Type), expression));
        var peek = new Method("Peek", integer, [], new MemberModifiers { IsReadonly = true }) { Body = body, DeclaringType = counter };

        return model.Analyze(new ReadonlyAnalyzer(), body, [wrapped], counter, peek);
    }

    private ConversionFunction Conversion(bool isImplicit, MemberModifiers modifiers, Block operatorBody)
    {
        var conversion = new CastOperator(wrapped, new Parameter("c", counter), isImplicit, modifiers) { Body = operatorBody, DeclaringType = wrapped };
        wrapped.CastOperatorsList.Add(conversion);
        return new ConversionFunction(conversion, counter, wrapped);
    }

    private LocalReferenceExpression Handed()
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("c", counter) { Parameter = new Parameter("c", counter) });
    }

    private Block Writes()
    {
        return HandBuiltModel.Block(new ExpressionStatement(new AssignmentExpression(
            HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), count), HandBuiltModel.Literal(integer, 1L), integer)));
    }

    private Block Reads()
    {
        return HandBuiltModel.Block(new ReturnStatement(new FieldReferenceExpression(HandBuiltModel.Node(), count), integer));
    }
}