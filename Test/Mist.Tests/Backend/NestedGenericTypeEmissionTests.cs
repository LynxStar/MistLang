using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class NestedGenericTypeEmissionTests
{
    [Fact]
    public void BothASpecializedEnclosingTypeAndItsNestedTypeKeepTheirArguments()
    {
        var model = new HandBuiltModel();
        var outer = HandBuiltModel.Class("Outer<>");
        var inner = new ClassType("Inner<>", "Probe", null, outer, null);
        var closed = new ConstructedType(outer, [model.Type("String")]);
        var nested = new ConstructedType(inner, [model.Type("Int32")], closed);

        Assert.Equal("global::Probe.Outer<string>.Inner<int>", TypeNameEmitter.Emit(nested));
    }
}