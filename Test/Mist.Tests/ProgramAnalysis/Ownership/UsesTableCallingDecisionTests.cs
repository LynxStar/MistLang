using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTableCallingDecisionTests
{
    private static readonly MemberModifiers Clr = new() { IsClrProjected = true };

    private readonly UsesFragments u = new();

    [Theory]
    [InlineData("Owner", "the owned value 'this'")]
    [InlineData("Borrowed", "the borrowed lease 'this'")]
    [InlineData("Frozen", "the frozen lease 'this'")]
    public void ThisPassedByBareRefIsReportedAsTheReceiverAndNeverAsAnOwnedBinding(string tier, string value)
    {
        u.This = Enum.Parse<Holder>(tier);
        var self = new ThisExpression(HandBuiltModel.Node(), u.Gauge);
        var call = UsesFragments.Call(u.Static("Fill", u.F.Int32, UsesFragments.Taking("ref", u.Gauge)), null, self);
        var row = Assert.Single(u.At(call).SelectMany(made => made.Refused));

        Assert.Equal(RowReason.PassedByRef, row.Reason);
        Assert.Same(self, row.At);

        var found = ReportFragments.Single(row, u.View(call));

        Assert.Equal("MIST0623", found.Descriptor.Number.Value);
        Assert.Equal([value, "p"], ReportFragments.Args(found));
    }

    [Theory]
    [InlineData("Owner", false, "MIST0509")]
    [InlineData("Borrowed", false, "MIST0509")]
    [InlineData("Frozen", false, "MIST0623")]
    [InlineData("Owner", true, "MIST0509")]
    [InlineData("Frozen", true, "MIST0623")]
    public void AnOwningFieldOfThisNamedBareIsAnOwnedFieldWhenPassedByBareRef(string tier, bool backing, string number)
    {
        u.This = Enum.Parse<Holder>(tier);
        var core = new Property("Core", u.F.Engine, default) { DeclaringType = u.Gauge };
        Expression value = backing ? new BackingFieldReferenceExpression(HandBuiltModel.Node(), core) : new FieldReferenceExpression(HandBuiltModel.Node(), u.Inner);
        var call = UsesFragments.Call(u.Static("Fill", u.F.Int32, UsesFragments.Taking("ref", u.F.Engine)), null, value);
        var row = Assert.Single(u.At(call).SelectMany(made => made.Refused));

        Assert.Equal(RowReason.PassedByRef, row.Reason);

        var found = ReportFragments.Single(row, u.View(call));
        var name = backing ? "Core" : "Inner";
        string[] expected = number == "MIST0509" ? ["owned field", name, "p"] : [$"the owning field '{name}' reached through a frozen lease", "p"];

        Assert.Equal(number, found.Descriptor.Number.Value);
        Assert.Equal(expected, ReportFragments.Args(found));
    }

    [Fact]
    public void AMemberThatStatesNoLevelSharesItsReceiverAsTheTypeItIsDeclaredOrExtendedOn()
    {
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = u.F.Animal };
        var indexer = new Indexer(u.F.Int32, [new Parameter("i", u.F.Int32)], default) { DeclaringType = u.F.Animal };
        var extended = new Property("Weight", u.F.Int32, default) { DeclaringBlock = block };
        var method = new Method("Groom", u.F.Int32, [], default) { DeclaringBlock = block };
        var index = new IndexExpression(HandBuiltModel.Node(), UsesFragments.Ref(u.Local("d", u.F.Dog)), HandBuiltModel.Literal(u.F.Int32, 0L), u.F.Int32) { Indexer = indexer };
        var weight = new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), UsesFragments.Ref(u.Local("d", u.F.Dog)), extended, "AnimalExtensions", u.F.Int32);
        var groom = UsesFragments.Call(method, UsesFragments.Ref(u.Local("d", u.F.Dog)));

        foreach(var node in new Expression[] { index, weight, groom })
        {
            var row = Assert.Single(u.At(node).SelectMany(made => made.Refused));
            var found = ReportFragments.Single(row, u.View(node));

            Assert.Equal(RowReason.Shared, row.Reason);
            Assert.Same(u.F.Dog, row.ValueType);
            Assert.Same(u.F.Animal, row.TargetType);
            Assert.Equal("MIST0621", found.Descriptor.Number.Value);
            Assert.Equal(["'d'", "Dog", "Animal"], ReportFragments.Args(found));
        }
    }

    [Fact]
    public void ADotNetMemberCalledOnAStructFieldReadsItOnlyWhenTheMemberOrItsStructIsReadonly()
    {
        var sealedMeter = UsesFragments.Struct("Sealed", new MemberModifiers { IsReadonly = true });
        var held = OwnedSlotFragments.Hold(u.Gauge, "Fixed", sealedMeter);
        var g = u.Local("g", u.Gauge);
        Expression meter()
        {
            return OwnedSlotFragments.Access(UsesFragments.Ref(g), u.Stats);
        }

        Expression fixedMeter()
        {
            return OwnedSlotFragments.Access(UsesFragments.Ref(g), held);
        }

        string[] called(Expression receiver, MemberModifiers modifiers)
        {
            var method = new Method("Tick", u.F.Int32, [], Clr with { IsReadonly = modifiers.IsReadonly }) { DeclaringType = (MemberType)receiver.Type };

            return UsesFragments.Uses(u.At(UsesFragments.Call(method, receiver)));
        }

        string[] got(Expression receiver, MemberModifiers modifiers)
        {
            var property = new Property("Reading", u.F.Int32, Clr with { IsReadonly = modifiers.IsReadonly }) { DeclaringType = (MemberType)receiver.Type };

            return UsesFragments.Uses(u.At(UsesFragments.Get(receiver, property)));
        }

        string[] indexed(Expression receiver, MemberModifiers modifiers)
        {
            var indexer = new Indexer(u.F.Int32, [new Parameter("i", u.F.Int32)], Clr with { IsReadonly = modifiers.IsReadonly }) { DeclaringType = (MemberType)receiver.Type };

            return UsesFragments.Uses(u.At(new IndexExpression(HandBuiltModel.Node(), receiver, HandBuiltModel.Literal(u.F.Int32, 0L), u.F.Int32) { Indexer = indexer }));
        }

        var readonlyMember = new MemberModifiers { IsReadonly = true };

        Assert.Equal(["g.Stats:Write"], called(meter(), default));
        Assert.Equal(["g.Stats:Read"], called(meter(), readonlyMember));
        Assert.Equal(["g.Fixed:Read"], called(fixedMeter(), default));
        Assert.Equal(["g.Stats:Write"], got(meter(), default));
        Assert.Equal(["g.Stats:Read"], got(meter(), readonlyMember));
        Assert.Equal(["g.Fixed:Read"], got(fixedMeter(), default));
        Assert.Equal(["g.Stats:Write"], indexed(meter(), default));
        Assert.Equal(["g.Stats:Read"], indexed(meter(), readonlyMember));
        Assert.Equal(["g.Fixed:Read"], indexed(fixedMeter(), default));
    }

    [Fact]
    public void ADiscardedTaskInAForInitializerHoldsItsGrantUntilTheEnclosingBlockExits()
    {
        var g = u.Local("g", u.Gauge);
        var poll = UsesFragments.Call(u.Method(u.Gauge, "Poll", u.Pending, ThisTier.Frozen), UsesFragments.Ref(g));
        var loop = new ForStatement(LendFragments.Run(poll), null, null, HandBuiltModel.Block());
        var body = HandBuiltModel.Block(loop);

        var made = Assert.Single(u.At(poll, body));
        var use = Assert.Single(made.Uses);

        Assert.Empty(made.Refused);
        Assert.Equal((new Place(g), UseAction.Freeze), (use.Place, use.Action));
        Assert.Same(body, use.Until);
    }

    [Fact]
    public void AStructClonedIntoABorrowedConstructorParameterIsACloneCallLentToTheConstruction()
    {
        var k = u.Local("k", u.Blade);
        var lent = new CloneExpression(HandBuiltModel.Node(), UsesFragments.Ref(k));
        var constructor = new Constructor("Gauge", u.Gauge, [UsesFragments.Taking("borrowed", u.Blade)], default) { DeclaringType = u.Gauge };
        var made = UsesFragments.New(u.Gauge, constructor, [lent]);

        Assert.True(UsesTable.IsCloneCall(lent, u.View(made)));
        Assert.Equal([["k:LiveView"], ["tmp:Borrow"]], u.At(made).Select(UsesFragments.Uses));
    }
}