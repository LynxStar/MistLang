using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class OwnedSlotThisTierTests
{
    private readonly OwnedSlotFragments f = new();

    [Fact]
    public void AnImplicitCallDemandsTheCalleesTier()
    {
        var give = f.Method(f.Engine, "Give", ThisTier.Owned);
        var finish = f.Body(f.Engine, "Finish", null, Run(Call(give)));

        Assert.Equal(ThisTier.Owned, new ThisTiers().Inferred(finish));
    }

    [Theory]
    [InlineData("exchange")]
    [InlineData("assignment")]
    [InlineData("through a bare field")]
    public void WritingAnOwnedSlotBeneathThisDemandsBorrowed(string shape)
    {
        var self = This(f.Rig);
        var three = HandBuiltModel.Literal(f.Int32, 3L);
        Expression write = shape switch
        {
            "exchange" => new ReplaceExpression(HandBuiltModel.Node(), Access(Access(self, f.First), f.Rpm), three, f.Int32),
            "assignment" => Assign(Access(Access(self, f.First), f.Rpm), three),
            _ => Assign(Access(Read(f.First), f.Rpm), three),
        };

        Assert.Equal(ThisTier.Borrowed, new ThisTiers().Inferred(f.Body(f.Rig, "Tune", null, Run(write))));
    }

    [Theory]
    [InlineData("call", ThisTier.Borrowed)]
    [InlineData("owned argument", ThisTier.Borrowed)]
    [InlineData("frozen argument", ThisTier.Frozen)]
    [InlineData("copyable argument", ThisTier.None)]
    public void UsingAnOwnedPathOfThisDemandsItsTierCappedAtBorrowed(string use, ThisTier expected)
    {
        var self = This(f.Rig);
        var keep = Static("Keep", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        var look = Static("Look", f.Void, Parameter("e", f.Engine, OwnershipKind.Frozen));
        var project = Static("Project", f.Int32, Parameter("amount", f.Int32, OwnershipKind.Owned));
        Expression expression = use switch
        {
            "call" => CallOn(Access(self, f.First), f.Rev, 0, HandBuiltModel.Literal(f.Int32, 1L)),
            "owned argument" => Call(keep, Access(self, f.First)),
            "frozen argument" => Call(look, Access(self, f.First)),
            _ => Call(project, Access(Access(self, f.First), f.Rpm)),
        };

        Assert.Equal(expected, new ThisTiers().Inferred(f.Body(f.Rig, "Use", null, Run(expression))));
    }

    [Theory]
    [InlineData("lends this")]
    [InlineData("binds this")]
    [InlineData("calls a base member")]
    public void ABodyThatReachesThisWholeWritesEveryOwnedField(string shape)
    {
        var touch = Static("Touch", f.Void, Parameter("r", f.Rig, OwnershipKind.Borrowed));
        var me = Local("me", f.Rig, infers: true);
        var shed = f.Method(f.Animal, "Shed", null);
        var (reset, fields) = shape switch
        {
            "lends this" => (f.Body(f.Rig, "Reset", null, Run(Call(touch, This(f.Rig)))), new[] { f.First, f.Second }),
            "binds this" => (f.Body(f.Rig, "Reset", ThisTier.Borrowed, Declare(me, This(f.Rig))), [f.First, f.Second]),
            _ => (f.Body(f.Dog, "Reset", ThisTier.Borrowed, Run(Call(shed))), [f.Age, f.Legs]),
        };

        var uses = new ThisTiers().FieldUses(reset);

        Assert.All(fields, field => Assert.True(uses[field].HasFlag(FieldUse.Writes), field.Name));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(ThisTier.ReadonlyRef)]
    public void ABodyBelowBorrowedThatCallsABaseMemberWritesNoField(ThisTier? tier)
    {
        var shed = f.Method(f.Animal, "Shed", null);

        var uses = new ThisTiers().FieldUses(f.Body(f.Dog, "Reset", tier, Run(Call(shed))));

        Assert.NotEmpty(uses);
        Assert.All(uses.Values, use => Assert.Equal(FieldUse.Reads, use));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(ThisTier.Frozen)]
    public void ABodyBelowBorrowedThatBindsThisStillWritesEveryOwnedField(ThisTier? tier)
    {
        var me = Local("me", f.Rig, infers: true);

        var uses = new ThisTiers().FieldUses(f.Body(f.Rig, "Reset", tier, Declare(me, This(f.Rig))));

        Assert.All([f.First, f.Second], field => Assert.True(uses[field].HasFlag(FieldUse.Writes), field.Name));
    }

    [Theory]
    [InlineData("this.First", ThisTier.Borrowed)]
    [InlineData("a local bound to this", ThisTier.Borrowed)]
    [InlineData("this.First, readonly", ThisTier.None)]
    public void ARefLocalBoundToAnOwnedFieldOfThisDemandsBorrowed(string bound, ThisTier expected)
    {
        var t = Local("t", f.Rig, infers: true);
        var e = new LocalVariable("e", f.Engine) { IsRef = true, IsReadonly = bound.EndsWith("readonly", StringComparison.Ordinal) };
        var path = bound == "a local bound to this" ? Access(Ref(t), f.First) : Access(This(f.Rig), f.First);
        var replace = bound == "a local bound to this"
            ? f.Body(f.Rig, "Replace", null, Declare(t, This(f.Rig)), Declare(e, path), Run(Assign(Ref(e), New(f.Engine))))
            : f.Body(f.Rig, "Replace", null, Declare(e, path), Run(Assign(Ref(e), New(f.Engine))));
        var tiers = new ThisTiers();

        Assert.Equal(expected, tiers.Inferred(replace));
        Assert.Equal(expected == ThisTier.Borrowed, tiers.FieldUses(replace)[f.First].HasFlag(FieldUse.Writes));
    }

    [Fact]
    public void ABodyThatOnlyLendsThisFrozenWritesNoField()
    {
        var look = Static("Look", f.Void, Parameter("r", f.Rig, OwnershipKind.Frozen));

        Assert.Empty(new ThisTiers().FieldUses(f.Body(f.Rig, "Peek", null, Run(Call(look, This(f.Rig))))));
    }

    [Fact]
    public void AnArgumentTheBinderClonedDemandsNothingOfThis()
    {
        var keep = Static("Keep", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        var first = Access(This(f.Rig), f.First);
        var copy = f.Body(f.Rig, "Copy", null, Run(Call(keep, new CloneExpression(first.Node, first))));

        Assert.Equal(ThisTier.None, new ThisTiers().Inferred(copy));
    }

    [Theory]
    [InlineData("receiver of a borrowed member", true)]
    [InlineData("borrowed argument", true)]
    [InlineData("owned argument", true)]
    [InlineData("frozen argument", false)]
    public void LendingAnOwnedPathOfThisAtBorrowedOrAboveWritesItsField(string use, bool writes)
    {
        var tune = Static("Tune", f.Void, Parameter("e", f.Engine, OwnershipKind.Borrowed));
        var keep = Static("Keep", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        var look = Static("Look", f.Void, Parameter("e", f.Engine, OwnershipKind.Frozen));
        var first = Access(This(f.Rig), f.First);
        Expression expression = use switch
        {
            "receiver of a borrowed member" => CallOn(first, f.Rev),
            "borrowed argument" => Call(tune, first),
            "owned argument" => Call(keep, first),
            _ => Call(look, first),
        };

        var uses = new ThisTiers().FieldUses(f.Body(f.Rig, "Use", null, Run(expression)));

        Assert.Equal(writes, uses[f.First].HasFlag(FieldUse.Writes));
    }

    [Fact]
    public void LendingANestedOwnedPathWritesTheFieldOfThisItStartsAt()
    {
        var yard = Class("Yard", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        var rigs = Hold(yard, "Rigs", f.Rig);
        var tune = Static("Tune", f.Void, Parameter("e", f.Engine, OwnershipKind.Borrowed));
        var use = f.Body(yard, "Use", null, Run(Call(tune, Access(Access(This(yard), rigs), f.First))));

        Assert.True(new ThisTiers().FieldUses(use)[rigs].HasFlag(FieldUse.Writes));
    }
}