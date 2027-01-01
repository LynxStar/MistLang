using Mist.Backends.CSharpTranspiler.AmbientProvider.Conversions;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.Backends.CSharpTranspiler.Emitter.Requests;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Backend.Emitter;

internal static class TestRequests
{
    public static BodyRequest Create(Method method, Block body, TypeSubstitution closing, LifetimePlan plan, CloneDerivation clones,
        IMistType truth, IMistType integer, object? ownedReceiver = null, LoanSources? temporaries = null,
        Func<IMistType, bool>? droppable = null, IMistType? unit = null, IMistType? receiver = null, MemberTable? writer = null,
        Func<ConcreteType, bool>? synthesizes = null)
    {
        var content = new FlowContent(CloneDerivation.Empty, closing);
        var duties = new ReleaseDuties(new FlowGraphs(), method, body, closing, plan, clones, ownedReceiver, temporaries, droppable, synthesizes, content);
        return new BodyRequest(method, body, closing, new BodyContent(content, new CompoundAssignments(), new CSharpConversions()), duties, clones, truth, integer, ownedReceiver, unit, receiver, writer);
    }
}