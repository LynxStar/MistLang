using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

/// <summary>
/// What the binder records about a local's tier: the one the declaration wrote, apart from the one a promotion gives it.
/// </summary>
[Trait("Tier", "3")]
public sealed class WrittenOwnershipBindingTests : ProgramModelProbe
{
    public WrittenOwnershipBindingTests()
        : base("MistWrittenOwnershipBinding_")
    {
    }

    protected override string Fixtures { get; } = """
        public owned class Engine
        {
            public int Rpm;
            public Engine(int rpm) { this.Rpm = rpm; }
        }
        """;

    protected override string Preamble { get; } = "";

    [Theory]
    [InlineData("owned Engine e;", OwnershipKind.Owned)]
    [InlineData("owned var o = new Engine(1); frozen Engine e = o;", OwnershipKind.Frozen)]
    [InlineData("owned Engine? h = new Engine(1); owned var e := h;", OwnershipKind.Owned)]
    public void EachLocalDeclarationRecordsTheTierItWroteAndWhereItWroteIt(string statements, OwnershipKind written)
    {
        var local = BodyIn(statements).Statements.OfType<LocalDeclarationStatement>().Last().Local;

        Assert.Equal(written, local.WrittenOwnership);
        Assert.Equal(written, local.Ownership);
        Assert.NotNull(local.DeclarationNode);
    }

    [Fact]
    public void APromotedResultLocalRecordsThatItWroteNoTier()
    {
        var model = BuildModel(
            "var r = Shop.Make();", "public class Shop { public static owned Standard.Result<Engine, int> Make() { return new Standard.Result<Engine, int>(); } }", "", out _,
            referenced: "namespace Standard; public class Result<T, E> { }");
        var run = Assert.IsType<ClassType>(model.TypesByFQN["Probe.Probe"]).MethodsList.Single(method => method.Name == "Run");

        var local = run.Body!.Statements.OfType<LocalDeclarationStatement>().Single().Local;

        Assert.Equal(OwnershipKind.Owned, local.Ownership);
        Assert.Equal(OwnershipKind.Unrestricted, local.WrittenOwnership);
    }
}