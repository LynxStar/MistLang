using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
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