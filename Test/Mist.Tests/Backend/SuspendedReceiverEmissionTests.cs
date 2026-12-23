using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class SuspendedReceiverEmissionTests
{
    private readonly LifetimeFragments f = new();
    private readonly IMistType ticket = LendingConventionTests.Type("linear struct");

    [Theory]
    [InlineData(false, "return MistOwnership.Lent(ref held, new Ticket(), ref owed).Add(1);")]
    [InlineData(true, "_ = MistOwnership.Taken(held = new Ticket(), ref owed);\nint __e1 = await pending;\nreturn held.Add(__e1);")]
    public void AHeldTemporaryIsReachedInItsStorageAfterTheArgumentAwaits(bool awaits, string expected)
    {
        Assert.Equal(expected, EmitHeld(receiver => Add(receiver, awaits)));
    }

    [Fact]
    public void ACallNestedInAnotherRunsAheadWithoutALocalFunction()
    {
        var emitted = EmitHeld(receiver => new BinaryExpression(HandBuiltModel.Node(), f.Call(f.Risky), BinaryOperatorKind.Add, Add(receiver, awaits: true), f.Int32));

        Assert.Equal("int __e1 = Sink.Risky();\n_ = MistOwnership.Taken(held = new Ticket(), ref owed);\nint __e2 = await pending;\nreturn __e1 + held.Add(__e2);", emitted);
    }

    [Fact]
    public void AnInitializerEntryTakesItsReceiverAfterTheConstruction()
    {
        var emitted = EmitHeld(receiver => new NewExpression(HandBuiltModel.Node(), f.Box, [], null,
            [new ObjectInitializerAssignment(HandBuiltModel.Node(), "Count", Add(receiver, awaits: true), f.Int32)], []));

        Assert.Matches(@"(?s)^Box (\w+) = new Box\(\);.*held = new Ticket\(\).*await pending;.*\1\.Count = held\.Add\(\w+\);.*return \1;$", emitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASelectionBetweenLocalsIsMadeBeforeTheAwaitAndReachedAfterIt(bool coalesced)
    {
        var node = HandBuiltModel.Node();
        var second = Ref(f.Local("b", ticket));
        Expression selection = coalesced
            ? new CoalesceExpression(node, Ref(f.Local("a", f.Optional(ticket))), second, ticket)
            : new SwitchExpression(node, f.Condition(),
            [
                new SwitchArm(node, new ComparisonPattern(node, f.Boolean, ComparisonKind.Equal, HandBuiltModel.Literal(f.Boolean, true)), null, Ref(f.Local("a", ticket))),
                new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, second),
            ], ticket);

        var emitted = Emit(Add(selection, awaits: true));

        Assert.Matches(@"(?s)^int (\w+) = 0;.*\1 = 1;.*int (\w+) = await pending;\s*return \(\(\1 == 0 \? ref .*\ba\b.* : ref b\)\)\.Add\(\2\);$", emitted);
    }

    private InvocationExpression Add(Expression receiver, bool awaits)
    {
        var add = new Method("Add", f.Int32, [new Parameter("n", f.Int32)], default) { DeclaringType = (MemberType)ticket };
        Expression argument = awaits ? Drop(f.Local("pending", f.ValueTaskOf(f.Int32))) : HandBuiltModel.Literal(f.Int32, 1L);
        return new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), receiver, add.Name, f.Int32), [argument], f.Int32, add, [f.Int32]);
    }

    private string EmitHeld(Func<Expression, Expression> use)
    {
        var receiver = Made((MemberType)ticket);
        using var lifetime = LifetimeLowering.Enter(LifetimePlan.Empty);
        LifetimeLowering.AdoptLent(receiver, "held", "owed");
        return Emit(use(receiver));
    }

    private static string Emit(Expression expression)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitSequenced(expression, "return ", writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString().ReplaceLineEndings("\n").Trim();
    }
}