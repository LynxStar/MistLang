using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class NestedOverloadSignatureTests
{
    [Theory]
    [InlineData("System", "String")]
    [InlineData("Other", "Int32")]
    public void DifferentEnclosingArgumentsDistinguishNestedParameterSignatures(string otherNamespace, string otherName)
    {
        var inner = NestedDefinition(out var outer);
        var firstArgument = new ClassType("Int32", "System", new Scope(null), null, null);
        var otherArgument = new ClassType(otherName, otherNamespace, new Scope(null), null, null);

        var first = Signature(inner, new ConstructedType(outer, [firstArgument]));
        var other = Signature(inner, new ConstructedType(outer, [otherArgument]));

        Assert.NotEqual(first, other);
    }

    [Fact]
    public void EquivalentEnclosingConstructionsRepeatNestedParameterSignatures()
    {
        var inner = NestedDefinition(out var outer);
        var argument = new ClassType("Int32", "System", new Scope(null), null, null);

        var first = Signature(inner, new ConstructedType(outer, [argument]));
        var second = Signature(inner, new ConstructedType(outer, [argument]));

        Assert.Equal(first, second);
    }

    private static ClassType NestedDefinition(out ClassType outer)
    {
        outer = new ClassType("Outer<>", "Probe", new Scope(null), null, null);
        outer.TypeParametersList.Add(new TypeParameter("T", 0, outer.Scope, outer));
        return new ClassType("Inner", "Probe", outer.Scope, outer, null);
    }

    private static string Signature(ClassType inner, ConstructedType enclosing)
    {
        var nested = new ConstructedType(inner, [], enclosing);
        var method = new Method("Take", inner, [new Parameter("value", nested)], default);
        var signature = OverloadSignature.Of(method, TypeSubstitution.Empty, null);
        Assert.NotNull(signature);
        return signature;
    }
}