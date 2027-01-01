using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

using static Mist.Tests.Helpers.HandBuiltRefinements;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class RefinementDecisionTests
{
    private readonly HandBuiltRefinements h = new();

    private RefinedType Adult => h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 18L, "Adult");

    [Fact]
    public void ADeclaredSubsetOrAnExactLocalMeetsTheTarget()
    {
        var adult = Adult;
        var drinking = h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 21L, "DrinkingAge");
        var digit = h.Between(h.Int, 0L, 9L);
        var y = Local(h.Int);
        var method = new Method("Grown", adult, [], new MemberModifiers());
        var promised = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), [], adult, method, []);

        AssertAdmitted(Need(Local(adult), adult), Need(Local(drinking), adult),
            Need(Local(digit), h.Between(h.Int, 0L, 100L)), Need(Local(adult), h.Int),
            Need(promised, adult), Give(y, h.Literal(40L)), Need(y, adult),
            Need(h.Literal(70L), h.Refine(adult, ComparisonKind.GreaterThanOrEqual, 65L, "Senior")));
    }

    [Theory]
    [InlineData(nameof(BinaryOperatorKind.GreaterThanOrEqual), 18L, false)]
    [InlineData(nameof(BinaryOperatorKind.GreaterThan), 17L, false)]
    [InlineData(nameof(BinaryOperatorKind.GreaterThanOrEqual), 21L, false)]
    [InlineData(nameof(BinaryOperatorKind.LessThanOrEqual), 18L, true)]
    public void EitherOperandOfAComparisonCanSupplyTheLowerBound(string operatorName, long bound, bool mirrored)
    {
        var x = Local(h.Int);
        var literal = h.Literal(bound);
        var op = Enum.Parse<BinaryOperatorKind>(operatorName);
        var test = mirrored ? h.Binary(literal, op, x) : h.Binary(x, op, literal);
        AssertAdmitted(If(test, Need(x, Adult)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AComparisonOrATypePatternProvesThePassingValue(bool typed)
    {
        var x = Local(h.Int);
        var adult = Adult;
        Pattern pattern = typed
            ? new TypeTestPattern(HandBuiltModel.Node(), adult, Local(adult).Local, refinement: adult.Predicate)
            : h.Compare(h.Int, ComparisonKind.GreaterThanOrEqual, 18L);
        var test = new IsPatternExpression(HandBuiltModel.Node(), x, pattern, h.Bool);
        AssertAdmitted(If(test, Need(x, adult), Evaluate(h.Call(x, adult))));
    }

    [Fact]
    public void AnEarlyReturnAndANegatedGuardBothExcludeTheFailedComparison()
    {
        var x = Local(h.Int);
        var test = h.Binary(x, BinaryOperatorKind.LessThan, h.Literal(18L));
        AssertAdmitted(If(h.Not(test), Need(x, Adult)), If(test, new ReturnStatement(null, null)), Need(x, Adult));
    }

    [Fact]
    public void ConjunctionsInAnExpressionPatternOrNestedBranchesNarrowBothEnds()
    {
        var x = Local(h.Int);
        var percent = h.Between(h.Int, 0L, 100L);
        var low = h.Binary(x, BinaryOperatorKind.GreaterThanOrEqual, h.Literal(0L));
        var high = h.Binary(x, BinaryOperatorKind.LessThanOrEqual, h.Literal(100L));
        var pattern = new IsPatternExpression(HandBuiltModel.Node(), x, percent.Predicate!, h.Bool);

        AssertAdmitted(If(h.And(low, high), Need(x, percent)),
            If(low, If(high, Need(x, percent))), If(pattern, Need(x, percent)));
    }

    [Fact]
    public void AlternativeGuardsAndLoopReentryPreserveTheRequiredLowerBound()
    {
        var x = Local(h.Int);
        var enough = h.Binary(x, BinaryOperatorKind.GreaterThanOrEqual, h.Literal(18L));
        var older = h.Binary(x, BinaryOperatorKind.GreaterThanOrEqual, h.Literal(30L));
        AssertAdmitted(If(h.Binary(enough, BinaryOperatorKind.LogicalOr, older), Need(x, Adult)),
            new WhileStatement(enough, HandBuiltModel.Block(Need(x, Adult),
                Evaluate(Assign(x, h.Binary(x, BinaryOperatorKind.Subtract, h.Literal(1L), h.Int))))));
    }

    [Fact]
    public void ArgumentProofUsesTheClosedTargetAndFlowAtTheCall()
    {
        var x = Local(h.Int);
        var y = Local(h.Int);
        var adult = Adult;
        var drinking = h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 21L);
        var underHundred = h.Refine(h.Int, ComparisonKind.LessThan, 100L, null);
        var both = h.Refine(adult, ComparisonKind.LessThanOrEqual, 65L, null);
        var notEighteen = Excluding(h.Int, h.Literal(18L));
        var wide = h.Built.Type("Int64");
        var wideWhere = Excluding(wide, h.Literal(18L, wide));
        var digit = h.Between(h.Int, 0L, 9L);

        AssertAdmitted(Evaluate(h.Call(h.Literal(30L), adult)), Evaluate(h.Call(Local(adult), adult)),
            Evaluate(h.Call(Local(drinking), adult)), Evaluate(h.Call(Local(drinking), drinking)),
            Give(y, h.Literal(40L)), Evaluate(h.Call(y, adult)),
            If(h.Binary(x, BinaryOperatorKind.GreaterThanOrEqual, h.Literal(18L)), Evaluate(h.Call(x, adult))),
            Evaluate(h.Call(h.Literal(42L), underHundred)), Evaluate(h.Call(Local(digit), underHundred)),
            If(h.Binary(x, BinaryOperatorKind.LessThan, h.Literal(100L)), Evaluate(h.Call(x, underHundred))),
            Evaluate(h.Call(h.Literal(30L), both)), Evaluate(h.Call(Local(h.Between(h.Int, 21L, 65L)), both)),
            Evaluate(h.Call(h.Literal(3L), notEighteen)), Give(y, h.Literal(3L)), Evaluate(h.Call(y, notEighteen)),
            If(h.Binary(x, BinaryOperatorKind.NotEqual, h.Literal(18L)), Evaluate(h.Call(x, notEighteen))),
            Evaluate(h.Call(h.Literal(3L, wide), wideWhere)),
            Evaluate(h.Call(Local(h.Between(h.Int, 0L, 49L)), underHundred)),
            Evaluate(h.Call(h.Literal("a"), h.String)));
    }

    [Fact]
    public void CastsProveTheRuntimeTargetOrSelectedOperatorInput()
    {
        var x = Local(h.Int);
        var adult = Adult;
        var older = h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 21L);
        var small = h.Refine(h.Built.Type("Byte"), ComparisonKind.LessThanOrEqual, 10L);
        var voter = HandBuiltModel.Class("Voter");
        var conversion = HandBuiltModel.Conversion(voter, adult, voter, isImplicit: false);
        CastExpression to(Expression operand, IMistType target)
        {
            return new(HandBuiltModel.Node(), operand, target, [], target);
        }

        CastExpression toVoter(Expression operand)
        {
            return new(HandBuiltModel.Node(), operand, voter, [new ConversionFunction(conversion, adult, voter)], voter);
        }

        AssertAdmitted(Evaluate(to(h.Literal(21L), adult)), Evaluate(to(Local(adult), h.Int)),
            Evaluate(to(Local(older), adult)), Evaluate(to(h.Literal(10L), small)),
            Evaluate(to(Local(adult), new UnionType([adult, h.String]))),
            Evaluate(to(h.Literal(10L), new UnionType([small, h.String]))),
            Evaluate(toVoter(h.Literal(25L))), Evaluate(toVoter(Local(older))),
            If(h.Binary(x, BinaryOperatorKind.GreaterThanOrEqual, h.Literal(18L)), Evaluate(to(x, adult)), Evaluate(toVoter(x))),
            Give(x, h.Literal(40L)), Evaluate(to(x, adult)));
    }

    [Theory]
    [InlineData("declaration", "MIST0271")]
    [InlineData("call", "MIST0271")]
    [InlineData("cast", "MIST0271")]
    public void DistinctSitesGetDistinctFindings(string site, string expected)
    {
        var adult = Adult;
        Statement position(int offset)
        {
            var value = h.Literal(7L, offset: offset);
            return site switch
            {
                "declaration" => Need(value, adult),
                "call" => Evaluate(h.Call(value, adult)),
                _ => Evaluate(new CastExpression(HandBuiltModel.Node(offset), value, adult, [], adult)),
            };
        }

        var findings = h.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(position(5), position(21)));
        Assert.Equal(new[] { (expected, 6), (expected, 22) },
            findings.Select(finding => (finding.Number.Value, finding.Position().Start.Column)));
    }

    [Fact]
    public void AnIndeterminateOperandDoesNotRequireRefinementOrIndexProof()
    {
        var missing = new ErrorExpression(HandBuiltModel.Node());
        var adult = Adult;
        AssertAdmitted(Need(missing, adult), Evaluate(h.Call(missing, adult)),
            Evaluate(h.At(h.Array(3L), missing)), Evaluate(new CastExpression(HandBuiltModel.Node(), missing, adult, [], adult)));
    }

    [Fact]
    public void CallsAndClosuresThatDoNotWriteALocalPreserveItsValue()
    {
        var n = Local(h.Int, "n");
        var other = Local(h.Int, "other");
        var fn = h.Built.Interner.GetOrCreateFunctionType([], h.Int);
        var lower = new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(Evaluate(Assign(other, h.Literal(1L)))), false, fn);
        var readOnly = new Parameter("value", h.Int, new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.In));
        var peek = new Method("Peek", h.Int, [readOnly], new MemberModifiers());
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), peek),
            [n], h.Int, peek, [h.Int])
        { WrittenRef = [true] };

        AssertAdmitted(Give(n, h.Literal(30L)), Give(other, h.Literal(40L)), Evaluate(lower),
            Evaluate(new InvocationExpression(HandBuiltModel.Node(), lower, [], h.Int, null, [])),
            Evaluate(h.Call(n, Adult)), Evaluate(call), Need(n, Adult));
    }

    private RefinedType Excluding(IMistType type, Expression excluded)
    {
        return RefinePattern(type, new NegatedPattern(HandBuiltModel.Node(), type, h.Compare(type, ComparisonKind.Equal, excluded)), null);
    }

    private void AssertAdmitted(params Statement[] statements)
    {
        Assert.Empty(h.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(statements)));
    }
}