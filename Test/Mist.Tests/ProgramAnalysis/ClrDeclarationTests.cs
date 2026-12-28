using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ClrDeclarationTests
{
    [Theory]
    [InlineData("System", "FlagsAttribute", MistAssemblyKind.Ambient, true, "A Mist enum")]
    [InlineData("System", "FlagsAttribute", MistAssemblyKind.Ambient, false, "This declaration")]
    [InlineData("System", "FlagsAttribute", MistAssemblyKind.Self, true, null)]
    [InlineData("Other", "FlagsAttribute", MistAssemblyKind.Ambient, false, null)]
    [InlineData("System", "ObsoleteAttribute", MistAssemblyKind.Ambient, false, null)]
    public void OnlyTheClrFlagsMarkerIsRefused(string space, string name, MistAssemblyKind kind, bool onEnum, string? expected)
    {
        var type = new ClassType(name, space, new Scope(null), null, null) { Assembly = new MistAssembly("Library", kind) };
        var attribute = new DeclaredAttribute(HandBuiltModel.Node(), type, [], []);

        Assert.Equal(expected, ClrDeclarationAnalyzer.FlagsTarget(attribute, onEnum));
    }

    [Theory]
    [InlineData(MistAssemblyKind.Self, false)]
    [InlineData(MistAssemblyKind.Reference, false)]
    [InlineData(MistAssemblyKind.Standard, false)]
    [InlineData(MistAssemblyKind.Ambient, true)]
    public void AWithBlockCanAdaptMistSourceAcrossProjects(MistAssemblyKind kind, bool refused)
    {
        var target = HandBuiltModel.Class("Target");
        target.Assembly = new MistAssembly("Library", kind);
        var contract = new AbstractType("Contract", "Probe", new Scope(null), null, null);
        var conformance = new ConformanceDeclaration(target, contract, "Probe", [], [], HandBuiltModel.Node());

        Assert.Equal(refused, ClrDeclarationAnalyzer.ForeignTarget(conformance));
    }
}
