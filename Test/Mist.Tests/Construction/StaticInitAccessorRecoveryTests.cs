using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

/// <summary>
/// An init accessor runs while an instance is constructed, so a static property cannot have one
/// (MIST0315). The refusal is reported at the declaration and the accessor is kept as a plain
/// setter, so a later write to the property is not refused a second time as an init-only
/// assignment. An instance property's init accessor is kept as written.
/// </summary>
[Trait("Tier", "1")]
public sealed class StaticInitAccessorRecoveryTests
{
    private readonly BindingFragments f = new();

    [Theory]
    [InlineData("auto")]
    [InlineData("block")]
    [InlineData("expression")]
    public void AnInitAccessorOnAStaticPropertyIsRefusedOnceAndKeptAsAPlainSetter(string form)
    {
        var declared = Declared(form);

        var init = Build(declared, new MemberModifiers { IsStatic = true });

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0315", diagnostic.Number.Value);
        Assert.Equal(31, diagnostic.Position().Start.Column);
        Assert.StartsWith("Static property 'P' cannot declare an init accessor", diagnostic.Message);
        Assert.NotNull(init);
        Assert.False(init.IsInit);
        AssertPayloadKept(declared, init);
    }

    [Theory]
    [InlineData("auto")]
    [InlineData("block")]
    [InlineData("expression")]
    public void AnInitAccessorOnAnInstancePropertyIsKeptAsAnInitAccessor(string form)
    {
        var declared = Declared(form);

        var init = Build(declared, default);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.NotNull(init);
        Assert.True(init.IsInit);
        AssertPayloadKept(declared, init);
    }

    private PropertyAccessor? Build(Declaration declared, MemberModifiers owner)
    {
        return new AccessorBuilder(f.Builder).BuildInitAccessor(
            null, new PrivateModifierModifierNode(), new AccessorSite("P", owner, null, IsAbstract: false), HandBuiltModel.Node(30),
            declared.IsAuto, declared.Body, declared.Expression);
    }

    private static void AssertPayloadKept(Declaration declared, PropertyAccessor init)
    {
        Assert.Equal(declared.IsAuto, init.IsAuto);
        Assert.Equal(Accessibility.Private, init.Accessibility);
        Assert.Same(declared.Body, init.Body?.Node);
        Assert.Same(declared.Expression, init.ExpressionBody?.Node);
    }

    private static Declaration Declared(string form)
    {
        return form switch
        {
            "auto" => new Declaration(true, null, null),
            "block" => new Declaration(false, BindingFragments.At<BlockNode>(), null),
            "expression" => new Declaration(false, null, BindingFragments.Expression(BindingFragments.Identifier("x"))),
            _ => throw new ArgumentException("Unknown accessor form", nameof(form)),
        };
    }

    private sealed record Declaration(bool IsAuto, BlockNode? Body, ExpressionNode? Expression);
}