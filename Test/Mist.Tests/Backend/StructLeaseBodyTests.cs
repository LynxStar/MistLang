using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class StructLeaseBodyTests
{
    [Theory]
    [InlineData("Borrowed", true)]
    [InlineData("ReadonlyRef", true)]
    [InlineData("Frozen", false)]
    [InlineData("Owner", false)]
    public void ABlockUsesTheDeclarationDecisionToFindItsLocationLeases(string tier, bool expected)
    {
        var declaration = Declare();
        var body = HandBuiltModel.Block(HandBuiltModel.Block(declaration));
        var tiers = Tiers(declaration, Enum.Parse<Holder>(tier));

        Assert.Equal(expected, StructLeases.RequiresLocation(body, tiers));
    }

    [Fact]
    public void ALocalFunctionsLeaseBelongsToItsOwnBody()
    {
        var declaration = Declare();
        var nestedBody = HandBuiltModel.Block(declaration);
        var function = new Method("Nested", new HandBuiltModel().Type("Void"), [], default) { Body = nestedBody };
        var enclosingBody = HandBuiltModel.Block(new LocalFunctionStatement(function, []));
        var tiers = Tiers(declaration, Holder.Borrowed);

        Assert.False(StructLeases.RequiresLocation(enclosingBody, tiers));
        Assert.True(StructLeases.RequiresLocation(nestedBody, tiers));
    }

    private static LocalDeclarationStatement Declare()
    {
        var type = LendingConventionTests.Type("linear struct");
        var lender = CloneFragments.Ref(new LocalVariable("lender", type));
        return new LocalDeclarationStatement(new LocalVariable("lease", type) { InfersOwnership = true }, lender);
    }

    private static LocalTiers Tiers(LocalDeclarationStatement declaration, Holder holder)
    {
        return new LocalTiers(asked => ReferenceEquals(asked, declaration.Local) ? holder : null, _ => null);
    }
}