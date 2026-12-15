using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class TupleNewtypeMemberTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void ANameAfterAPackSelectsTheSameFieldAsItsExpandedPosition(int width)
    {
        var built = new HandBuiltModel();
        var integer = built.Type("Int32");
        var text = built.Type("String");
        var clone = new TupleNewtype("Row<>", "Probe", parent: null, declaringType: null);
        var pack = new TypeParameter("T", 0, clone.Scope, clone) { PackKind = TypePackKind.Unbracketed };
        clone.TypeParametersList.Add(pack);
        clone.Shape = new NamedTupleType(new TupleType([new SpreadType(pack), text]), [null, "Label"]);
        var forwarded = new TypeParameter("U", 0, clone.Scope, declaringType: null) { PackKind = TypePackKind.Unbracketed };
        var open = new ConstructedType(clone, [new LiftedType(built.Type("Type"), new TypePackValue([new SpreadType(forwarded)]))]);
        var value = new LiftedType(built.Type("Type"), new TypePackValue([.. Enumerable.Repeat(integer, width)]));
        var receiver = new ConstructedType(clone, [value]);

        var openNamed = TypeMemberLookup.Find(open, LookupRequest.Member("Label", MemberVisibility.InstanceOnly, null));
        var named = TypeMemberLookup.Find(receiver, LookupRequest.Member("Label", MemberVisibility.InstanceOnly, null));
        var positional = TypeMemberLookup.Find(receiver, LookupRequest.Member(TupleType.PositionalName(width + 1), MemberVisibility.InstanceOnly, null));

        var field = Assert.IsType<FieldResult>(named).Field;
        var openField = Assert.IsType<FieldResult>(openNamed).Field;
        Assert.Same(text, openField.Type);
        Assert.Equal(field.Name, openField.Name);
        Assert.Same(text, field.Type);
        Assert.Equal(Assert.IsType<FieldResult>(positional).Field.Name, field.Name);
    }

    [Fact]
    public void TheStorageSpellingIsHiddenFromMemberLookup()
    {
        var built = new HandBuiltModel();
        var text = built.Type("String");
        var clone = new TupleNewtype("Row", "Probe", parent: null, declaringType: null);
        var shape = new NamedTupleType(new TupleType([text, text]), ["Label", null]);
        clone.Shape = shape;
        TupleNewtypes.SynthesizeFields(clone, shape);
        var storageName = clone.FieldsList[0].Name;

        _ = Assert.IsType<NotFoundResult>(TypeMemberLookup.Find(clone, LookupRequest.Member(storageName, MemberVisibility.InstanceOnly, null)));
    }
}