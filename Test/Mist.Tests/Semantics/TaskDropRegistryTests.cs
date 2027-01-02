using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class TaskDropRegistryTests
{
    private readonly Method first = Named("Same");
    private readonly Method second = Named("Same");
    private readonly Method third = Named("Same");
    private readonly TaskDropRegistry registry = new();

    [Fact]
    public void ADropIsKeptOncePerBodyAndOnlyInsideOne()
    {
        registry.RecordDrop(null);
        registry.RecordDrop(first);
        registry.RecordDrop(first);
        registry.RecordDrop(second);

        Assert.Equal([first, second], registry.Dropping);
        Assert.DoesNotContain(third, registry.Dropping);
        Assert.Empty(registry.Callers);
    }

    [Fact]
    public void ACallIsKeptOnceForItsCallerAndNamesakesStayApart()
    {
        registry.RecordCall(first, second);
        registry.RecordCall(first, second);
        registry.RecordCall(first, third);
        registry.RecordCall(second, first);

        Assert.Equal([first, second], registry.Callers);
        Assert.Equal([second, third], registry.CalleesOf(first));
        Assert.Equal([first], registry.CalleesOf(second));
        Assert.Empty(registry.Dropping);
    }

    [Fact]
    public void ACallOutsideABodyOfNoMethodOrOfItselfIsNotRecorded()
    {
        registry.RecordCall(null, first);
        registry.RecordCall(first, null);
        registry.RecordCall(null, null);
        registry.RecordCall(first, first);

        Assert.Empty(registry.Callers);
        Assert.Empty(registry.CalleesOf(first));
    }

    [Fact]
    public void AskingForAnUnknownCallerAddsNothingAndItsAnswerIsNotLive()
    {
        var unknown = registry.CalleesOf(first);

        Assert.Empty(registry.Callers);
        registry.RecordCall(first, second);

        Assert.Empty(unknown);
        Assert.Equal([second], registry.CalleesOf(first));
    }

    [Fact]
    public void AViewTakenEarlierShowsWhatIsRecordedLater()
    {
        registry.RecordCall(first, second);
        var (dropping, callers, callees) = (registry.Dropping, registry.Callers, registry.CalleesOf(first));

        registry.RecordDrop(third);
        registry.RecordCall(first, third);
        registry.RecordCall(second, third);

        Assert.Equal([third], dropping);
        Assert.Equal([first, second], callers);
        Assert.Equal([second, third], callees);
        Assert.Equal((1, 2), (dropping.Count, callees.Count));
    }

    [Fact]
    public void AnAbsorbedTrialJoinsItsParentOnceAndNeitherSeesTheOthersLaterRecords()
    {
        var trial = new TaskDropRegistry();
        registry.RecordDrop(first);
        registry.RecordCall(first, second);
        trial.RecordDrop(first);
        trial.RecordDrop(second);
        trial.RecordCall(first, third);
        trial.RecordCall(first, second);
        trial.RecordCall(third, first);

        Assert.Equal([second], registry.CalleesOf(first));
        registry.Absorb(trial);
        registry.Absorb(trial);
        registry.Absorb(registry);
        trial.RecordCall(third, second);
        trial.RecordDrop(third);
        registry.RecordCall(second, first);

        Assert.Equal([first, second], registry.Dropping);
        Assert.Equal([first, third, second], registry.Callers);
        Assert.Equal([second, third], registry.CalleesOf(first));
        Assert.Equal([first], registry.CalleesOf(third));
        Assert.Equal([first, second, third], trial.Dropping);
        Assert.Equal([first, third], trial.Callers);
        Assert.Equal([third, second], trial.CalleesOf(first));
        Assert.Equal([first, second], trial.CalleesOf(third));
    }

    [Fact]
    public void ARecordedSetAnswersTheSetQuestionsOfItsMethods()
    {
        registry.RecordDrop(first);
        registry.RecordDrop(second);
        var dropping = registry.Dropping;

        Assert.Equal((true, false), (dropping.SetEquals([second, first]), dropping.SetEquals([first])));
        Assert.Equal((true, false), (dropping.Overlaps([second, third]), dropping.Overlaps([third])));
        Assert.Equal((true, false), (dropping.IsSubsetOf([first, second]), dropping.IsSubsetOf([first, third])));
        Assert.Equal((true, false), (dropping.IsProperSubsetOf([first, second, third]), dropping.IsProperSubsetOf([first, second])));
        Assert.Equal((true, false), (dropping.IsSupersetOf([first, second]), dropping.IsSupersetOf([third])));
        Assert.Equal((true, false), (dropping.IsProperSupersetOf([first]), dropping.IsProperSupersetOf([first, second])));
    }

    private static Method Named(string name)
    {
        return new Method(name, HandBuiltModel.Class("Text"), [], default);
    }
}