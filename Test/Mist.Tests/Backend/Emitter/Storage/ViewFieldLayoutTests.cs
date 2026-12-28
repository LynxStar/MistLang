using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Storage;

[Trait("Tier", "1")]
public sealed class ViewFieldLayoutTests
{
    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void AViewExposesAReferenceOnlyWhenItNamesTheExactWritableField(bool readOnly, bool sameType, bool reference)
    {
        var box = HandBuiltModel.Class("Box");
        var point = HandBuiltModel.Struct("Point");
        var declaration = new Field("At", point, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Public });
        var table = new MemberTable(box, null, [new ClosedField(declaration, point, null)], [], [], []);
        var view = new ClosedType(box, box, table, [], []) { IsView = true };
        var contract = new CsNamed("Probe", "Box_Of_Unknown");
        var pointStorage = new CsNamed("Probe", "Point");
        var projection = new TypeLayout(CsKind.Interface, [], [], [])
        {
            Fields = ImmutableDictionary<Field, FieldLayout>.Empty.Add(declaration, new FieldLayout(Accessibility.Public, readOnly, pointStorage)),
        };
        var implementation = projection with
        {
            Fields = projection.Fields.SetItem(declaration, new FieldLayout(Accessibility.Public, readOnly,
                sameType ? pointStorage : new CsNamed("Probe", "OtherPoint"))),
        };

        var getter = Assert.Single(ViewFieldLayout.Choose(view, [implementation], projection, contract, _ => pointStorage));

        Assert.Equal("At", getter.Name);
        Assert.Equal(pointStorage, getter.Result);
        Assert.Equal(reference, getter.RefResult);
    }
}