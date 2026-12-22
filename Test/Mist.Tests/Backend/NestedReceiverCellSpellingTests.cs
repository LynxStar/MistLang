using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class NestedReceiverCellSpellingTests
{
    [Theory]
    [InlineData(false, true)]
    [InlineData(null, false)]
    public void AnInnerPlainReceiverRestoresTheOuterCell(bool? innerCell, bool innerQualifiesBackingStorage)
    {
        var outer = new StructType("Outer", "Probe", null, null, null);
        var inner = new StructType("Inner", "Probe", null, null, null);
        using(ReceiverSpelling.Enter(outer, qualifiesEveryMember: true, hasCell: true))
        {
            Assert.Equal("@this.Value", ReceiverSpelling.This);
            using(ReceiverSpelling.Enter(inner, qualifiesEveryMember: true, hasCell: innerCell))
            {
                Assert.Same(inner, ReceiverSpelling.CarriedType);
                Assert.Null(ReceiverSpelling.CellOwner);
                Assert.False(ReceiverSpelling.HasCell);
                Assert.Equal(innerQualifiesBackingStorage, ReceiverSpelling.QualifiesBackingStorage);
                Assert.Equal("@this", ReceiverSpelling.This);
                Assert.Equal("@this.", ReceiverSpelling.Qualifier(inner, isStatic: false));
            }

            Assert.Same(outer, ReceiverSpelling.CarriedType);
            Assert.Same(outer, ReceiverSpelling.CellOwner);
            Assert.True(ReceiverSpelling.HasCell);
            Assert.True(ReceiverSpelling.QualifiesBackingStorage);
            Assert.Equal("@this.Value", ReceiverSpelling.This);
            Assert.Equal("@this.Value.", ReceiverSpelling.Qualifier(outer, isStatic: false));
        }

        Assert.Null(ReceiverSpelling.CarriedType);
        Assert.Null(ReceiverSpelling.CellOwner);
        Assert.False(ReceiverSpelling.HasCell);
        Assert.False(ReceiverSpelling.QualifiesBackingStorage);
        Assert.Equal("this", ReceiverSpelling.This);
        Assert.Equal("", ReceiverSpelling.Qualifier(outer, isStatic: false));
    }

    [Fact]
    public void AnOrdinaryInnerReceiverRestoresExplicitNonCellBackingQualification()
    {
        var outer = new StructType("Outer", "Probe", null, null, null);
        var inner = new StructType("Inner", "Probe", null, null, null);
        using var receiver = ReceiverSpelling.Enter(outer, qualifiesEveryMember: true, hasCell: false);
        using(ReceiverSpelling.Enter(inner))
        {
            Assert.False(ReceiverSpelling.QualifiesBackingStorage);
        }

        Assert.True(ReceiverSpelling.QualifiesBackingStorage);
        Assert.False(ReceiverSpelling.HasCell);
        Assert.Null(ReceiverSpelling.CellOwner);
        Assert.Equal("@this.", ReceiverSpelling.Qualifier(outer, isStatic: false));
    }
}