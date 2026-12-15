using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.SignatureFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class SignaturePassLevelTests
{
    private readonly SignatureFragments s = new();
    private readonly UsesFragments u;

    public SignaturePassLevelTests()
    {
        u = s.U;
    }

    [Theory]
    [InlineData("nothing", ThisTier.ReadonlyRef)]
    [InlineData("read", ThisTier.ReadonlyRef)]
    [InlineData("lend", ThisTier.Frozen)]
    [InlineData("write", ThisTier.Borrowed)]
    [InlineData("move", ThisTier.Owned)]
    public void AMethodsLevelIsTheLeastThatEveryUseOfThisInItsBodyNeedsAndNeverLessThanReadonlyRef(string use, ThisTier expected)
    {
        var method = s.On("M", Reads(u.V), use switch
        {
            "read" => Reads(u.Label),
            "lend" => Calls(s.Look, null, OwnedSlotFragments.Access(s.This, u.Inner)),
            "write" => s.Writes(u.V),
            "move" => Calls(s.Sink, null, s.This),
            _ => Run(Literal(u.F.Int32, 1L)),
        });

        Assert.Equal(expected, s.Solve().Signatures.Of(method).Level);
    }

    [Fact]
    public void ACallOnThisCountsAtTheCalledMembersLevelAndThePassRepeatsUntilNoSignatureChanges()
    {
        var calls = Block();
        var outer = s.Method(u.Gauge, "Outer", u.F.Int32, calls);
        var inner = s.On("Inner", s.Writes(u.V));
        calls.Statements = [Calls(inner, s.This)];

        var pass = s.Solve();

        Assert.Equal((ThisTier.Borrowed, ThisTier.Borrowed), (pass.Signatures.Of(outer).Level, pass.Signatures.Of(inner).Level));
        Assert.Equal(3, pass.Rising);
    }

    [Theory]
    [InlineData(false, ThisTier.ReadonlyRef)]
    [InlineData(true, ThisTier.Borrowed)]
    public void MembersThatCallEachOtherAcrossTwoTypesSettleAtTheLeastLevelThatWorks(bool writes, ThisTier expected)
    {
        var left = s.Owned("Left");
        var right = s.Owned("Right");
        var other = OwnedSlotFragments.Hold(left, "Other", right);
        var back = OwnedSlotFragments.Hold(right, "Back", left);
        var count = OwnedSlotFragments.Hold(right, "N", u.F.Int32);
        var calls = Block();
        var ping = s.Method(left, "Ping", u.F.Int32, calls);
        Statement[] counted = writes ? [s.Writes(count)] : [];
        var pong = s.Method(right, "Pong", u.F.Int32, Block([Calls(ping, OwnedSlotFragments.Access(new ThisExpression(Node(), right), back)), .. counted]));
        calls.Statements = [Calls(pong, OwnedSlotFragments.Access(new ThisExpression(Node(), left), other))];

        var signatures = s.Solve().Signatures;

        Assert.Equal((expected, expected), (signatures.Of(ping).Level, signatures.Of(pong).Level));
    }

    [Theory]
    [InlineData(true, ThisTier.Borrowed)]
    [InlineData(false, ThisTier.None)]
    public void ADeclaredDropOfAnOwnedTypeNeedsAtLeastBorrowedWhateverItsBodyUses(bool owned, ThisTier expected)
    {
        var latch = owned ? s.Owned("Latch") : s.Typed(OwnedSlotFragments.Class("Latch", default));
        var count = OwnedSlotFragments.Hold(latch, "N", u.F.Int32);
        var drop = s.Method(latch, "Drop", u.F.Int32, Block(Reads(count)));
        var other = s.Method(latch, "Peek", u.F.Int32, Block(Reads(count)));

        var signatures = s.Solve().Signatures;

        Assert.Equal(expected, signatures.Of(drop).Level);
        Assert.Equal(owned ? ThisTier.ReadonlyRef : ThisTier.None, signatures.Of(other).Level);
    }

    [Fact]
    public void ALevelADeclarationWritesIsNeverInferredOver()
    {
        var method = s.On("Written", s.Writes(u.V));
        method.DeclaredThisTier = ThisTier.Frozen;

        Assert.Equal(ThisTier.Frozen, s.Solve().Signatures.Of(method).Level);
    }

    [Fact]
    public void AMemberOfAnOrdinaryTypeAndAStaticMemberHaveNoLevelAndCarryTheReadonlyPromiseTheyKeep()
    {
        var ordinary = s.Method(u.F.Counter, "Tick", u.F.Int32, Block(s.Writes(u.F.Count)));
        var unbound = s.Static("Free", Block());
        s.Promises(unbound, new Promise(true, false, false));

        var signatures = s.Solve().Signatures;

        Assert.Equal((ThisTier.None, false), (signatures.Of(ordinary).Level, signatures.Of(ordinary).Readonly));
        Assert.Equal((ThisTier.None, true), (signatures.Of(unbound).Level, signatures.Of(unbound).Readonly));
    }

    [Theory]
    [InlineData("reads", true, false, ThisTier.ReadonlyRef)]
    [InlineData("lends", true, false, ThisTier.Borrowed)]
    [InlineData("reads", false, false, ThisTier.Borrowed)]
    [InlineData("lends", false, true, ThisTier.ReadonlyRef)]
    public void AGetterNeedsReadonlyRefWhereItKeepsAReadonlyPromiseItsBodyStaysWithinAndBorrowedOtherwise(string body, bool inferred, bool written, ThisTier expected)
    {
        var uses = body == "reads" ? Reads(u.V) : Calls(s.Look, null, OwnedSlotFragments.Access(s.This, u.Inner));
        var property = s.Property(u.Gauge, "Twice", Block(uses), modifiers: new MemberModifiers { IsReadonly = written });
        s.Promises(property.Getter!, new Promise(inferred, false, false));

        var signature = s.Solve().Signatures.OfGetter(property);

        Assert.Equal((expected, inferred || written), (signature.Level, signature.Readonly));
    }

    [Fact]
    public void AReadonlyPromiseWrittenOnAGetterItselfCountsAsOneWrittenOnItsProperty()
    {
        var getter = new PropertyAccessor
        {
            Body = Block(Calls(s.Look, null, OwnedSlotFragments.Access(s.This, u.Inner))),
            OwnModifiers = new MemberModifiers { IsReadonly = true },
        };
        var property = s.Property(u.Gauge, "Peek", getter);

        var signature = s.Solve().Signatures.OfGetter(property);

        Assert.Equal((ThisTier.ReadonlyRef, true), (signature.Level, signature.Readonly));
    }

    [Fact]
    public void AnExtensionMethodFollowsTheMethodRuleAndAnExtensionPropertysGetterTheGetterRuleOnTheReceiverOfTheirBlock()
    {
        var block = Extension(u.Gauge, out var self);
        Method extending(string name, params Statement[] body)
        {
            return s.Bodied(new Method(name, u.F.Int32, [], default) { DeclaringBlock = block, Body = Block(body) });
        }

        var lends = Block(Calls(s.Look, null, OwnedSlotFragments.Access(UsesFragments.Ref(self), u.Inner)));
        var writes = extending("Reset", Run(StoreFragments.Assign(OwnedSlotFragments.Access(UsesFragments.Ref(self), u.V), Literal(u.F.Int32, 1L))));
        var idle = extending("Idle");
        var promised = s.Extends(block, "Peek", u.F.Int32, lends, new MemberModifiers { IsReadonly = true });
        var unpromised = s.Extends(block, "Poke", u.F.Int32, Block(Run(OwnedSlotFragments.Access(UsesFragments.Ref(self), u.V))));

        var signatures = s.Solve().Signatures;

        Assert.Equal((ThisTier.Borrowed, ThisTier.ReadonlyRef), (signatures.Of(writes).Level, signatures.Of(idle).Level));
        Assert.Equal((ThisTier.ReadonlyRef, ThisTier.Borrowed), (signatures.OfGetter(promised).Level, signatures.OfGetter(unpromised).Level));
    }

    [Fact]
    public void AnIndexersGetterAndSetterEachHaveASignatureAndEndTheOwnedParameterTheirBodiesNeverName()
    {
        var latch = s.Owned("Latch");
        _ = s.Method(latch, "Drop", u.F.Int32, Block(Calls(s.Fetch)));
        var indexer = s.Indexer(u.Gauge, u.F.Int32, Block(Reads(u.V)), Block(), UsesFragments.Taking("owned", latch));
        s.Promises(indexer.Getter!, new Promise(true, false, false));
        var dropped = new ContextRead(s.N.Conn, Holder.Frozen);

        var signatures = s.Solve().Signatures;

        Assert.Equal((ThisTier.ReadonlyRef, ThisTier.Borrowed), (signatures.OfGetter(indexer).Level, signatures.OfSetter(indexer).Level));
        Assert.Equal((dropped, dropped), (Assert.Single(signatures.OfGetter(indexer).Reads), Assert.Single(signatures.OfSetter(indexer).Reads)));
    }

    [Fact]
    public void AnAutoGetterNeedsReadonlyRefASetterBorrowedAndAnExpressionBodiedGetterFollowsTheGetterRule()
    {
        var auto = s.Property(u.Gauge, "Kept", getter: null, setter: "auto");
        var computed = s.Property(u.Gauge, "Rate", OwnedSlotFragments.Access(s.This, u.V), Block());
        s.Promises(computed.Getter!, new Promise(true, false, false));

        var signatures = s.Solve().Signatures;

        Assert.Equal((ThisTier.ReadonlyRef, ThisTier.Borrowed), (signatures.OfGetter(auto).Level, signatures.OfSetter(auto).Level));
        Assert.Equal((ThisTier.ReadonlyRef, ThisTier.Borrowed), (signatures.OfGetter(computed).Level, signatures.OfSetter(computed).Level));
    }

    [Theory]
    [InlineData("abstract", null, false, ThisTier.Borrowed)]
    [InlineData("abstract", null, true, ThisTier.ReadonlyRef)]
    [InlineData("abstract", ThisTier.Frozen, false, ThisTier.Frozen)]
    [InlineData("intrinsic", null, false, ThisTier.Borrowed)]
    [InlineData("projected", null, true, ThisTier.None)]
    [InlineData("of a projected type", null, true, ThisTier.None)]
    [InlineData("static", null, true, ThisTier.None)]
    [InlineData("ordinary", null, true, ThisTier.None)]
    public void AMemberWithNoBodyHasTheLevelItsDeclarationWritesAndADotNetMemberHasNone(string kind, ThisTier? written, bool promised, ThisTier expected)
    {
        MemberType owner = kind switch
        {
            "abstract" or "static" => s.Typed(new AbstractType("IShape", "Probe", new Scope(null), null, null)),
            "of a projected type" => s.Typed(new AbstractType("IHandle", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsClrProjected = true } }),
            "ordinary" => u.F.Counter,
            _ => u.Gauge,
        };
        var modifiers = new MemberModifiers { IsReadonly = promised, IsIntrinsic = kind == "intrinsic", IsClrProjected = kind == "projected", IsStatic = kind == "static" };
        var method = s.Method(owner, "Area", u.F.Int32, null, modifiers);
        method.DeclaredThisTier = written;

        Assert.Equal(expected, s.Solve().Signatures.Of(method).Level);
    }

    [Fact]
    public void AMemberThatFillsAnAbstractMemberKeepsTheLevelItsOwnBodyNeedsAndTheAbstractMemberWhatItWrites()
    {
        var shape = s.Typed(new AbstractType("IShape", "Probe", new Scope(null), null, null));
        var slot = s.Method(shape, "Area", u.F.Int32, null);
        slot.DeclaredThisTier = ThisTier.ReadonlyRef;
        u.Gauge.BaseAbstractTypes.Add(shape);
        var filler = s.Method(u.Gauge, "Area", u.F.Int32, Block(s.Writes(u.V)));

        var signatures = s.Solve().Signatures;

        Assert.Equal((ThisTier.ReadonlyRef, ThisTier.Borrowed), (signatures.Of(slot).Level, signatures.Of(filler).Level));
    }

    [Theory]
    [InlineData(false, ThisTier.ReadonlyRef)]
    [InlineData(true, ThisTier.Frozen)]
    public void ALocalDeclaredFromAFieldOfThisCountsAtTheLevelItsOwnUsesNeed(bool lent, ThisTier expected)
    {
        var e = new LocalVariable("e", u.F.Engine);
        Statement[] used = lent ? [Calls(s.Look, null, UsesFragments.Ref(e))] : [];
        var method = s.On("M", [LendFragments.Declare(e, OwnedSlotFragments.Access(s.This, u.Inner)), .. used]);

        Assert.Equal(expected, s.Solve().Signatures.Of(method).Level);
    }

    [Fact]
    public void ThisAtAPositionTheBinderMarkedForACloneCountsAtTheLevelOfCloneAndNotAsTheMove()
    {
        u.Gauge.DerivedClone = new Method("Clone", u.Gauge, [], default) { DeclaringType = u.Gauge, IsDerivedClone = true };
        var copied = s.On("Copied", Calls(s.Sink, null, new CloneExpression(Node(), s.This)));
        var consumed = s.On("Consumed", Calls(s.Sink, null, s.This));

        var signatures = s.Solve().Signatures;

        Assert.Equal((ThisTier.ReadonlyRef, ThisTier.Owned), (signatures.Of(copied).Level, signatures.Of(consumed).Level));
    }

    [Fact]
    public void ALambdaAndALocalFunctionHaveALevelOnlyWhereTheirOwnBodiesUseThisAndACallOfOneIsAUseOfThisAtIt()
    {
        var reading = new LambdaExpression(Node(), [], OwnedSlotFragments.Access(s.This, u.V), null, isStatic: false, u.Top);
        var idle = new LambdaExpression(Node(), [], Literal(u.F.Int32, 1L), null, isStatic: false, u.Top);
        var helper = LendFragments.Local("Helper", u.F.Int32, Block(s.Writes(u.V)), isStatic: false);
        var holds = s.On("Holds", Run(reading), Run(idle));
        var calls = s.On("Calls", helper, Calls(helper.Function));

        var signatures = s.Solve().Signatures;

        Assert.Equal((ThisTier.ReadonlyRef, ThisTier.None), (signatures.Of(reading).Level, signatures.Of(idle).Level));
        Assert.Equal((ThisTier.Borrowed, ThisTier.Borrowed), (signatures.Of(helper.Function).Level, signatures.Of(calls).Level));
        Assert.Equal(ThisTier.ReadonlyRef, signatures.Of(holds).Level);
    }

    [Fact]
    public void AnAsyncBlockHasNoLevelAndNeedsWhatItsBodyTakesOfAnEnclosingName()
    {
        var g = LendFragments.Parameter("g", u.F.Engine, LendFragments.Tier("frozen"));
        var block = new AsyncBlockExpression(Node(), Block(Calls(s.Look, null, UsesFragments.Ref(g))), u.Pending, isValueTask: false);
        _ = s.Static("Spawns", Block(Run(block)), g.Parameter!);

        var signature = s.Solve().Signatures.Of(block);

        Assert.Equal(ThisTier.None, signature.Level);
        Assert.Equal<Need>([new Need(new Place(g), Holder.Frozen, AsLeaseArgument: true)], signature.Needs);
    }
}