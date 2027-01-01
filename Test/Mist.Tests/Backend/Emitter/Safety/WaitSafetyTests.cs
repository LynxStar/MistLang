using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Safety;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Safety;

[Trait("Tier", "1")]
public sealed class WaitSafetyTests
{
    private readonly ClassType box = HandBuiltModel.Class("Box");
    private readonly StructType tally = HandBuiltModel.Struct("Tally");
    private readonly StructType span = HandBuiltModel.Struct("Window");
    private readonly ClassType number = HandBuiltModel.Class("Int32");
    private readonly Field count;

    public WaitSafetyTests()
    {
        count = new Field("Count", tally, default, default) { DeclaringType = box };
    }

    private Held Holds(IMistType type)
    {
        return ReferenceEquals(type, span) ? Held.OnStackOnly : ReferenceEquals(type, box) ? Held.ByReference : Held.ByValue;
    }

    private WaitSafety Safety(params MethodKey[] waiting)
    {
        return new WaitSafety(Holds, waiting.Contains);
    }

    private static LoweredLocal Local(string name, IMistType type, LoweredLocalKind kind = LoweredLocalKind.Declared)
    {
        return new LoweredLocal(name, type, kind, name);
    }

    private static LoweredBlock Block(params LoweredStatement[] steps)
    {
        var block = new LoweredBlock("block");
        block.Statements.AddRange(steps);
        return block;
    }

    private Declare Declared(LoweredLocal local)
    {
        return new Declare(local.Name, local, new Copy(local.Name, new Constant(local.Name, 0, number)));
    }

    private Suspend Wait(LoweredLocal? result = null)
    {
        return new Suspend("wait", new Copy("wait", new LocalValue("wait", Local("pending", box))), result);
    }

    private static Evaluate Use(Operand operand)
    {
        return new Evaluate("use", new Copy("use", operand));
    }

    [Fact]
    public void OnlyALocalDeclaredBeforeTheWaitAndUsedAfterItIsAliveAcrossIt()
    {
        var before = Local("before", number);
        var spent = Local("spent", number);
        var later = Local("later", number);
        var result = Local("result", number);
        var wait = Wait(result);

        var waits = Safety().Survey(Block(Declared(before), Declared(spent), Use(new LocalValue("early", spent)), wait, Declared(later),
            Use(new LocalValue("use", before)), Use(new LocalValue("use", later)), Use(new LocalValue("use", result))), []);

        var survivor = Assert.Single(waits[wait]);
        Assert.Equal(Survival.Kept, survivor.How);
        Assert.Same(before, Assert.IsType<LocalValue>(survivor.Value).Local);
    }

    [Fact]
    public void APlaceBuiltBeforeTheWaitIsSpelledAgainFromItsKeptParts()
    {
        var holder = Local("holder", box);
        var other = Local("other", box);
        var choice = Local("choice", number);
        var left = new MemberPlace("left", new LocalValue("left", holder), count, tally);
        var right = new MemberPlace("right", new LocalValue("right", other), count, tally);
        var chosen = new ChosenPlace("chosen", new LocalValue("chosen", choice), [left, right], tally);
        var wait = Wait();

        var waits = Safety().Survey(Block(wait, Use(chosen)), [holder, other, choice]);

        Assert.Equal([Survival.Respelled, Survival.Kept, Survival.Respelled, Survival.Kept, Survival.Respelled, Survival.Kept],
            waits[wait].Select(survivor => survivor.How));
        Assert.Same(chosen, waits[wait][0].Value);
        Assert.Equal([choice, holder, other], waits[wait].Where(survivor => survivor.How == Survival.Kept).Select(survivor => ((LocalValue)survivor.Value).Local));
    }

    [Fact]
    public void CleanupAndTheNextTurnOfALoopBothComeAfterAWaitInside()
    {
        var held = Local("held", box);
        var counter = Local("counter", number);
        var inCleanup = Wait();
        var inLoop = Wait();

        var waits = Safety().Survey(Block(
            new OnExit("held", Block(inCleanup), Block(Use(new LocalValue("release", held)))),
            new Loop("loop", Block(Use(new LocalValue("test", counter)), inLoop))), [held, counter]);

        Assert.Same(held, Assert.IsType<LocalValue>(waits[inCleanup].First().Value).Local);
        Assert.Same(counter, Assert.IsType<LocalValue>(Assert.Single(waits[inLoop]).Value).Local);
    }

    [Fact]
    public void AFunctionIsJudgedOverItsOwnParametersAndWhatItCaptures()
    {
        var captured = Local("captured", number);
        var parameter = Local("parameter", number, LoweredLocalKind.Parameter);
        var outside = Local("outside", number);
        var wait = Wait();
        var body = Block(wait, Use(new LocalValue("use", captured)), Use(new LocalValue("use", parameter)));
        var function = new LoweredFunction("function", [parameter], body, number, [captured]);

        var waits = Safety().Survey(Block(new Declare("make", Local("f", box), new MakeFunction("make", function, box)), Use(new LocalValue("use", outside))), [captured, outside]);

        Assert.Equal([captured, parameter], waits[wait].Select(survivor => ((LocalValue)survivor.Value).Local));
    }

    [Fact]
    public void AStackOnlyValueAliveAcrossAWaitIsRefusedByName()
    {
        var window = Local("window", span);

        var alive = Assert.Throws<UnsupportedConstructException>(() => Safety().Survey(Block(Wait(), Use(new LocalValue("use", window))), [window]));
        var spent = Safety().Survey(Block(Use(new LocalValue("use", window)), Wait()), [window]);

        Assert.Contains("stack-only value alive across a wait (window)", alive.Message);
        Assert.Empty(Assert.Single(spent).Value);
    }

    [Fact]
    public void AStructReceiverIsRefusedOnlyInAMemberThatWaitsAndUsesIt()
    {
        var self = Local("this", tally, LoweredLocalKind.Self);
        var method = MethodKey.Plain(new Method("Add", number, [], default) { DeclaringType = tally });
        var writes = new LoweredBody("writes", [], self, Block(new Store("write", new MemberPlace("write", new LocalPlace("write", self), count, number), new Constant("write", 1, number))), new BodyReferences([], [], []));
        var silent = new LoweredBody("silent", [], self, Block(Wait()), new BodyReferences([], [], []));

        var refused = Assert.Throws<UnsupportedConstructException>(() => Safety(method).Admit(method, writes));
        Safety().Admit(method, writes);
        Safety(method).Admit(method, silent);

        Assert.Contains("struct's own storage used by its member that waits (Add)", refused.Message);
    }

    [Fact]
    public void AWaitIsRefusedWhereNoMemberCanHostItAndAPlaceIsNotLentToAMemberThatWaits()
    {
        var owner = HandBuiltModel.Class("Owner");
        var constructor = new MethodKey(new Constructor("Owner", owner, [], default) { DeclaringType = owner }, owner, []);
        var callee = MethodKey.Plain(new Method("Borrow", number, [], default) { DeclaringType = owner });
        var empty = new LoweredBody("empty", [], null, Block(), new BodyReferences([], [], []));
        var lent = new LoweredArgument(new LocalPlace("lent", Local("lent", tally)), ArgumentPassing.Reference, null);
        var call = new Evaluate("call", new Call("call", callee, null, [lent], number));

        var hosted = Assert.Throws<UnsupportedConstructException>(() => Safety(constructor).Admit(constructor, empty));
        var lending = Assert.Throws<UnsupportedConstructException>(() => Safety(callee).Survey(Block(call), []));
        _ = Safety().Survey(Block(call), []);

        Assert.Contains("wait in a constructor (Owner)", hosted.Message);
        Assert.Contains("a place lent to a member that waits (Borrow)", lending.Message);
    }

    [Theory]
    [InlineData(false, "field")]
    [InlineData(true, "enum")]
    public void AnInitializerCannotHostAPromotedWait(bool variant, string kind)
    {
        object origin = variant ? new EnumMember("Count", false, null) : count;
        var initializer = new MemberBody(origin, "Initialize_Count", tally, new MemberModifiers { IsStatic = true }) { DeclaringType = box };
        var key = MethodKey.Plain(initializer);
        var body = new LoweredBody(origin, [], null, Block(), new BodyReferences([], [], []));

        var refusal = Assert.Throws<UnsupportedConstructException>(() => Safety(key).Admit(key, body));

        Assert.Contains($"{kind} initializer (Initialize_Count)", refusal.Message);
    }
}