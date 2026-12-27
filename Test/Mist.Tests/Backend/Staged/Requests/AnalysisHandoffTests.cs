using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Requests;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.ProgramModel.Model;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Staged.Requests;

[Trait("Tier", "1")]
public sealed class AnalysisHandoffTests
{
    [Fact]
    public void BodyRequestsIdentifyMissingBodiesBeforeAskingForAPlan()
    {
        var input = new AnalysisHandoff(new());
        var member = new Method("Missing", HandBuiltModel.Class("Owner"), [], default);

        var error = Assert.Throws<UnsupportedConstructException>(() => input.Request(member, TypeSubstitution.Empty));
        Assert.Contains("bodyless member Missing", error.Message);
    }
}