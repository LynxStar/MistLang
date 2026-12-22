using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class InitializerConstructorTests
{
    [Fact]
    public void BoxedStringDefaultsUseMetadataAndEscapeTheLiteral()
    {
        var scope = new Scope(null);
        var owner = new ClassType("Box", "Probe", scope, null, null);
        var objectType = new ClassType("Object", "System", scope, null, null);
        var parameter = new Parameter("value", objectType) { HasNativeDefault = true };
        var constructor = new Constructor("Box", owner, [parameter], default)
        {
            DeclaringType = owner,
            NativeParameterDefaults = ["say \"hi\"\n"],
        };

        var declaration = InitializerConstructors.Parameters(constructor, new DiagnosticBag());

        Assert.Equal(
            """[System.Runtime.InteropServices.Optional] [System.Runtime.InteropServices.DefaultParameterValue((System.String)("say \"hi\"\n"))] Object value""",
            declaration);
    }
}