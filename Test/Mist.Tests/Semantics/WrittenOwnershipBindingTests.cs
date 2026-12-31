using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class WrittenOwnershipBindingTests
{
    private readonly CallFragments calls = new();
    private readonly ClassType engine;

    public WrittenOwnershipBindingTests()
    {
        engine = calls.Class("Engine");
        engine.Modifiers = DeclarationFragments.Public with { IsOwned = true };
        _ = CallFragments.Constructor(engine, calls.Int);
    }

    [Theory]
    [InlineData("owned Engine e;", OwnershipKind.Owned)]
    [InlineData("owned var o = new Engine(1); frozen Engine e = o;", OwnershipKind.Frozen)]
    public void EachLocalDeclarationRecordsTheTierItWroteAndWhereItWroteIt(string statements, OwnershipKind written)
    {
        var local = calls.Fragment.BindStatements(statements).Statements.OfType<LocalDeclarationStatement>().Last().Local;

        Assert.Equal(written, local.WrittenOwnership);
        Assert.NotNull(local.DeclarationNode);
    }

    [Fact]
    public void APromotedResultLocalRecordsThatItWroteNoTier()
    {
        var result = new ResultModel().Result(engine, calls.Int);
        var shop = calls.Class("Shop");
        shop.MethodsList.Add(new Method("Make", result, [], DeclarationFragments.Public with { IsStatic = true, IsOwned = true })
        {
            DeclaringType = shop,
        });

        var local = Assert.IsType<LocalDeclarationStatement>(calls.Fragment.BindStatement("var r = Shop.Make();")).Local;

        Assert.Equal(OwnershipKind.Owned, local.Ownership);
        Assert.Equal(OwnershipKind.Unrestricted, local.WrittenOwnership);
    }
}