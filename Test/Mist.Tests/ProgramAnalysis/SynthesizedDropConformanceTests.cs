using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationTierFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "3")]
public sealed class SynthesizedDropConformanceTests
{
    private readonly DeclarationTierFragments f = new();

    [Theory]
    [InlineData("synthetic", null)]
    [InlineData("overload", "MIST0184")]
    [InlineData("different result", "MIST0184")]
    [InlineData("different passing", "MIST0184")]
    public void OnlyACompatibleDropFillsTheSlot(string shape, string? expected)
    {
        var holder = Declared("Holder", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        var modifiers = DeclarationFragments.Public with { IsRef = shape == "different passing" };
        f.Reader.MethodsList.Add(new Method("Drop", shape == "different result" ? f.Int32 : f.Void, [], modifiers) { DeclaringType = f.Reader });
        holder.BaseAbstractTypes.Add(f.Reader);

        if(shape == "overload")
        {
            holder.MethodsList.Add(new Method("Drop", f.Void, [new Parameter("n", f.Int32)], DeclarationFragments.Public) { DeclaringType = holder });
        }
        else
        {
            f.Token.MethodsList.Add(new Method("Drop", f.Void, [], DeclarationFragments.Public) { DeclaringType = f.Token });
            _ = Hold(holder, "Item", f.Token);
        }

        var findings = f.Model.Analyze(new ConformanceAnalyzer(), types: [f.Reader, holder, f.Token]);

        if(expected is null)
        {
            Assert.Empty(findings);
        }
        else
        {
            Assert.Equal(expected, Assert.Single(findings).Number.Value);
        }
    }
}