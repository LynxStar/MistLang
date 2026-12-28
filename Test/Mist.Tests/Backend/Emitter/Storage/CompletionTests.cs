using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Storage;

[Trait("Tier", "1")]
public sealed class CompletionTests
{
    private static readonly CsNamed Task = new("System.Threading.Tasks", "Task");

    [Fact]
    public void AWaitingStructMemberCompletesOnTheReceiversStorage()
    {
        var owner = HandBuiltModel.Struct("Meter");
        var member = new Method("Bump", owner, [], default) { DeclaringType = owner };

        Assert.True(Representation.CompletesSynchronously(MethodKey.Plain(member)));
    }

    [Fact]
    public void WhenAnyYieldsTheWinnersResult()
    {
        var signature = new CsSignature(Task, "WhenAny", Task, true, [new CsArray(Task)]) { Adaptation = CallAdaptation.UnwrapWinner };
        var tasks = new CsVariable(new CsLocal("tasks", signature.Parameters[0], false));

        var call = TaskStorage.Combine(signature, tasks);

        Assert.True(call is CsCall
        {
            Target: CsMember { Name: "Unwrap" },
            Arguments: [CsCall { Target: CsMember { Name: "WhenAny" }, Arguments: [var input] }],
        } && input == tasks);
    }

    [Fact]
    public void ResultlessWhenAllWaitsBeforeProducingOneUnitPerInput()
    {
        var unit = new CsNamed("System", "ValueTuple");
        var signature = new CsSignature(Task, "WhenAll", new CsConstructed(Task, [new CsArray(unit)]), true, [new CsArray(Task)])
        {
            Adaptation = CallAdaptation.CollectResults,
        };
        var tasks = new CsVariable(new CsLocal("tasks", signature.Parameters[0], false));

        var call = Assert.IsType<CsCall>(TaskStorage.Combine(signature, tasks));

        Assert.Same(tasks, Assert.Single(call.Arguments));
        var work = Assert.IsType<CsLambda>(Assert.Single(Assert.IsType<CsNew>(call.Target).Arguments));
        Assert.True(work.Body.Statements is [
            CsEvaluate { Value: CsAwait { Work: CsCall { Target: CsMember { Name: "WhenAll" }, Arguments: [var input] } } },
            CsReturn { Value: CsNewArray { Element: var element, Size: CsMember { Name: "Length", Receiver: var counted } } }
        ] && element == unit && counted == input);
    }
}