using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

/// <summary>
/// An accessor's own promise replaces only its declaration's promise (purity spec Req 1.5): readers take
/// <see cref="PropertyAccessor.OwnModifiers"/> in place of the declaration's modifiers, so every other
/// modifier must be the declaration's. 'pure' is admitted on a static property, where 'local' is refused.
/// </summary>
[Trait("Tier", "1")]
public sealed class AccessorBuilderResidualDecisionTests
{
    private readonly BindingFragments f = new();

    [Fact]
    public void APurePromiseOnAStaticPropertysAccessorIsAdmittedAndKeepsThePropertysOtherModifiers()
    {
        var owner = new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Internal };

        var getter = new AccessorBuilder(f.Builder).BuildGetter(
            new PureAccessorPromiseAccessorPromiseNode(), null, new AccessorSite("P", owner, null, IsAbstract: false), HandBuiltModel.Node(30),
            isAuto: true, body: null, expression: null);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Equal(owner with { IsPure = true, IsReadonly = true }, getter.OwnModifiers);
    }
}