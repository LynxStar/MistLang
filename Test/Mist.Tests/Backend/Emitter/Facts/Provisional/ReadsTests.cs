using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Facts.Provisional;

[Trait("Tier", "1")]
public sealed class ReadsTests
{
    private readonly ClassType number = HandBuiltModel.Class("Int32");

    private readonly ClassType cell = HandBuiltModel.Class("Cell");

    private readonly StructType tally = HandBuiltModel.Struct("Tally");

    private readonly Field count;

    private readonly List<LocalValue> copied = [];

    public ReadsTests()
    {
        count = new Field("Count", number, default, default) { DeclaringType = cell };
    }

    private sealed class Unlisted(IMistType type) : Operand(null, type);

    private sealed class UnlistedPlace(IMistType type) : Place(null, type)
    {
        public override LoweredLocal? Root => null;
    }

    private LoweredLocal Local(LoweredLocalKind kind, ArgumentPassing passing = ArgumentPassing.Value, IMistType? type = null)
    {
        return new LoweredLocal(kind.ToString(), type ?? number, kind, null) { Passing = passing };
    }

    private LocalValue Read(LoweredLocalKind kind, ArgumentPassing passing = ArgumentPassing.Value, IMistType? type = null)
    {
        return new LocalValue(null, Local(kind, passing, type));
    }

    private Operand Settle(Operand operand)
    {
        return ProgramFacts.Settle(operand, read =>
        {
            copied.Add(read);
            return new LocalValue(null, Local(LoweredLocalKind.Temporary, type: read.Type));
        });
    }

    [Theory]
    [InlineData("Self", "Value", "Fixed")]
    [InlineData("Self", "Reference", "Copied")]
    [InlineData("Parameter", "Value", "Copied")]
    [InlineData("Parameter", "Reference", "Copied")]
    [InlineData("Parameter", "ReadonlyReference", "Copied")]
    [InlineData("ValueParameter", "Value", "Fixed")]
    [InlineData("Declared", "Value", "Copied")]
    [InlineData("Declared", "Reference", "Copied")]
    [InlineData("Counter", "Value", "Copied")]
    [InlineData("Temporary", "Value", "Fixed")]
    [InlineData("Temporary", "Reference", "Copied")]
    [InlineData("OwnershipFlag", "Value", "Copied")]
    public void ALocalReadIsAnsweredByItsKindAndHowItIsHeld(string kind, string passing, string expected)
    {
        var read = Read(Enum.Parse<LoweredLocalKind>(kind), Enum.Parse<ArgumentPassing>(passing));

        Assert.Equal(Enum.Parse<ReadAnswer>(expected), ProgramFacts.Read(read));
    }

    [Fact]
    public void EveryLocalKindHasAnAnswer()
    {
        Assert.All(Enum.GetValues<LoweredLocalKind>(), kind => Assert.True(Enum.IsDefined(ProgramFacts.Read(Local(kind)))));
    }

    [Theory]
    [InlineData("Value")]
    [InlineData("SourceText")]
    [InlineData("Unit")]
    [InlineData("Absent")]
    public void AConstantIsFixed(string named)
    {
        var kind = Enum.Parse<ConstantKind>(named);

        Assert.Equal(ReadAnswer.Fixed, ProgramFacts.Read(new Constant(null, kind == ConstantKind.Value ? 1 : null, number, kind)));
    }

    [Fact]
    public void EveryPlaceKeepsItsIdentity()
    {
        var local = new LocalPlace(null, Local(LoweredLocalKind.Declared));
        Place[] places =
        [
            local,
            new MemberPlace(null, Read(LoweredLocalKind.Declared, type: cell), count, number),
            new StaticPlace(null, count, number, cell),
            new ElementPlace(null, Read(LoweredLocalKind.Declared), Read(LoweredLocalKind.Declared), number),
            new PayloadPlace(null, local, number),
            new ChosenPlace(null, Read(LoweredLocalKind.Temporary), [local, local], number),
        ];

        Assert.All(places, place => Assert.Equal(ReadAnswer.Place, ProgramFacts.Read(place)));
    }

    [Fact]
    public void AnUnlistedKindStopsInsteadOfBeingReadAsFixed()
    {
        _ = Assert.Throws<InvalidOperationException>(() => ProgramFacts.Read(new Unlisted(number)));
        _ = Assert.Throws<InvalidOperationException>(() => ProgramFacts.Read(Local((LoweredLocalKind)99)));
        _ = Assert.Throws<InvalidOperationException>(() => Settle(new Unlisted(number)));
        _ = Assert.Throws<InvalidOperationException>(() => Settle(new UnlistedPlace(number)));
    }

    [Fact]
    public void SettlingCopiesALiveLocalAndLeavesAFixedOneAlone()
    {
        var live = Read(LoweredLocalKind.Declared);
        var temporary = Read(LoweredLocalKind.Temporary);
        var constant = new Constant(null, 1, number);

        var settled = Settle(live);

        Assert.Equal([live], copied);
        Assert.True(settled is LocalValue { Local.Kind: LoweredLocalKind.Temporary });
        Assert.Same(temporary, Settle(temporary));
        Assert.Same(constant, Settle(constant));
        _ = Assert.Single(copied);
    }

    [Fact]
    public void AMemberPlaceKeepsItsMemberAndFixesTheReferenceThatHoldsIt()
    {
        var holder = Read(LoweredLocalKind.Parameter, type: cell);
        var place = new MemberPlace(null, holder, count, number) { Storage = true };

        var settled = Assert.IsType<MemberPlace>(Settle(place));

        Assert.Equal([holder], copied);
        Assert.NotSame(holder, settled.Holder);
        Assert.Same(count, settled.Member);
        Assert.True(settled.Storage);
    }

    [Fact]
    public void AMemberOfAStructKeepsTheStorageItNames()
    {
        var storage = new LocalPlace(null, Local(LoweredLocalKind.Self, ArgumentPassing.Reference, tally));
        var place = new MemberPlace(null, storage, count, number);

        Assert.Same(place, Settle(place));
        Assert.Empty(copied);
    }

    [Fact]
    public void AnElementFixesItsArrayThenItsIndex()
    {
        var array = Read(LoweredLocalKind.Declared);
        var index = Read(LoweredLocalKind.Counter);
        var place = new ElementPlace(null, array, index, number);

        var settled = Assert.IsType<ElementPlace>(Settle(place));

        Assert.Equal([array, index], copied);
        Assert.NotSame(array, settled.Holder);
        Assert.NotSame(index, settled.Index);
    }

    [Fact]
    public void AnElementWhoseArrayAndIndexAreFixedIsLeftAsItIs()
    {
        var place = new ElementPlace(null, Read(LoweredLocalKind.Temporary), new Constant(null, 0, number), number);

        Assert.Same(place, Settle(place));
        Assert.Empty(copied);
    }

    [Fact]
    public void APayloadFixesThePartsOfTheOptionalItOpens()
    {
        var holder = Read(LoweredLocalKind.Declared, type: cell);
        var place = new PayloadPlace(null, new MemberPlace(null, holder, count, number), number);

        var settled = Assert.IsType<PayloadPlace>(Settle(place));

        Assert.Equal([holder], copied);
        Assert.NotSame(holder, Assert.IsType<MemberPlace>(settled.Optional).Holder);
    }

    [Fact]
    public void ALocalAStaticAndAChosenPlaceHaveNoPartsToFix()
    {
        var local = new LocalPlace(null, Local(LoweredLocalKind.Declared));
        var fixedMember = new StaticPlace(null, count, number, cell);
        var chosen = new ChosenPlace(null, Read(LoweredLocalKind.Temporary), [local, fixedMember], number);

        Assert.Same(local, Settle(local));
        Assert.Same(fixedMember, Settle(fixedMember));
        Assert.Same(chosen, Settle(chosen));
        Assert.Empty(copied);
    }
}