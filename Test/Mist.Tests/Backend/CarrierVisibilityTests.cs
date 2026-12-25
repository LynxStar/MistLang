using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class CarrierVisibilityTests
{
    [Fact]
    public void InternalPayloadsLimitBothTheUnionCarrierAndItsResultSpecialization()
    {
        var shapes = new ResultModel();
        var hidden = HandBuiltModel.Class("Hidden");
        hidden.Modifiers = new() { Accessibility = Accessibility.Internal };
        var tuple = shapes.Built.Interner.GetOrCreateTupleType([shapes.Boolean, hidden]);
        var union = new UnionType([tuple, shapes.Integer]);
        var writer = new CSharpWriter();
        UnionCarrierEmitter.Emit("InternalCarrier", union, new Dictionary<string, UnionType>(), writer);
        Assert.Contains("internal readonly struct InternalCarrier", writer.ToString());
        Assert.Equal(Accessibility.Internal, CarrierVisibility.Restrict(Accessibility.Public, shapes.Result(hidden, shapes.Text)));
    }

    [Fact]
    public void PublicPayloadsKeepTheirPublicContract()
    {
        var shapes = new ResultModel();
        Assert.True(CarrierVisibility.IsPublic(shapes.Result(shapes.Integer, shapes.Text)));
        Assert.Equal(Accessibility.Public, CarrierVisibility.Restrict(Accessibility.Public, shapes.Result(shapes.Integer, shapes.Text)));
    }

    [Theory]
    [InlineData("parameter", Accessibility.Internal, false)]
    [InlineData("parameter", Accessibility.Public, true)]
    [InlineData("result", Accessibility.Internal, false)]
    [InlineData("result", Accessibility.Public, true)]
    [InlineData("newtype", Accessibility.Internal, false)]
    [InlineData("newtype", Accessibility.Public, true)]
    public void AFunctionOrANewtypeIsPublicOnlyWhereWhatItSpellsIs(string kind, Accessibility access, bool expected)
    {
        var built = new HandBuiltModel();
        var integer = built.Type("Int32");
        var named = HandBuiltModel.Newtype("Named", integer);
        named.Modifiers = new() { Accessibility = access };

        Assert.Equal(expected, CarrierVisibility.IsPublic(kind switch
        {
            "parameter" => built.Interner.GetOrCreateFunctionType([named], integer),
            "result" => built.Interner.GetOrCreateFunctionType([integer], named),
            _ => named,
        }));
    }
}