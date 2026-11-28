using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class LentLocationEmissionTests
{
    [Theory]
    [InlineData("linear struct", "borrowed", "scoped ref ", "ref ")]
    [InlineData("linear type parameter", "borrowed", "scoped ref ", "ref ")]
    [InlineData("owned struct", "borrowed", "", "")]
    [InlineData("linear struct", "frozen", "", "")]
    public void AParameterLentByLocationIsAScopedRefTakenWithRef(string type, string tier, string declared, string passed)
    {
        var parameter = LendingConventionTests.Declared(LendingConventionTests.Type(type), tier);
        var byValue = ParameterEmitter.Emit([LendingConventionTests.Declared(LendingConventionTests.Type(type), "frozen")], new DiagnosticBag());

        Assert.Equal(declared + byValue, ParameterEmitter.Emit([parameter], new DiagnosticBag()));
        Assert.Equal(passed, ArgumentKeywords.For(parameter));
    }

    [Fact]
    public void TheOwnershipRuntimeLendsAValueByItsTemporaryAndAnOpenOwnedValueThroughItsClosingsCopy()
    {
        var writer = new CSharpWriter();
        LifetimeLowering.Emit(writer);
        var text = writer.ToString();

        Assert.Contains("public static ref T Lent<T>(ref T slot, T value, scoped ref bool owned) where T : allows ref struct", text, StringComparison.Ordinal);
        Assert.Contains("public static ref T Lent<T>(ref T slot, T value) where T : allows ref struct", text, StringComparison.Ordinal);
        Assert.Contains("public static T LendCopy<T>(T value)", text, StringComparison.Ordinal);
        Assert.Contains($"typeof(T).GetMethod(\"{StructCopyEmitter.MethodName}\"", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("linear struct", "borrowed", false)]
    [InlineData("linear struct", "frozen", true)]
    [InlineData("owned struct", "borrowed", true)]
    public void AMemberTakingALocationCompletesItsTasksWithoutAnAwait(string type, string tier, bool awaits)
    {
        var method = new Method("Punch", LendingConventionTests.Type(type), [LendingConventionTests.Declared(LendingConventionTests.Type(type), tier)], DeclarationFragments.Public)
        {
            DeclaringType = HandBuiltModel.OwnedClass("Ops"),
            Body = HandBuiltModel.Block(),
        };

        Assert.Equal(awaits, TaskReleases.CanAwait(method));
    }
}