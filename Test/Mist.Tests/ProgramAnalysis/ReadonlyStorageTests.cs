using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A location written through a reference is readonly where it, or a struct holder it sits in by value, is a readonly
/// reference (MIST0208), a readonly local, parameter or iteration variable or a class's <c>this</c> (MIST0207), or a readonly
/// field outside its type's construction (MIST0262); a <c>readonly ref</c> lease of an owned value answers nothing where a
/// slot borrow asks, since that refusal is the lease's.
/// </summary>
[Trait("Tier", "1")]
public sealed class ReadonlyStorageTests
{
    private readonly OwnedSlotFragments f = new();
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
    }

    [Fact]
    public void AReadonlyRefLocalIsReadonlyReference()
    {
        var view = new LocalVariable("v", f.Int32) { IsRef = true, IsReadonly = true };

        Assert.Equal("MIST0208", ReadonlyStorage.Of(Ref(view), member: null)?.Descriptor.Number.Value);
    }

    [Fact]
    public void AReadonlyRefLeaseOfAnOwnedValueIsLeftToTheLease()
    {
        var lease = new LocalVariable("e", f.Engine) { IsRef = true, IsReadonly = true };

        Assert.Equal("MIST0208", ReadonlyStorage.Of(Ref(lease), member: null)?.Descriptor.Number.Value);
        Assert.Null(ReadonlyStorage.Of(Ref(lease), member: null, leaseRoots: true));
    }

    [Fact]
    public void AFieldOfAReadonlyStructLocalIsReadonly()
    {
        var p = new LocalVariable("p", point) { IsReadonly = true };
        var hit = ReadonlyStorage.Of(Access(Ref(p), x), member: null);

        Assert.Equal("MIST0207", hit?.Descriptor.Number.Value);
        Assert.Equal("p", hit?.Name);
    }

    [Fact]
    public void AFieldOfAWritableStructLocalIsWritable()
    {
        var p = new LocalVariable("p", point);

        Assert.Null(ReadonlyStorage.Of(Access(Ref(p), x), member: null));
    }

    [Fact]
    public void AFieldUnderAReadonlyStructFieldIsReadonlyOutsideConstruction()
    {
        var self = This(holder);
        var method = new Method("Set", f.Void, [], DeclarationFragments.Public) { DeclaringType = holder };
        var constructor = new Constructor("Holder", holder, [], DeclarationFragments.Public) { DeclaringType = holder };

        Assert.Equal("MIST0262", ReadonlyStorage.Of(Access(Access(self, fixedPoint), x), method)?.Descriptor.Number.Value);
        Assert.Null(ReadonlyStorage.Of(Access(Access(This(holder), fixedPoint), x), constructor));
        Assert.Null(ReadonlyStorage.Of(Access(Access(This(holder), live), x), method));
    }

    [Fact]
    public void AFieldOfAClassHeldByAReadonlyReferenceIsWritable()
    {
        var view = new LocalVariable("v", holder) { IsRef = true, IsReadonly = true };

        Assert.Null(ReadonlyStorage.Of(Access(Ref(view), live), member: null));
    }

    [Fact]
    public void AClassesThisIsAReadonlyReceiver()
    {
        var hit = ReadonlyStorage.Of(This(holder), member: null);

        Assert.Equal("MIST0207", hit?.Descriptor.Number.Value);
        Assert.Equal("receiver", hit?.Kind);
    }

    [Fact]
    public void AnIterationVariableIsAReadonlyLocalAndAFieldOfItsClassIsWritable()
    {
        var item = new LocalVariable("item", holder) { IsReadonly = true };

        Assert.Equal("MIST0207", ReadonlyStorage.Of(Ref(item), member: null)?.Descriptor.Number.Value);
        Assert.Null(ReadonlyStorage.Of(Access(Ref(item), live), member: null));
    }

    [Fact]
    public void AFieldTwoStructsDeepUnderAReadonlyFieldIsReadonly()
    {
        var segment = new StructType("Segment", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsOwned = true } };
        var inner = Hold(segment, "Inner", point);
        var fixedSegment = new Field("Span", segment, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = true }) { DeclaringType = holder };
        holder.FieldsList.Add(fixedSegment);
        var method = new Method("Set", f.Void, [], DeclarationFragments.Public) { DeclaringType = holder };

        Assert.Equal("MIST0262", ReadonlyStorage.Of(Access(Access(Access(This(holder), fixedSegment), inner), x), method)?.Descriptor.Number.Value);
    }
}