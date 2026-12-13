// Tier 1 (Unit): an enum is spelled as every declared type is, through its namespace and the types it is
// nested in, because C# resolves a bare name against the scope it is written in and a nested enum named
// from another type is not in that scope. No sample names a nested enum from outside -- classic refuses
// the qualification -- so this is where it is held.

using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class EnumTypeNameEmissionTests
{
    private static readonly MistAssembly Source = new("Probe", MistAssemblyKind.Self);

    [Fact]
    public void ATopLevelEnum_IsSpelledThroughItsNamespace()
    {
        Assert.Equal("global::Probe.Mode", TypeNameEmitter.Emit(Enum("Mode", declaring: null)));
    }

    [Fact]
    public void ANestedEnum_IsSpelledThroughItsDeclaringType()
    {
        Assert.Equal("global::Probe.Gauge.Mode", TypeNameEmitter.Emit(Enum("Mode", Class("Gauge", declaring: null))));
    }

    [Fact]
    public void AnEnumNestedTwoDeep_IsSpelledThroughEveryDeclaringType()
    {
        var inner = Class("Inner", Class("Outer", declaring: null));

        Assert.Equal("global::Probe.Outer.Inner.Mode", TypeNameEmitter.Emit(Enum("Mode", inner)));
    }

    [Theory]
    [InlineData(false, "global::value.value.A")]
    [InlineData(true, "global::value.Outer.value.A")]
    public void SingletonReferencesAreRootedEvenWhenTheEnumMatchesTheConversionParameter(bool nested, string member)
    {
        var declaring = nested ? new ClassType("Outer", "value", null, null, null) { Assembly = Source } : null;
        var underlying = new HandBuiltModel().Type("Int32");
        var type = new EnumType("value", "value", null, declaring, null) { Assembly = Source, UnderlyingType = underlying };
        type.MembersList.Add(new EnumMember("A", isDefault: true, HandBuiltModel.Literal(underlying, 8)));
        var writer = new CSharpWriter();

        EnumEmitter.Emit(type, writer, new DiagnosticBag());

        var text = writer.ToString();
        Assert.Contains($"if(Equals(value, {member}.Value)) return {member};", text, StringComparison.Ordinal);
        Assert.Contains($"if(ReferenceEquals(this, {member})) return \"A\";", text, StringComparison.Ordinal);
        Assert.Contains($"() => {member};", text, StringComparison.Ordinal);
    }

    private static ClassType Class(string name, MistType? declaring)
    {
        return new ClassType(name, "Probe", parentScope: null, declaring, declarationNode: null) { Assembly = Source };
    }

    private static EnumType Enum(string name, MistType? declaring)
    {
        return new EnumType(name, "Probe", parentScope: null, declaring, declarationNode: null) { Assembly = Source };
    }
}