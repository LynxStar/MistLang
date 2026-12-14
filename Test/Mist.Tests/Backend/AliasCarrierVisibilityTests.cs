using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class AliasCarrierVisibilityTests
{
    [Theory]
    [InlineData(Accessibility.Internal, false)]
    [InlineData(Accessibility.Public, true)]
    public void CarrierFollowsTheResolvedAliasTargetVisibility(Accessibility payloadAccessibility, bool expectedPublic)
    {
        var outer = new ClassType("Outer<>", "Probe", parentScope: null, declaringType: null, declarationNode: null)
        {
            Modifiers = new() { Accessibility = Accessibility.Public },
        };
        outer.TypeParametersList.Add(new TypeParameter("T", 0, outer.Scope, outer));

        var payload = new ClassType("Payload", "Probe", parentScope: null, declaringType: null, declarationNode: null)
        {
            Modifiers = new() { Accessibility = payloadAccessibility },
        };
        var alias = new TypeAlias("Alias<>", "Probe", outer.Scope, outer, declarationNode: null!)
        {
            AliasedType = payload,
            Modifiers = new() { Accessibility = Accessibility.Internal },
        };
        alias.TypeParametersList.Add(new TypeParameter("U", 0, alias.Scope, alias));

        var publicArgument = new ClassType("PublicArgument", "Probe", parentScope: null, declaringType: null, declarationNode: null)
        {
            Modifiers = new() { Accessibility = Accessibility.Public },
        };
        var enclosing = new ConstructedType(outer, [publicArgument]);
        var aliasedPayload = new ConstructedType(alias, [publicArgument], enclosing);
        var union = new UnionType([aliasedPayload, publicArgument]);

        Assert.Equal(expectedPublic, CarrierVisibility.IsPublic(union));
    }
}