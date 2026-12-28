using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltRefinements;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class RefinementIndexAdmissionTests
{
    private readonly HandBuiltRefinements h = new();

    [Theory]
    [InlineData("Array", 3L, 0L, false, false)]
    [InlineData("Array", 3L, 2L, false, false)]
    [InlineData("Array", 3L, 2L, false, true)]
    [InlineData("Array", 3L, 1L, true, false)]
    [InlineData("Array", 3L, 3L, true, false)]
    [InlineData("Array", 3L, 1L, true, true)]
    [InlineData("Span", 4L, 3L, false, true)]
    public void IntrinsicReadOrWriteUsesTheAllocationLength(string sequence, long size, long position, bool fromEnd, bool writes)
    {
        var values = Local(h.Sequence(sequence));
        var literal = h.Literal(position);
        AssertAdmitted(Give(values, h.Array(size, sequence, erased: true)),
            Access(values, fromEnd ? h.Back(literal) : literal, writes));
    }

    [Fact]
    public void ListLiteralRefinedIndexAndSizedCallSupplyDifferentSourcesOfBounds()
    {
        var values = Local(h.Sequence());
        var list = new ArrayLiteralExpression(HandBuiltModel.Node(), h.Int, [h.Literal(1L), h.Literal(2L), h.Literal(3L)], h.Sequence(length: 3L));
        var digit = Local(h.Between(h.Int, 0L, 9L), "digit");
        var offset = Local(h.Int, "offset");
        var method = new Method("Three", h.Sequence(length: 3L), [], new MemberModifiers());
        InvocationExpression three()
        {
            return new(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), [], method.ReturnType, method, []);
        }

        AssertAdmitted(Give(values, list), Access(values, h.Literal(0L)), Access(values, h.Literal(2L)),
            Access(values, h.Back(h.Literal(1L))), Give(offset, h.Literal(2L)), Access(values, h.Back(offset)),
            Access(h.Array(10L), digit), Access(three(), h.Literal(2L)), Access(three(), h.Back(h.Literal(3L))));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ALoopInductionVariableStaysInsideItsBounds(bool lengthMember, bool writes)
    {
        var values = Local(h.Sequence(), "values");
        AssertAdmitted(Give(values, h.Array(3L, erased: true)),
            Loop(lengthMember ? h.Length(values) : h.Literal(3L), reversed: false, i => Access(values, i, writes)));
    }

    [Fact]
    public void ADescendingLoopCanIndexDownToZero()
    {
        var values = Local(h.Sequence());
        AssertAdmitted(Give(values, h.Array(3L, erased: true)), Loop(h.Literal(0L), reversed: true, i => Access(values, i)));
    }

    [Fact]
    public void InnerAndOuterLengthsAreAvailableForJaggedIteration()
    {
        var inner = h.Sequence(length: 2L);
        var sequence = (ConstructedType)h.Sequence(length: 2L);
        var jagged = h.Built.Interner.GetOrCreateConstructedType(sequence.Definition, [inner, sequence.TypeArguments[1]]);
        var rows = Local(jagged, "rows");
        var literal = new ArrayLiteralExpression(HandBuiltModel.Node(), inner,
            [h.Array(2L), h.Array(2L)], jagged);
        IndexExpression row(Expression i)
        {
            return new(HandBuiltModel.Node(), rows, i, inner) { ParameterType = h.Int };
        }

        AssertAdmitted(Give(rows, literal), Loop(h.Length(rows), reversed: false,
            i => HandBuiltModel.Block(Access(row(i), h.Literal(0L)),
                Loop(h.Length(row(i)), reversed: false, j => Access(row(i), j)))));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AFieldBoundWorksForReadWriteAndEitherReceiverForm(bool writes, bool explicitReceiver)
    {
        var owner = HandBuiltModel.Class("Held");
        var field = new Field("items", h.Sequence(), default, new MemberModifiers())
        {
            DeclaringType = owner,
            Initializer = h.Array(3L),
        };
        Expression values = explicitReceiver
            ? new MemberAccessExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), owner), field.Name, field.Type,
                member: new FieldResult(field, owner, []))
            : new FieldReferenceExpression(HandBuiltModel.Node(), field);
        var index = Local(h.Int);
        var guard = h.And(h.Binary(index, BinaryOperatorKind.GreaterThanOrEqual, h.Literal(0L)),
            h.Binary(index, BinaryOperatorKind.LessThan, h.Length(values)));

        AssertAdmitted(Loop(h.Length(values), reversed: false, i => Access(values, i, writes)),
            If(guard, Access(values, index, writes)), Evaluate(Assign(values, h.Array(3L))), Access(values, h.Literal(2L)));
    }

    [Fact]
    public void AReadonlyFieldKeepsTheGuardAcrossConstructionAndUnrelatedAccessors()
    {
        var owner = HandBuiltModel.Class("Held");
        var field = new Field("items", h.Sequence(), default, new MemberModifiers { IsReadonly = true })
        {
            DeclaringType = owner,
            Initializer = h.Array(2L),
        };
        owner.FieldsList.Add(field);
        var values = new FieldReferenceExpression(HandBuiltModel.Node(), field);
        var plain = new Property("Plain", h.Int, new MemberModifiers())
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        owner.PropertiesList.Add(plain);
        var property = new PropertyReferenceExpression(HandBuiltModel.Node(), plain);
        var guard = h.Binary(h.Length(values), BinaryOperatorKind.GreaterThan, h.Literal(1L));
        var allocation = new NewExpression(HandBuiltModel.Node(), owner, [], null, [], []);
        var log = new Method("Log", h.Built.Type("Void"), [], new MemberModifiers { IsStatic = true })
        {
            Body = HandBuiltModel.Block(),
        };
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), log),
            [], log.ReturnType, log, []);

        AssertAdmitted(If(guard, Evaluate(allocation), Evaluate(call), Evaluate(property),
            Evaluate(Assign(property, h.Literal(2L))), Access(values, h.Literal(1L)), Access(values, h.Back(h.Literal(2L)))));
    }

    [Fact]
    public void SliceExpressionsAndListPatternRemaindersExposeTheirOwnLength()
    {
        var values = Local(h.Sequence(), "values");
        var window = Local(h.Sequence(), "window");
        var middle = Local(h.Sequence(), "middle");
        var boundary = new CatchAllPattern(HandBuiltModel.Node(), h.Int, null);
        var remainder = new CatchAllPattern(HandBuiltModel.Node(), middle.Type, middle.Local);
        var pattern = new ListPattern(HandBuiltModel.Node(),
            [new ListPatternElement(boundary, false, h.Int), new ListPatternElement(remainder, true, middle.Type),
                new ListPatternElement(boundary, false, h.Int)], values.Type);
        var match = new IsPatternExpression(HandBuiltModel.Node(), values, pattern, h.Bool);

        AssertAdmitted(Give(values, h.Array(5L)), Give(window, h.Sliced(values, h.Slice(h.Literal(1L), h.Literal(3L)))),
            Access(window, h.Literal(1L)), If(match, Access(middle, h.Literal(2L))));
    }

    [Theory]
    [InlineData(1L, null)]
    [InlineData(2L, "MIST0274")]
    public void SpanSliceChecksTheStartAgainstTheReceiverAndKeepsItsResultLength(long index, string? expected)
    {
        var span = Local(h.Sequence("Span"));
        var result = span.Type;
        var host = (ClassType)((ConstructedType)result).Definition;
        host.Modifiers = host.Modifiers with { IsIntrinsic = true };
        var length = host.TypeParametersList[1];
        var start = h.Refine(h.Int, ComparisonKind.LessThan, new TypeReferenceExpression(HandBuiltModel.Node(), length), null);
        var slice = new Method("Slice", result, [new Parameter("start", start), new Parameter("length", h.Int)], new MemberModifiers { IsIntrinsic = true })
        { DeclaringType = host };
        var receiver = new MemberAccessExpression(HandBuiltModel.Node(), span, "Slice", result);
        var call = new InvocationExpression(HandBuiltModel.Node(), receiver, [h.Literal(1L), h.Literal(2L)], result, slice, [start, h.Int]);

        var body = HandBuiltModel.Block(Give(span, h.Array(4L, "Span", erased: true)), Access(call, h.Literal(index, offset: 24)));

        RefinedPositionProofTests.AssertReportedAtTheValue(h.Built.Analyze(new RefinementAnalyzer(), body), expected);
    }

    [Fact]
    public void NestedAndShortCircuitGuardsCanProveAnIndexReadAndWrite()
    {
        var values = Local(h.Sequence(), "values");
        var i = Local(h.Int, "i");
        var low = h.Binary(i, BinaryOperatorKind.GreaterThanOrEqual, h.Literal(0L));
        var high = h.Binary(i, BinaryOperatorKind.LessThan, h.Length(values));

        AssertAdmitted(Give(values, h.Array(3L)),
            If(low, If(high, Access(values, i))), If(h.And(low, high), Access(values, i, writes: true)));
    }

    [Theory]
    [InlineData(0L, false)]
    [InlineData(1L, true)]
    public void NonemptyLengthProvesTheFirstAndLastPosition(long index, bool fromEnd)
    {
        var values = Local(h.Sequence());
        var position = h.Literal(index);
        AssertAdmitted(If(h.Binary(h.Length(values), BinaryOperatorKind.GreaterThan, h.Literal(0L)),
            Access(values, fromEnd ? h.Back(position) : position)));
    }

    [Fact]
    public void AMirroredComparisonOfTheLengthProvesTwoZeroBasedReads()
    {
        var values = Local(h.Sequence());
        var enough = h.Binary(h.Literal(2L), BinaryOperatorKind.LessThanOrEqual, h.Length(values));

        AssertAdmitted(If(enough, Access(values, h.Literal(0L)), Access(values, h.Literal(1L))));
    }

    [Fact]
    public void GreaterLengthProvesAllOffsetsInAFromEndInterval()
    {
        var values = Local(h.Sequence());
        var offset = Local(h.Int, "offset");
        var between = h.And(h.Binary(offset, BinaryOperatorKind.GreaterThanOrEqual, h.Literal(1L)),
            h.Binary(offset, BinaryOperatorKind.LessThanOrEqual, h.Literal(2L)));
        AssertAdmitted(If(h.And(between, h.Binary(h.Length(values), BinaryOperatorKind.GreaterThanOrEqual, h.Literal(2L))),
            Access(values, h.Back(offset))));
    }

    [Theory]
    [InlineData(nameof(BinaryOperatorKind.Equal), false, 0L, 0L, false, null)]
    [InlineData(nameof(BinaryOperatorKind.Equal), false, 0L, 0L, true, null)]
    [InlineData(nameof(BinaryOperatorKind.Equal), true, 0L, 0L, false, null)]
    [InlineData(nameof(BinaryOperatorKind.LessThan), false, 2L, 1L, false, null)]
    [InlineData(nameof(BinaryOperatorKind.Equal), false, 0L, 1L, false, "MIST0275")]
    [InlineData(nameof(BinaryOperatorKind.Equal), false, 1L, 0L, false, "MIST0275")]
    public void OnlyThePositionsExcludedByTheEarlyReturnNeedNoProof(
        string operatorName, bool mirrored, long limit, long index, bool otherwise, string? expected)
    {
        var values = Local(h.Sequence());
        var length = h.Length(values);
        var bound = h.Literal(limit);
        var comparison = Enum.Parse<BinaryOperatorKind>(operatorName);
        var guard = mirrored ? h.Binary(bound, comparison, length) : h.Binary(length, comparison, bound);
        var read = Access(values, h.Literal(index));
        var branch = new IfStatement(guard, HandBuiltModel.Block(new ReturnStatement(null, null)),
            otherwise ? HandBuiltModel.Block(read) : null);
        var body = otherwise ? HandBuiltModel.Block(branch) : HandBuiltModel.Block(branch, read);

        Assert.Equal(expected, h.Built.Analyze(new RefinementAnalyzer(), body).SingleOrDefault()?.Number.Value);
    }

    [Fact]
    public void EqualBadPositionsAtDistinctSitesAreBothReported()
    {
        var values = Local(h.Sequence(length: 3L));
        var body = HandBuiltModel.Block(Access(values, h.Literal(5L, offset: 10)), Access(values, h.Literal(5L, offset: 20)));
        var findings = h.Built.Analyze(new RefinementAnalyzer(), body);

        Assert.Equal(new[] { "MIST0274", "MIST0274" }, findings.Select(finding => finding.Number.Value));
    }

    private ForStatement Loop(Expression bound, bool reversed, Func<LocalReferenceExpression, Statement> step)
    {
        var i = Local(h.Int, "i");
        var initial = h.Literal(reversed ? 2L : 0L);
        var test = h.Binary(i, reversed ? BinaryOperatorKind.GreaterThanOrEqual : BinaryOperatorKind.LessThan, bound);
        var advance = h.Binary(i, reversed ? BinaryOperatorKind.Subtract : BinaryOperatorKind.Add, h.Literal(1L), h.Int);
        return new ForStatement(Give(i, initial), test, Assign(i, advance), HandBuiltModel.Block(step(i)));
    }

    private Statement Access(Expression sequence, Expression index, bool writes = false)
    {
        var at = h.At(sequence, index);
        return Evaluate(writes ? Assign(at, h.Literal(1L)) : at);
    }

    private void AssertAdmitted(params Statement[] statements)
    {
        Assert.Empty(h.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(statements)));
    }
}