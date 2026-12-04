using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "3")]
public sealed class OwnedReturnConformanceTests
{
    private readonly DeclarationTierFragments f = new();

    [Theory]
    [InlineData(false, false, "MIST0186,MIST0187")]
    [InlineData(false, true, "MIST0186")]
    [InlineData(true, false, "MIST0187")]
    public void ASlotRequiresBothItsWrittenOwnedReturnAndReadonlyPromise(bool returnsOwned, bool isReadonly, string numbers)
    {
        f.Reader.MethodsList.Add(new Method("Make", f.Engine, [], DeclarationFragments.Public with { IsOwned = true, IsReadonly = true }) { DeclaringType = f.Reader });
        f.Counter.BaseAbstractTypes.Add(f.Reader);
        f.Counter.MethodsList.Add(new Method("Make", f.Engine, [], DeclarationFragments.Public with { IsOwned = returnsOwned, IsReadonly = isReadonly }) { DeclaringType = f.Counter });

        var findings = f.Model.Analyze(new ConformanceAnalyzer(), types: [f.Reader, f.Counter]);

        Assert.Equal(numbers.Split(','), findings.Select(finding => finding.Number.Value));
    }
}