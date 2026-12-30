using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltRefinements;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class InequalityGuardDecisionTests
{
    [Theory]
    [InlineData(false, false, false, false, false, false, false)]
    [InlineData(true, false, false, false, false, false, false)]
    [InlineData(false, true, true, false, false, false, false)]
    [InlineData(true, true, true, false, false, false, false)]
    [InlineData(false, false, true, true, false, false, false)]
    [InlineData(true, false, true, true, false, false, false)]
    [InlineData(false, false, false, false, true, false, false)]
    [InlineData(false, false, false, false, false, true, false)]
    [InlineData(true, false, false, false, false, false, true)]
    [InlineData(false, true, false, true, false, false, false)]
    public void AnEquivalentNonemptyGuard_ProvesTheElementAccess(
        bool reversed, bool equality, bool negated, bool earlyReturn, bool otherwise, bool fromEnd, bool write)
    {
        var h = new HandBuiltRefinements();
        var xs = ParameterRead("xs", ErasedArray(h));
        var condition = Compare(h, h.Length(xs), h.Literal(0), reversed, equality, negated);
        var position = fromEnd ? (Expression)h.Back(h.Literal(1)) : h.Literal(0);
        var index = new IndexExpression(HandBuiltModel.Node(), Read(xs.Local), position, h.Int);
        var read = new ReturnStatement(index, h.Int);
        var fallback = new ReturnStatement(h.Literal(0), h.Int);
        var access = write
            ? HandBuiltModel.Block(
                Evaluate(Assign(new IndexExpression(HandBuiltModel.Node(), Read(xs.Local), h.Literal(0), h.Int), h.Literal(1))), read)
            : HandBuiltModel.Block(read);
        var body = earlyReturn
            ? HandBuiltModel.Block(If(condition, fallback), read)
            : otherwise
                ? HandBuiltModel.Block(new IfStatement(condition, access, HandBuiltModel.Block(fallback)))
                : HandBuiltModel.Block(new IfStatement(condition, access, null), fallback);

        Assert.Empty(h.Built.Analyze(new RefinementAnalyzer(), body, member: Method(h, body, xs.Local.Parameter!)));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void AnInequalityWithinAnIntegralBound_ProvesTheElementAccess(bool reversed, bool equality, bool earlyReturn)
    {
        var h = new HandBuiltRefinements();
        var xs = ParameterRead("xs", ErasedArray(h));
        var minusOne = new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, h.Literal(1), h.Int);
        var domain = RefinePattern(h.Int, new ConjunctionPattern(HandBuiltModel.Node(), h.Int,
            [h.Compare(h.Int, ComparisonKind.GreaterThanOrEqual, minusOne), h.Compare(h.Int, ComparisonKind.LessThanOrEqual, 1)]), null);
        var i = ParameterRead("i", domain);
        var notMinusOne = Compare(h, i, new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, h.Literal(1), h.Int),
            reversed, equality, equality || earlyReturn);
        var enough = h.Binary(h.Length(xs), BinaryOperatorKind.GreaterThanOrEqual, h.Literal(2));
        var access = new IndexExpression(HandBuiltModel.Node(), Read(xs.Local), Read(i.Local), h.Int);
        var read = new ReturnStatement(access, h.Int);
        var fallback = new ReturnStatement(h.Literal(0), h.Int);
        var body = earlyReturn
            ? HandBuiltModel.Block(If(notMinusOne, fallback), If(enough, read), new ReturnStatement(h.Literal(0), h.Int))
            : HandBuiltModel.Block(If(h.And(notMinusOne, enough), read), fallback);

        Assert.Empty(h.Built.Analyze(new RefinementAnalyzer(), body, member: Method(h, body, xs.Local.Parameter!, i.Local.Parameter!)));
    }

    [Theory]
    [InlineData(false, false, false, false, false)]
    [InlineData(true, false, false, false, false)]
    [InlineData(false, true, true, false, false)]
    [InlineData(true, true, true, false, false)]
    [InlineData(false, false, true, true, false)]
    [InlineData(false, false, false, true, true)]
    [InlineData(true, false, false, true, true)]
    public void AnEquivalentIntegralGuard_ProvesTheLocalRefinement(
        bool reversed, bool equality, bool negated, bool earlyReturn, bool needsZero)
    {
        var h = new HandBuiltRefinements();
        var x = ParameterRead("x", h.Int);
        var zero = h.Compare(h.Int, ComparisonKind.Equal, 0);
        var target = RefinePattern(h.Int, needsZero ? zero : new NegatedPattern(HandBuiltModel.Node(), h.Int, zero), needsZero ? "Zero" : "NonZero");
        var copy = Local(target, "copy");
        var declaration = Give(copy, Read(x.Local));
        var read = new ReturnStatement(Read(copy.Local), h.Int);
        var fallback = new ReturnStatement(h.Literal(1), h.Int);
        var condition = Compare(h, x, h.Literal(0), reversed, equality, negated);
        var body = earlyReturn
            ? HandBuiltModel.Block(If(condition, fallback), declaration, read)
            : HandBuiltModel.Block(If(condition, declaration, read), fallback);

        Assert.Empty(h.Built.Analyze(new RefinementAnalyzer(), body, member: Method(h, body, x.Local.Parameter!)));
    }

    private static ConstructedType ErasedArray(HandBuiltRefinements h)
    {
        var sequence = Assert.IsType<ConstructedType>(h.Sequence());
        return h.Built.Interner.GetOrCreateConstructedType(sequence.Definition,
            [h.Int, h.Built.Interner.GetOrCreateUnknownValue(h.Int)]);
    }

    private static LocalReferenceExpression ParameterRead(string name, IMistType type)
    {
        return Read(new LocalVariable(name, type) { Parameter = new Parameter(name, type) });
    }

    private static Method Method(HandBuiltRefinements h, Block body, params Parameter[] parameters)
    {
        return new Method("At", h.Int, [.. parameters], DeclarationFragments.Public with { IsStatic = true }) { Body = body };
    }

    private static Expression Compare(
        HandBuiltRefinements h, Expression subject, Expression bound, bool reversed, bool equality, bool negated)
    {
        var kind = equality ? BinaryOperatorKind.Equal : BinaryOperatorKind.NotEqual;
        var comparison = reversed ? h.Binary(bound, kind, subject) : h.Binary(subject, kind, bound);
        return negated ? h.Not(comparison) : comparison;
    }
}