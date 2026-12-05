using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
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

    [Theory]
    [InlineData(false, "MIST0186")]
    [InlineData(true, null)]
    public void TheCloneSlotSpecializedToAnOwnedTypeOwesAnOwnedReturn(bool returnsOwned, string? number)
    {
        var clonable = new AbstractType("IClonable<>", "Standard", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public,
        };
        var item = DeclarationFragments.Parameter(clonable, clonable.Scope, "T");
        clonable.MethodsList.Add(new Method("Clone", item, [], DeclarationFragments.Public) { DeclaringType = clonable });
        var motor = DeclarationTierFragments.Declared("Motor", new MemberModifiers { IsOwned = true });
        motor.BaseAbstractTypes.Add(f.Model.Interner.GetOrCreateConstructedType(clonable, [motor]));
        motor.MethodsList.Add(new Method("Clone", motor, [], DeclarationFragments.Public with { IsOwned = returnsOwned }) { DeclaringType = motor });

        var findings = f.Model.Analyze(new ConformanceAnalyzer(), types: [clonable, motor]);

        Assert.Equal(number is null ? [] : [number], findings.Select(finding => finding.Number.Value));
        Assert.All(findings, finding => Assert.Contains("'owned Motor Clone()'", finding.Message, StringComparison.Ordinal));
    }
}