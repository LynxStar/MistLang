using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationTierFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class OrdinaryBaseDecisionTests
{
    private readonly DeclarationTierFragments f = new();

    [Theory]
    [InlineData("owned")]
    [InlineData("linear")]
    [InlineData("affine")]
    public void AnOwnedTypeNamingAnOrdinaryBaseIsRefused(string modifier)
    {
        var turbo = Declared("Turbo", modifier switch
        {
            "owned" => new MemberModifiers { IsOwned = true },
            "linear" => new MemberModifiers { Discipline = SubstructuralDiscipline.Linear },
            _ => new MemberModifiers { Discipline = SubstructuralDiscipline.Affine },
        });
        turbo.BaseType = f.Counter;

        Assert.Same(f.Counter, DeclarationTiers.OrdinaryBase(turbo, f.Clones));
    }

    [Fact]
    public void OnlyTheTopmostOwnedTypeOfAChainIsRefused()
    {
        var turbo = Declared("Turbo", new MemberModifiers { IsOwned = true });
        turbo.BaseType = f.Counter;
        var racer = Declared("Racer", default);
        racer.BaseType = turbo;

        Assert.Same(f.Counter, DeclarationTiers.OrdinaryBase(turbo, f.Clones));
        Assert.Null(DeclarationTiers.OrdinaryBase(racer, f.Clones));
    }

    [Theory]
    [InlineData("owned base")]
    [InlineData("unmarked subclass")]
    [InlineData("ordinary subclass of an ordinary base")]
    [InlineData("no base")]
    public void AnOwnedBaseOrAnOrdinaryTypeIsAdmitted(string shape)
    {
        var type = Declared("Sub", shape == "ordinary subclass of an ordinary base" ? default : new MemberModifiers { IsOwned = shape != "unmarked subclass" });
        type.BaseType = shape switch
        {
            "owned base" or "unmarked subclass" => f.Engine,
            "ordinary subclass of an ordinary base" => f.Counter,
            _ => null,
        };

        Assert.Null(DeclarationTiers.OrdinaryBase(type, f.Clones));
    }

    [Theory]
    [InlineData("ordinary", false)]
    [InlineData("owned", true)]
    [InlineData("linear", true)]
    [InlineData("unmarked subclass of an owned type", true)]
    public void AFieldMarkedOwnedIsOwnedOnlyOnAnOwnedDeclaringType(string declaring, bool owned)
    {
        var holder = Declared("Holder", declaring switch
        {
            "owned" => new MemberModifiers { IsOwned = true },
            "linear" => new MemberModifiers { Discipline = SubstructuralDiscipline.Linear },
            _ => default,
        });
        holder.BaseType = declaring == "unmarked subclass of an owned type" ? f.Engine : null;
        var field = new Field("Part", f.Counter, OwnershipKind.Owned, default) { DeclaringType = holder };

        Assert.Equal(owned, OwnedProvenance.IsOwned(field));
    }
}