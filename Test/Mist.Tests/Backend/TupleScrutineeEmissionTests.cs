using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class TupleScrutineeEmissionTests
{
    private readonly HandBuiltModel model = new();
    private readonly IMistType integer;
    private readonly LocalVariable b;

    public TupleScrutineeEmissionTests()
    {
        BodyEmitter.ResetTemporaries();
        integer = model.Type("Int32");
        b = new LocalVariable("b", integer);
    }

    [Fact]
    public void ALocalALaterElementWritesIsTestedOnACopy()
    {
        Assert.Equal("((b is var __e1 ? __e1 : default!), Set(ref b)) switch { (1, 1) => 5, var _ => 6 }", Text(Choice(Read(b), Set(b))));
        Assert.Equal("((b is var __e2 ? __e2 : default!), Set(ref b)) is (1, 1)", Text(Test(Read(b), Set(b))));
    }

    [Fact]
    public void ALocalALaterElementOnlyReadsIsTestedInPlace()
    {
        Assert.Equal("(b, b) switch { (1, 1) => 5, var _ => 6 }", Text(Choice(Read(b), Read(b))));
        Assert.Equal("(Set(ref b), b) is (1, 1)", Text(Test(Set(b), Read(b))));
    }

    [Theory]
    [InlineData("getter", true, "((p is var __e1 ? __e1 : default!), p.Grow) is (var _, 1)")]
    [InlineData("indexer", true, "((p is var __e1 ? __e1 : default!), p[0]) is (var _, 1)")]
    [InlineData("pattern", true, "((p is var __e1 ? __e1 : default!), p is { Grow: 1 }) is (var _, true)")]
    [InlineData("getter", false, "(p, p.Grow) is (var _, 1)")]
    [InlineData("indexer", false, "(p, p[0]) is (var _, 1)")]
    [InlineData("pattern", false, "(p, p is { Grow: 1 }) is (var _, true)")]
    public void AStructLocalAMemberReadLaterCanChangeIsTestedOnACopy(string read, bool writes, string expected)
    {
        var structure = Struct("Pt");
        var field = new Field("k", integer, default, new MemberModifiers()) { DeclaringType = structure };
        var place = new FieldReferenceExpression(Node(), field);
        Expression value = writes ? new AssignmentExpression(Node(), place, Literal(integer, 9), integer) : place;
        var getter = new PropertyAccessor { Body = Block(new ReturnStatement(value, integer)) };
        var grow = new Property("Grow", integer, new MemberModifiers()) { DeclaringType = structure, Getter = getter };
        var indexer = new Indexer(integer, [new Parameter("i", integer)], new MemberModifiers()) { DeclaringType = structure, Getter = getter };
        var found = new PropertyResult(grow, structure, []);
        var p = new LocalVariable("p", structure);
        Expression later = read switch
        {
            "getter" => new MemberAccessExpression(Node(), Read(p), "Grow", integer, member: found),
            "indexer" => new IndexExpression(Node(), Read(p), Literal(integer, 0), integer) { Indexer = indexer },
            _ => new IsPatternExpression(Node(), Read(p), new PropertyPattern(Node(), structure, [new PropertySubpattern(Node(), "Grow", One(), integer, found)]), model.Type("Boolean")),
        };
        var pair = new TupleLiteralExpression(Node(), [Read(p), later], [], new TupleType([structure, later.Type]));
        Pattern second = read == "pattern" ? new ComparisonPattern(Node(), later.Type, ComparisonKind.Equal, Literal(later.Type, true)) : One();
        var pattern = new TuplePattern(Node(), [new CatchAllPattern(Node(), structure, null), second], pair.Type, null, null);

        Assert.Equal(expected, Text(new IsPatternExpression(Node(), pair, pattern, model.Type("Boolean"))));
    }

    [Fact]
    public void AGuardedSwitchLeavesTheCopyToCSharp()
    {
        var ready = Read(new LocalVariable("ready", model.Type("Boolean")));

        Assert.StartsWith("(b, Set(ref b)) switch { (1, 1) when ", Text(Choice(Read(b), Set(b), ready)), StringComparison.Ordinal);
    }

    [Fact]
    public void ALocationAnotherNameCanReachIsCopiedBeforeAnyCall()
    {
        var reference = new LocalVariable("place", integer) { IsRef = true };
        var other = new LocalVariable("other", integer);

        Assert.Equal("((place is var __e1 ? __e1 : default!), Set(ref other)) is (1, 1)", Text(Test(Read(reference), Set(other))));
        Assert.Equal("(b, Set(ref other)) is (1, 1)", Text(Test(Read(b), Set(other))));
    }

    [Theory]
    [InlineData(false, "o is ((int, object) and System.ValueType)")]
    [InlineData(true, "o is not ((int, object) and System.ValueType)")]
    public void AnElementLeftUnknownIsAskedOfTheObjectAndNotOfOneTupleType(bool negated, string expected)
    {
        var open = UnknownType.Instance;
        Pattern pair = new TuplePattern(
            Node(), [new TypeTestPattern(Node(), integer, null), new TypeTestPattern(Node(), open, null)], open, new TupleType([integer, open]), null);

        Assert.Equal(expected, Text(new IsPatternExpression(
            Node(), Read(new LocalVariable("o", open)), negated ? new NegatedPattern(Node(), open, pair) : pair, model.Type("Boolean"))));
    }

    private SwitchExpression Choice(Expression first, Expression second, Expression? guard = null)
    {
        var pair = Pair(first, second);
        return new SwitchExpression(Node(), pair,
            [new SwitchArm(Node(), Ones(pair), guard, Literal(integer, 5)), new SwitchArm(Node(), new CatchAllPattern(Node(), pair.Type, null), null, Literal(integer, 6))], integer);
    }

    private IsPatternExpression Test(Expression first, Expression second)
    {
        var pair = Pair(first, second);
        return new IsPatternExpression(Node(), pair, Ones(pair), model.Type("Boolean"));
    }

    private TupleLiteralExpression Pair(Expression first, Expression second)
    {
        return new TupleLiteralExpression(Node(), [first, second], [], new TupleType([integer, integer]));
    }

    private TuplePattern Ones(Expression pair)
    {
        return new TuplePattern(Node(), [One(), One()], pair.Type, null, null);
    }

    private ComparisonPattern One()
    {
        return new ComparisonPattern(Node(), integer, ComparisonKind.Equal, Literal(integer, 1));
    }

    private InvocationExpression Set(LocalVariable local)
    {
        var set = new Method("Set", integer, [new Parameter("value", integer, new ParameterModifier(false, true, default, ByRefDirection.Ref))],
            new MemberModifiers { IsStatic = true })
        { DeclaringType = Class("Program") };
        return new InvocationExpression(Node(), new MethodReferenceExpression(Node(), set), [Read(local)], integer, set, [integer]);
    }

    private static LocalReferenceExpression Read(LocalVariable local)
    {
        return new LocalReferenceExpression(Node(), local);
    }

    private static string Text(Expression expression)
    {
        var diagnostics = new DiagnosticBag();
        var text = BodyEmitter.Render(expression, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return text;
    }
}