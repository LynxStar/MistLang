using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.Backends.CSharpTranspiler.Staged.Requests;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Staged.Requests;

[Trait("Tier", "1")]
public sealed class AnalysisHandoffTests
{
    [Fact]
    public void BodyRequestsIdentifyMissingBodiesBeforeAskingForAPlan()
    {
        var model = new HandBuiltModel().Model;
        var input = new AnalysisHandoff(model, new ProgramFacts(model, new FlowGraphs(model), new SlotRefinements()));
        var member = new Method("Missing", HandBuiltModel.Class("Owner"), [], default);

        var error = Assert.Throws<UnsupportedConstructException>(() => input.Request(member, TypeSubstitution.Empty));
        Assert.Contains("bodyless member Missing", error.Message);
    }
}