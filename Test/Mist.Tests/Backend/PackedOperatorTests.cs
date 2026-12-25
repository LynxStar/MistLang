using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class PackedOperatorTests
{
    [Fact]
    public void AnOperatorWithAnotherOperandTypeDoesNotReplaceAutomaticEquality()
    {
        var owner = HandBuiltModel.Struct("Packed");
        var other = HandBuiltModel.Struct("Other");
        owner.OperatorsList.Add(new Operator(OperatorKind.EqualEqual, other,
            [new Parameter("left", owner), new Parameter("right", other)], default));
        Assert.False(PackedEmitter.HasSameTypeOperator(owner, OperatorKind.EqualEqual));

        owner.OperatorsList.Add(new Operator(OperatorKind.EqualEqual, other,
            [new Parameter("left", owner), new Parameter("right", owner)], default));
        Assert.True(PackedEmitter.HasSameTypeOperator(owner, OperatorKind.EqualEqual));
    }

    [Theory]
    [InlineData("Int32", false)]
    [InlineData("Packed", false)]
    [InlineData("Object", true)]
    [InlineData("alias", true)]
    [InlineData("unknown", true)]
    [InlineData("optional", true)]
    [InlineData("readonly", true)]
    public void OnlyAnObjectEqualsSignatureReplacesTheGeneratedOverride(string parameter, bool expected)
    {
        var built = new HandBuiltModel();
        var owner = HandBuiltModel.Struct("Packed");
        var objectType = new ClassType("Object", "System", null, null, null);
        var type = parameter switch
        {
            "optional" => built.Interner.GetOrCreateUnionType([objectType, built.Type("Void")]),
            "Packed" => owner,
            "Object" => objectType,
            "readonly" => objectType,
            "unknown" => UnknownType.Instance,
            "alias" => new TypeAlias("Alias", "Probe", owner.Scope, null, new TypeAliasDeclarationNode()) { AliasedType = objectType },
            _ => built.Type(parameter),
        };
        owner.MethodsList.Add(new Method("Equals", built.Type("Boolean"), [new Parameter("other", type, new ParameterModifier(parameter == "readonly", false, default, default))], default));

        Assert.Equal(expected, PackedEmitter.HasObjectEquals(owner));
    }

    [Theory]
    [InlineData("static")]
    [InlineData("ref")]
    [InlineData("generic")]
    public void ASignatureWithDifferentCallingRulesDoesNotReplaceObjectEquals(string kind)
    {
        var built = new HandBuiltModel();
        var owner = HandBuiltModel.Struct("Packed");
        var method = new Method("Equals", built.Type("Boolean"),
            [new Parameter("other", new ClassType("Object", "System", null, null, null), kind == "ref" ? new ParameterModifier(false, true, default, ByRefDirection.Ref) : default)],
            new MemberModifiers { IsStatic = kind == "static" });
        if(kind == "generic")
        {
            method.TypeParametersList.Add(new TypeParameter("T", 0, owner.Scope, owner));
        }

        owner.MethodsList.Add(method);
        Assert.False(PackedEmitter.HasObjectEquals(owner));
    }
}