using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.SignatureFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

public sealed class AssembledCheckAnswersTests
{
    private readonly SignatureFragments s = new();

    [Fact]
    [Trait("Tier", "2")]
    public void ATierIsPublishedOnlyForANameThatHoldsAnOwnedValueWhateverTheWalkRecordedForIt()
    {
        var c = new CheckFragments();
        var held = new LocalVariable("held", c.U.F.Engine);
        var shared = new LocalVariable("shared", c.U.Top);
        var outer = c.Static(
            "Outer", [],
            new LocalDeclarationStatement(held, UsesFragments.New(c.U.F.Engine, null, [])),
            new LocalDeclarationStatement(shared, UsesFragments.New(c.U.Top, null, [])));

        var results = c.Results(_ => Promise.None);
        var walked = Assert.Single(results.Under(outer.Body!)).Found.Annotation.Tiers;

        Assert.Equal((Holder.Owner, Holder.Owner), (walked[held], walked[shared]));
        Assert.Equal(Holder.Owner, results.TierOf(held));
        Assert.Null(results.TierOf(shared));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(null, "Dropping", ThisTier.Borrowed, false)]
    [InlineData(ThisTier.Borrowed, "Dropping", ThisTier.Borrowed, false)]
    [InlineData(ThisTier.Frozen, "Frozen", ThisTier.Frozen, true)]
    [InlineData(ThisTier.ReadonlyRef, "ReadonlyRef", ThisTier.ReadonlyRef, true)]
    public void ADropThatWritesALevelBelowBorrowedIsCheckedAtThatLevelSoItMovesNoFieldOut(ThisTier? written, string held, ThisTier level, bool refused)
    {
        var u = s.U;
        var latch = s.Owned("Latch");
        var core = OwnedSlotFragments.Hold(latch, "Core", u.F.Engine);
        var keep = s.Static("Keep", Block(), UsesFragments.Taking("owned", u.F.Engine));
        var emptied = OwnedSlotFragments.Access(new ThisExpression(Node(), latch), core);
        var drop = s.Method(latch, "Drop", u.F.Int32, Block(Calls(keep, null, emptied)));
        drop.DeclaredThisTier = written;

        var signatures = s.Solve().Signatures;
        var body = SignaturePass.BodyOf(drop, null, signatures.Of(drop));
        var found = BodyCheck.Check(new FlowGraphs(), body, signatures, s.Clones());

        Assert.Equal((System.Enum.Parse<Holder>(held), level), (body.This, signatures.Of(drop).Level));

        if(!refused)
        {
            Assert.Empty(found.Uses);
            return;
        }

        var moved = Assert.Single(found.Uses).Refusal;

        Assert.Equal((UseAction.Move, body.This, emptied), (moved.Use.Action, moved.Holder, moved.Use.At));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ADefaultEntrysValueNamesTheFieldTheBinderBoundItAgainstAndAnEnumMembersValueNamesNone()
    {
        var built = new HandBuiltModel();
        var engine = OwnedSlotFragments.Class("Engine", new MemberModifiers { IsOwned = true });
        var rpm = OwnedSlotFragments.Hold(engine, "Rpm", built.Type("Int32"));
        var timer = OwnedSlotFragments.Class("Timer", new MemberModifiers { IsOwned = true });
        var tick = OwnedSlotFragments.Hold(timer, "Tick", built.Type("Int32"));
        _ = OwnedSlotFragments.Hold(timer, "Motor", engine);
        var own = new DefaultValueEntry("Tick", Literal(built.Type("Int32"), 1L));
        var unknown = new DefaultValueEntry("Gone", Literal(built.Type("Int32"), 2L));
        var nested = new DefaultValueEntry("Rpm", Literal(built.Type("Int32"), 3L));
        timer.DefaultBlock = new DefaultBlock(
            [own, unknown, new DefaultBindingEntry("Motor", engine, [nested], new DefaultTypeBindingDefaultFieldInitializerNode())], new DefaultBlockDeclarationNode());
        var colour = Enum("Colour", built.Type("Int32"));
        colour.MembersList.Add(new EnumMember("Red", isDefault: true, Literal(built.Type("Int32"), 4L)));
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.AddRange([timer, colour]);
        built.Model.AddSelfAssembly("Probe").CompilationUnits.Add(unit);

        var roots = SourceBodies.Of(built.Model).ToList();

        Assert.Equal([own.Value, unknown.Value, nested.Value, colour.MembersList[0].Value!], roots.Select(root => root.Root));
        Assert.Equal([tick, null, rpm, null], roots.Select(root => root.Initializes));
        Assert.All(roots, root => Assert.Null(root.Member));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnOverrideOfAConstructedBindingNamesTheDeclaredFieldAndTheTypeItsClosingGivesIt()
    {
        var built = new HandBuiltModel();
        var square = Class("Square<>");
        var item = new Field("Item", DeclarationFragments.Parameter(square, square.Scope, "U"), default, default);
        square.FieldsList.Add(item);
        var holder = Class("Holder");
        holder.FieldsList.Add(new Field("Kept", square, default, default));
        var value = Literal(built.Type("Int32"), 7L);
        var bound = built.Interner.GetOrCreateConstructedType(square, [built.Type("Int32")]);
        holder.DefaultBlock = new DefaultBlock(
            [new DefaultBindingEntry("Kept", bound, [new DefaultValueEntry("Item", value)], new DefaultTypeBindingDefaultFieldInitializerNode())],
            new DefaultBlockDeclarationNode());
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.Add(holder);
        built.Model.AddSelfAssembly("Probe").CompilationUnits.Add(unit);

        var root = Assert.Single(SourceBodies.Of(built.Model));

        Assert.Same(value, root.Root);
        Assert.Same(item, root.Initializes);
        Assert.Same(built.Type("Int32"), root.StoredType);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ADefaultEntryIsAnInitializerOfItsFieldSoItsValueIsAMoveIntoTheFieldJudgedAgainstTheFieldsType()
    {
        var u = s.U;
        var spare = OwnedSlotFragments.Hold(u.Gauge, "Spare", u.F.Engine);
        var emptied = OwnedSlotFragments.Access(s.This, u.Inner);
        var made = UsesFragments.New(u.F.Engine, null, []);
        var signatures = s.Solve().Signatures;

        BodyFindings check(Expression value, Field? stored)
        {
            var root = new SourceRoot(value, u.Gauge, MistAssembly.Synthetic, Member: null) { Initializes = stored };
            var body = SignaturePass.BodyOf(root, null, MemberSignature.Nothing);

            Assert.Equal((stored is null ? Holder.ReadonlyRef : Holder.Borrowed, stored, null), (body.This, body.Initializes, body.Body));

            return BodyCheck.Check(new FlowGraphs(), body, signatures, s.Clones());
        }

        var moved = Assert.Single(check(emptied, spare).Uses).Refusal;

        Assert.Equal((UseAction.Move, Holder.Borrowed, emptied), (moved.Use.Action, moved.Holder, moved.Use.At));
        Assert.Equal(new RowRefusal(RowReason.Shared, made, u.Seen), Assert.Single(check(made, u.Seen).Rows).Refusal);
        Assert.Empty(check(made, spare).Uses);
        Assert.Empty(check(made, spare).Rows);
        Assert.Empty(check(emptied, null).Uses);
        Assert.Empty(check(made, null).Rows);
    }
}