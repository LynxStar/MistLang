using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ReadonlyStorageTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly CloneDerivation clones;
    private readonly StructType point;
    private readonly Field x;
    private readonly ClassType holder;
    private readonly Field fixedPoint;
    private readonly Field live;

    public ReadonlyStorageTests()
    {
        point = new StructType("Point", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsOwned = true } };
        x = Hold(point, "X", f.Int32);
        holder = Class("Holder", new MemberModifiers { IsOwned = true });
        fixedPoint = new Field("Fixed", point, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = true }) { DeclaringType = holder };
        holder.FieldsList.Add(fixedPoint);
        live = Hold(holder, "Live", point);
        clones = f.Clones();
    }

    [Fact]
    public void AReadonlyRefLocalIsReadonlyReference()
    {
        var view = new LocalVariable("v", f.Int32) { IsRef = true, IsReadonly = true };

        Assert.Equal("MIST0208", ReadonlyStorage.Of(Ref(view), member: null, clones)?.Descriptor.Number.Value);
    }

    [Fact]
    public void AReadonlyRefLeaseOfAnOwnedValueIsLeftToTheLease()
    {
        var lease = new LocalVariable("e", f.Engine) { IsRef = true, IsReadonly = true };

        Assert.Equal("MIST0208", ReadonlyStorage.Of(Ref(lease), member: null, clones)?.Descriptor.Number.Value);
        Assert.Null(ReadonlyStorage.Of(Ref(lease), member: null, clones, leaseRoots: true));
    }

    [Fact]
    public void AFieldOfAReadonlyStructLocalIsReadonly()
    {
        var p = new LocalVariable("p", point) { IsReadonly = true };
        var hit = ReadonlyStorage.Of(Access(Ref(p), x), member: null, clones);

        Assert.Equal("MIST0207", hit?.Descriptor.Number.Value);
        Assert.Equal("p", hit?.Name);
    }

    [Fact]
    public void AFieldOfAWritableStructLocalIsWritable()
    {
        var p = new LocalVariable("p", point);

        Assert.Null(ReadonlyStorage.Of(Access(Ref(p), x), member: null, clones));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadonlyStorageCarriesThroughTupleElementsAndStructFields(bool named)
    {
        var tuple = Tuple(point, f.Int32);
        var namedTuple = new NamedTupleType(tuple, ["First", null]);
        var pair = new LocalVariable("pair", named ? namedTuple : tuple) { IsReadonly = true };
        var element = named ? namedTuple.Fields.Single(field => field.Name == "First") : tuple.PositionalFields[0];

        var hit = ReadonlyStorage.Of(Access(Access(Ref(pair), element), x), member: null, clones);

        Assert.Equal("MIST0207", hit?.Descriptor.Number.Value);
        Assert.Equal("pair", hit?.Name);
    }

    [Fact]
    public void AClassFieldStaysWritableThroughAReadonlyTupleElement()
    {
        var tuple = Tuple(holder, f.Int32);
        var pair = new LocalVariable("pair", tuple) { IsReadonly = true };

        Assert.Null(ReadonlyStorage.Of(Access(Access(Ref(pair), tuple.PositionalFields[0]), live), member: null, clones));
    }

    [Fact]
    public void AFieldUnderAReadonlyStructFieldIsReadonlyOutsideConstruction()
    {
        var self = This(holder);
        var method = new Method("Set", f.Void, [], DeclarationFragments.Public) { DeclaringType = holder };
        var constructor = new Constructor("Holder", holder, [], DeclarationFragments.Public) { DeclaringType = holder };

        Assert.Equal("MIST0262", ReadonlyStorage.Of(Access(Access(self, fixedPoint), x), method, clones)?.Descriptor.Number.Value);
        Assert.Null(ReadonlyStorage.Of(Access(Access(This(holder), fixedPoint), x), constructor, clones));
        Assert.Null(ReadonlyStorage.Of(Access(Access(This(holder), live), x), method, clones));
    }

    [Fact]
    public void AFieldOfAClassHeldByAReadonlyReferenceIsWritable()
    {
        var view = new LocalVariable("v", holder) { IsRef = true, IsReadonly = true };

        Assert.Null(ReadonlyStorage.Of(Access(Ref(view), live), member: null, clones));
    }

    [Fact]
    public void AClassesThisIsAReadonlyReceiver()
    {
        var hit = ReadonlyStorage.Of(This(holder), member: null, clones);

        Assert.Equal("MIST0207", hit?.Descriptor.Number.Value);
        Assert.Equal("receiver", hit?.Kind);
    }

    [Fact]
    public void AnIterationVariableIsAReadonlyLocalAndAFieldOfItsClassIsWritable()
    {
        var item = new LocalVariable("item", holder) { IsReadonly = true };

        Assert.Equal("MIST0207", ReadonlyStorage.Of(Ref(item), member: null, clones)?.Descriptor.Number.Value);
        Assert.Null(ReadonlyStorage.Of(Access(Ref(item), live), member: null, clones));
    }

    [Fact]
    public void AFieldTwoStructsDeepUnderAReadonlyFieldIsReadonly()
    {
        var segment = new StructType("Segment", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsOwned = true } };
        var inner = Hold(segment, "Inner", point);
        var fixedSegment = new Field("Span", segment, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = true }) { DeclaringType = holder };
        holder.FieldsList.Add(fixedSegment);
        var method = new Method("Set", f.Void, [], DeclarationFragments.Public) { DeclaringType = holder };

        Assert.Equal("MIST0262", ReadonlyStorage.Of(Access(Access(Access(This(holder), fixedSegment), inner), x), method, clones)?.Descriptor.Number.Value);
    }

    private static ThisExpression This(ConcreteType type)
    {
        return new ThisExpression(HandBuiltModel.Node(), type);
    }
}