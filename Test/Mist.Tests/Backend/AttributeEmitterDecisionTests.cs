using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class AttributeEmitterDecisionTests
{
    [Fact]
    public void DeclarationWithNoAttributes_EmitsNothing()
    {
        var writer = new CSharpWriter();

        AttributeEmitter.EmitLines([], writer, new DiagnosticBag());

        Assert.Equal("", writer.ToString());
    }

    [Theory]
    [InlineData(true, "[System.AttributeUsageAttribute(System.AttributeTargets.Struct | 4)]")]
    [InlineData(false, "[System.AttributeUsageAttribute(4)]")]
    public void AnAttributeAMistEnumCarriesMayBeWrittenOnAStruct(bool carried, string expected)
    {
        var built = new HandBuiltModel();
        var mark = HandBuiltModel.Class("MarkAttribute");
        var mode = HandBuiltModel.Enum("Mode", built.Type("Int32"));
        mode.DeclaredAttributesList.AddRange(carried ? [new DeclaredAttribute(HandBuiltModel.Node(), mark, [], [])] : []);
        var usage = new ClassType("AttributeUsageAttribute", "System", null, null, null) { Assembly = new MistAssembly("System.Runtime", MistAssemblyKind.Ambient) };
        var writer = new CSharpWriter();
        using var worn = EnumAttributes.Enter([mode]);

        AttributeEmitter.EmitLines(
            [new DeclaredAttribute(HandBuiltModel.Node(), usage, [HandBuiltModel.Literal(built.Type("Int32"), 4)], [])], writer, new DiagnosticBag(),
            reachesStructs: EnumAttributes.Contains(mark));

        Assert.Equal(expected, writer.ToString().Trim());
    }
}