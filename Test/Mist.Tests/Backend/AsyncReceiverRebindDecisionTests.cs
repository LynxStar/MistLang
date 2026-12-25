using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class AsyncReceiverRebindDecisionTests
{
    private readonly LifetimeFragments f = new();
    private readonly StructType meter = HandBuiltModel.Struct("Meter");
    private readonly Field count;
    private readonly LocalVariable own;
    private readonly LocalVariable alias;
    private readonly LocalVariable second;

    public AsyncReceiverRebindDecisionTests()
    {
        count = new Field("Count", f.Int32, default, default) { DeclaringType = meter };
        meter.FieldsList.Add(count);
        own = f.Local("n", f.Int32);
        alias = new LocalVariable("r", f.Int32) { IsRef = true };
        second = new LocalVariable("q", f.Int32) { IsRef = true };
    }

    [Theory]
    [InlineData("rebind, write", true)]
    [InlineData("write, rebind", false)]
    [InlineData("rebind, read", false)]
    [InlineData("rebind, rebind away, write", false)]
    [InlineData("loop: write, rebind", true)]
    [InlineData("loop: declare, write, rebind", false)]
    [InlineData("branch rebinds, write", true)]
    [InlineData("one branch rebinds, the other rebinds away, write", true)]
    [InlineData("rebind, chain, write second", true)]
    [InlineData("loop: write second, chain, rebind", true)]
    [InlineData("rebind, declare from it, write that", true)]
    public void ARebindReachesTheReceiverOnlyForTheWritesThatFollowIt(string shape, bool writes)
    {
        var toReceiver = Rebind(alias, Ref(count));
        var away = Rebind(alias, Ref(own));
        var chain = Rebind(second, Ref(alias));
        Statement[] rest = shape switch
        {
            "rebind, write" => [toReceiver, Write(alias)],
            "write, rebind" => [Write(alias), toReceiver],
            "rebind, read" => [toReceiver, Declare(f.Local("v", f.Int32), Ref(alias))],
            "rebind, rebind away, write" => [toReceiver, away, Write(alias)],
            "loop: write, rebind" => [f.While(HandBuiltModel.Block(Write(alias), toReceiver))],
            "loop: declare, write, rebind" => [f.While(HandBuiltModel.Block(Declare(second, Ref(own)), Write(second), Rebind(second, Ref(count))))],
            "branch rebinds, write" => [f.If(HandBuiltModel.Block(toReceiver)), Write(alias)],
            "one branch rebinds, the other rebinds away, write" => [f.If(HandBuiltModel.Block(toReceiver), HandBuiltModel.Block(away)), Write(alias)],
            "rebind, chain, write second" => [Declare(second, Ref(own)), toReceiver, chain, Write(second)],
            "loop: write second, chain, rebind" => [Declare(second, Ref(own)), f.While(HandBuiltModel.Block(Write(second), chain, toReceiver))],
            _ => [toReceiver, Declare(second, Ref(alias)), Write(second)],
        };

        var body = HandBuiltModel.Block([Declare(own, Number()), Declare(alias, Ref(own)), .. rest]);

        Assert.Equal(writes, AsyncReceiverWrites.Of(meter, default, body));
        Assert.False(AsyncReceiverWrites.Of(meter, default, body, followsRebinds: false));
    }

    [Theory]
    [InlineData("class", false)]
    [InlineData("class through another parameter", false)]
    [InlineData("abstract", true)]
    [InlineData("none", true)]
    public void ARebindOntoAFieldOfAHeldObjectIsNoWriteOfTheReceiver(string bound, bool writes)
    {
        var holder = new TypeParameter("T", 0, meter.Scope, meter);
        var outer = new TypeParameter("U", 1, meter.Scope, meter);
        outer.ConstraintsList.Add(new TypeConstraint(f.Box));
        if(bound != "none")
        {
            holder.ConstraintsList.Add(new TypeConstraint(bound switch
            {
                "class" => f.Box,
                "abstract" => new AbstractType("IHeld", "Probe", new Scope(null), null, null),
                _ => outer,
            }));
        }

        var held = new Field("Held", holder, default, default) { DeclaringType = meter };
        var part = new Field("Part", f.Int32, default, default) { DeclaringType = f.Box };
        var source = new MemberAccessExpression(HandBuiltModel.Node(), Ref(held), "Part", f.Int32, member: new FieldResult(part, f.Box, []));
        var body = HandBuiltModel.Block(Declare(own, Number()), Declare(alias, Ref(own)), Rebind(alias, source), Write(alias));

        Assert.Equal(writes, AsyncReceiverWrites.Of(meter, default, body));
    }

    private static RefRebindStatement Rebind(LocalVariable local, Expression source)
    {
        return new RefRebindStatement(HandBuiltModel.Node(), Ref(local), source);
    }

    private ExpressionStatement Write(LocalVariable local)
    {
        return Run(Assign(local, Number()));
    }

    private Expression Number()
    {
        return HandBuiltModel.Literal(f.Int32, 5L);
    }
}