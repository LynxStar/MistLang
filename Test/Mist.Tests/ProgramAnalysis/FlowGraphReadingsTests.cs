using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class FlowGraphReadingsTests
{
    private readonly CheckFragments c = new();

    [Fact]
    public void ACompileSurveysABodyOnceAndOutsideACompileNoSurveyIsKept()
    {
        var body = HandBuiltModel.Block();
        OriginSurvey first;

        var graphs = new FlowGraphs(c.U.F.Model.Model);
        first = graphs.SurveyOf(body, isClosure: false);

        Assert.Same(first, graphs.SurveyOf(body, isClosure: false));
        Assert.NotSame(first, graphs.SurveyOf(body, isClosure: true));
        Assert.NotSame(first, graphs.SurveyOf(HandBuiltModel.Block(), isClosure: false));

        var other = new FlowGraphs(new HandBuiltModel().Model);
        Assert.NotSame(first, other.SurveyOf(body, isClosure: false));

        var detached = new FlowGraphs();
        Assert.NotSame(detached.SurveyOf(body, isClosure: false), detached.SurveyOf(body, isClosure: false));
    }

    [Fact]
    public void ExitDropsFoundWhileTheOwnershipCheckIsBeingMadeAreFoundAgainWithItsAnswers()
    {
        var body = HandBuiltModel.Block();
        var graphs = new FlowGraphs(c.U.F.Model.Model);
        var declared = graphs.WithOwnership(OwnershipReading.Declared);
        List<string> during = [];

        _ = graphs.Checked(() =>
        {
            during = [.. Names(declared, body, null, "during"), .. Names(declared, body, null, "again")];
            return c.Results(_ => Promise.None);
        });

        Assert.Equal(["during", "during"], during);
        Assert.Equal(["after"], Names(graphs, body, null, "after"));
        Assert.Equal(["after"], Names(graphs, body, null, "later"));
        Assert.Equal(["during"], Names(graphs.WithOwnership(OwnershipReading.Declared), body, null, "later"));
        Assert.Same(graphs.GraphOf(body), declared.GraphOf(body));
    }

    [Fact]
    public void ExitDropsAreKeptForTheMemberTheyWereFoundForAndOnlyInsideACompile()
    {
        var body = HandBuiltModel.Block();
        var member = new object();

        var graphs = new FlowGraphs(c.U.F.Model.Model);
        Assert.Equal(["none"], Names(graphs, body, null, "none"));
        Assert.Equal(["member"], Names(graphs, body, member, "member"));
        Assert.Equal(["none"], Names(graphs, body, null, "other"));

        var detached = new FlowGraphs();
        Assert.Equal(["first"], Names(detached, body, null, "first"));
        Assert.Equal(["second"], Names(detached, body, null, "second"));
    }

    [Fact]
    public void WhetherATypeSynthesizesADropIsDecidedOncePerCompileAndOutsideACompileOnEveryAsk()
    {
        var held = HandBuiltModel.Struct("Held");
        var holder = HandBuiltModel.Struct("Holder");
        held.Modifiers = holder.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        holder.FieldsList.Add(new Field("held", held, OwnershipKind.Unrestricted, default) { DeclaringType = holder });

        var graphs = new FlowGraphs(c.U.F.Model.Model);
        Assert.False(LocalLifetimes.IsTracked(graphs, holder));
        held.MethodsList.Add(new Method("Drop", new HandBuiltModel().Type("Void"), [], default) { DeclaringType = held });
        Assert.False(graphs.SynthesizesDrop(holder));

        var other = new FlowGraphs(new HandBuiltModel().Model);
        Assert.True(other.SynthesizesDrop(holder));

        var detached = new FlowGraphs();
        Assert.True(detached.SynthesizesDrop(holder));
        held.MethodsList.Clear();
        Assert.False(detached.SynthesizesDrop(holder));
    }

    [Fact]
    public void AReplayedSequenceIsWorkedOutOnceAndNoFurtherThanAsked()
    {
        var made = new List<int>();
        var replayed = new Replayed<int>(Enumerable.Range(1, 3).Select(value =>
        {
            made.Add(value);
            return value;
        }));

        Assert.Empty(made);
        Assert.Equal(1, replayed.First());
        Assert.Equal([1], made);
        Assert.Equal([1, 2], replayed.Take(2));
        Assert.Equal([1, 2], made);
        Assert.Equal([1, 2, 3], replayed);
        Assert.Equal([1, 2, 3], replayed);
        Assert.Equal([1, 2, 3], made);
    }

    private static IEnumerable<string> Names(FlowGraphs graphs, object body, object? member, string name)
    {
        var drop = new Method("Drop", new HandBuiltModel().Type("Void"), [], default);
        return graphs.ExitsOf(body, member, _ => [new ExitDrop(body, name, drop, HandBuiltModel.Node(), IsAwait: false)]).Select(found => found.Name).ToList();
    }
}