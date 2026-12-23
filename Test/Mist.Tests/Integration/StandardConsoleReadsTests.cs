using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Integration;

[Trait("Tier", "3")]
public sealed class StandardConsoleReadsTests
{
    [Fact]
    public void TheRealConsoleDeclaresThatItOnlyReadsAnObjectItPrints()
    {
        var model = StandardModelProbe.Build("", out var binding);

        Assert.DoesNotContain(binding, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        var console = Assert.IsAssignableFrom<ConcreteType>(model.TypesByFQN["Standard.Console"]);
        var printing = console.MethodsList.Where(method => method.ParametersList is [{ Type: UnknownType }]).ToList();
        Assert.Equal(["Write", "WriteLine"], printing.Select(method => method.Name).Order(StringComparer.Ordinal));
        Assert.All(printing, method => Assert.True(method.ParametersList[0].Modifier.IsReadonly));
    }
}