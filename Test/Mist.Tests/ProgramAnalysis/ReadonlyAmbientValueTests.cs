using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.HandlingFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ReadonlyAmbientValueTests
{
    private readonly HandlingFragments f = new();
    private readonly LocalVariable given;
    private readonly Method change;
    private readonly Method pass;
    private readonly Method save;
    private readonly Method fetch;
    private readonly Method show;
    private readonly Method keep;
    private readonly Constructor changing;
    private readonly ClassType guard = OwnedSlotFragments.Class("Guard", default);
    private readonly Field from;
    private readonly Field log;
    private readonly Constructor hold;

    public ReadonlyAmbientValueTests()
    {
        given = new LocalVariable("given", f.Box) { IsContextBound = true, IsClauseBound = true };
        change = Taking(f.Define(f.Host, "Change", f.Void, isStatic: true, [], _ => [Do(f.Clearing(Use(given)))]));
        pass = Taking(f.Define(f.Host, "Pass", f.Void, isStatic: true, [], _ => [Do(Calling(change))]));
        save = Taking(f.Define(f.Host, "Save", f.Void, isStatic: true, [], _ => [Set(Static(f.Saved), Use(given))]));
        fetch = Taking(f.Define(f.Host, "Fetch", f.Box, isStatic: true, [], _ => [Give(Use(given))]));
        show = Taking(f.Define(f.Host, "Look", f.Int32, isStatic: true, [], _ => [Give(Field(Use(given), f.Items))]));
        keep = Taking(f.Define(f.Holder, "Take", f.Void, isStatic: false, [], _ => [Set(Static(f.Kept), Use(given))]));
        changing = Taking(f.Building(f.Holder, [], _ => [Do(f.Clearing(Use(given)))]));
        from = OwnedSlotFragments.Hold(guard, "From", f.Box);
        log = OwnedSlotFragments.Hold(guard, "Log", f.Box);
        hold = f.Building(guard, [f.Box], p => [Set(Static(from), p[0]), Set(Static(log), New(f.Box))]);
    }

    [Theory]
    [InlineData("changed by the callee", "MIST0711")]
    [InlineData("changed by a method the callee calls", "MIST0711")]
    [InlineData("changed by a constructor", "MIST0711")]
    [InlineData("stored in a static by the callee", "MIST0711")]
    [InlineData("handed back and changed", "MIST0710")]
    [InlineData("named by a local first", "MIST0711")]
    [InlineData("offered around another block", "MIST0711")]
    public void CalleeMayNotMisuseAReadonlyValueAWithBlockOffers(string shape, string expected)
    {
        var refusal = Assert.Single(f.Refusals(f.Box, box => Offered(shape, box)));

        Assert.Equal(expected, refusal.Number.Value);
        Assert.Contains("readonly parameter 'p0'", refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("changed by the callee")]
    [InlineData("changed by a method the callee calls")]
    [InlineData("changed by a constructor")]
    [InlineData("stored in a static by the callee")]
    [InlineData("handed back and changed")]
    [InlineData("named by a local first")]
    [InlineData("offered around another block")]
    public void OrdinaryValueAWithBlockOffersMayBeMisused(string shape)
    {
        Assert.Empty(f.Refusals(f.Box, box => Offered(shape, box), isReadonly: false));
    }

    [Theory]
    [InlineData("only read by the callee")]
    [InlineData("hidden by a nearer block")]
    [InlineData("local given another value")]
    [InlineData("called after the block")]
    public void ReadonlyValueAWithBlockOffersMayBeRead(string shape)
    {
        Assert.Empty(f.Refusals(f.Box, box => Offered(shape, box)));
    }

    [Theory]
    [InlineData("field offered after the store", true)]
    [InlineData("field offered by its own method", true)]
    [InlineData("kept by its own method, then changed", true)]
    [InlineData("kept by its own method, then changed by another", true)]
    [InlineData("field offered before the store", false)]
    [InlineData("changed by another method, then kept", false)]
    [InlineData("other field offered", false)]
    public void ConstructorFollowsWhatItsWithBlocksOffer(string shape, bool refused)
    {
        var other = OwnedSlotFragments.Hold(f.Holder, "Other", f.Box);
        var clear = f.Define(f.Holder, "ClearKept", f.Void, isStatic: false, [], _ => [Do(f.Clearing(Static(f.Kept)))]);
        var offer = f.Define(f.Holder, "Offer", f.Void, isStatic: false, [], _ => [With(Static(f.Kept), Do(Calling(change)))]);

        _ = f.Building(f.Holder, [f.Box], p => shape switch
        {
            "field offered after the store" => [Set(Static(f.Kept), p[0]), With(Static(f.Kept), Do(Calling(change)))],
            "field offered by its own method" => [Set(Static(f.Kept), p[0]), Do(OnThis(offer))],
            "kept by its own method, then changed" => [With(p[0], Do(OnThis(keep))), Do(f.Clearing(Static(f.Kept)))],
            "kept by its own method, then changed by another" => [With(p[0], Do(OnThis(keep))), Do(OnThis(clear))],
            "field offered before the store" => [Set(Static(f.Kept), New(f.Box)), With(Static(f.Kept), Do(Calling(change))), Set(Static(f.Kept), p[0])],
            "changed by another method, then kept" => [Set(Static(f.Kept), New(f.Box)), Do(OnThis(clear)), With(p[0], Do(OnThis(keep)))],
            "other field offered" => [Set(Static(f.Kept), p[0]), Set(Static(other), New(f.Box)), With(Static(other), Do(Calling(change)))],
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        }, isReadonly: true);

        Assert.Equal(refused ? 1 : 0, f.Analyze().Count);
    }

    [Theory]
    [InlineData("changes what it was given", true)]
    [InlineData("changes what it was given, through a local", true)]
    [InlineData("stores what it was given", true)]
    [InlineData("changes what is its own", false)]
    [InlineData("only reads", false)]
    [InlineData("changes another value", false)]
    public void DropAtTheEndOfAWithBlockKeepsTheRule(string shape, bool refused)
    {
        _ = f.Define(guard, "Drop", f.Void, isStatic: false, [], _ => shape switch
        {
            "stores what it was given" => [Set(Static(f.Saved), Static(from))],
            "changes what is its own" => [Do(f.Clearing(Static(log)))],
            "only reads" => [Do(Calling(f.Show, Static(from)))],
            _ => [Do(f.Clearing(Static(from)))],
        });
        var held = Named("held", guard);

        var refusals = f.Refusals(f.Box, box => shape switch
        {
            "changes what it was given, through a local" => [Let(held, New(hold, box)), With(Use(held))],
            "changes another value" => [With(New(hold, New(f.Box)))],
            _ => [With(New(hold, box))],
        }, also: guard);

        Assert.Equal(refused ? ["MIST0710"] : [], refusals.Select(refusal => refusal.Number.Value));
    }

    [Fact]
    public void DropAtTheEndOfAWithBlockMayNotWriteAReadonlyValueItself()
    {
        _ = f.Define(guard, "Drop", f.Void, isStatic: false, [], _ => [Set(Static(log), New(f.Box))]);

        Assert.Equal("MIST0710", Assert.Single(f.Refusals(guard, held => [With(held)], also: guard)).Number.Value);
    }

    private Statement[] Offered(string shape, Expression box)
    {
        var second = Named("second", f.Box);

        return shape switch
        {
            "changed by the callee" => [With(box, Do(Calling(change)))],
            "changed by a method the callee calls" => [With(box, Do(Calling(pass)))],
            "changed by a constructor" => [With(box, Do(New(changing)))],
            "stored in a static by the callee" => [With(box, Do(Calling(save)))],
            "handed back and changed" => [With(box, Do(f.Clearing(Calling(fetch))))],
            "named by a local first" => [Let(second, box), With(Use(second), Do(Calling(change)))],
            "offered around another block" => [With(box, With(f.Number(1), Do(Calling(change))))],
            "only read by the callee" => [With(box, Do(Calling(show)))],
            "hidden by a nearer block" => [With(box, With(New(f.Box), Do(Calling(change))))],
            "local given another value" => [Let(second, box), Set(Use(second), New(f.Box)), With(Use(second), Do(Calling(change)))],
            "called after the block" => [With(New(f.Box), With(box, Do(Calling(show))), Do(Calling(change)))],
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
    }

    private T Taking<T>(T method)
        where T : Method
    {
        method.ContextBindingsList.Add(new ContextBinding(given.Type, given.Name));

        return method;
    }

    private static Expression OnThis(Method method)
    {
        return On(new ThisExpression(Node(), method.DeclaringType!), method);
    }

    private static Statement With(Expression value, params Statement[] body)
    {
        return new WithBlockStatement(value, Block(body));
    }
}