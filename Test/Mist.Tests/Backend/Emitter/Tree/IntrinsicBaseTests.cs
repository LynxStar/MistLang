using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.Backends.CSharpTranspiler.Emitter.Tree;
using Mist.ProgramModel.Model.Members;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend.Emitter.Tree;

[Trait("Tier", "1")]
public sealed class IntrinsicBaseTests
{
    [Fact]
    public void ConversionReturnsTheStoredValueWithoutConstructingAnotherInstance()
    {
        var source = new CsNamed("Probe", "Child");
        var destination = new CsNamed("Runtime", "Payload");
        var field = new Field("payload", Struct("Root"), default, default);
        var layout = new TypeLayout(CsKind.Struct, [], [], []);
        layout = layout with { Fields = layout.Fields.Add(field, new FieldLayout(default, false, destination)) };

        var method = TreeBuilder.ConvertToBase(source, new BaseConversion(destination, [field.Name], null), layout);

        Assert.True(method.Conversion);
        Assert.Same(destination, method.Signature.Result);
        var returned = Assert.IsType<CsReturn>(Assert.Single(method.Body.Statements));
        Assert.Equal(new CsMember(new CsVariable(Assert.Single(method.Parameters)), field.Name), returned.Value);
    }
}