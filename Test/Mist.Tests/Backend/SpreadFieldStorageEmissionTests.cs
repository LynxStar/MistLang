using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class SpreadFieldStorageEmissionTests
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void FieldProjectionsShareTheAggregatesWritability(bool readonlyField, bool readonlyOwner)
    {
        var owner = HandBuiltModel.Class("Bundle");
        owner.Modifiers = owner.Modifiers with { IsReadonly = readonlyOwner };
        owner.FieldsList.Add(new Field("Item", SpreadTuple(), OwnershipKind.Unrestricted, Public with { IsReadonly = readonlyField })
        {
            DeclaringType = owner,
        });

        var projections = EmitProjections(owner);

        if(readonlyField || readonlyOwner)
        {
            Assert.Equal(["public int Item1 { get => Item.Item1; }", "public string Item2 { get => Item.Item2; }"], projections);
        }
        else
        {
            Assert.Equal(
                [
                    "public int Item1 { get => Item.Item1; set => Item.Item1 = value; }",
                    "public string Item2 { get => Item.Item2; set => Item.Item2 = value; }",
                ],
                projections);
        }
    }

    [Fact]
    public void GetterOnlySpreadPropertyHasGetterOnlyProjections()
    {
        var owner = HandBuiltModel.Class("Bundle");
        owner.PropertiesList.Add(new Property("Item", SpreadTuple(), Public)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
        });

        Assert.Equal(["public int Item1 { get => Item.Item1; }", "public string Item2 { get => Item.Item2; }"], EmitProjections(owner));
    }

    private static TupleType SpreadTuple()
    {
        var built = new HandBuiltModel();
        var pack = new LiftedType(built.Type("Type"), new TypePackValue([built.Type("Int32"), built.Type("String")]));
        return new TupleType([new SpreadType(pack)]);
    }

    private static string[] EmitProjections(MemberType owner)
    {
        var writer = new CSharpWriter();
        var emitted = false;
        SpreadProjectionEmitter.Emit(owner, flattened: null, writer, ref emitted);
        return writer.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
    }
}