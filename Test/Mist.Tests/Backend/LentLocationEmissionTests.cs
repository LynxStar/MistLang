using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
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

        Assert.StartsWith(declared, ParameterEmitter.Emit([parameter], new DiagnosticBag()), StringComparison.Ordinal);
        Assert.Equal(declared.Length == 0, !ParameterEmitter.Emit([parameter], new DiagnosticBag()).Contains("ref ", StringComparison.Ordinal));
        Assert.Equal(passed, ArgumentKeywords.For(parameter));
    }
}