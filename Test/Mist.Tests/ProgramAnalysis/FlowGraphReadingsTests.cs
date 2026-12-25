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

        using(FlowGraphs.Enter(c.U.F.Model.Model))
        {
            first = FlowGraphs.Shared.SurveyOf(body, isClosure: false);

            Assert.Same(first, FlowGraphs.Shared.SurveyOf(body, isClosure: false));
            Assert.NotSame(first, FlowGraphs.Shared.SurveyOf(body, isClosure: true));
            Assert.NotSame(first, FlowGraphs.Shared.SurveyOf(HandBuiltModel.Block(), isClosure: false));
        }

        using(FlowGraphs.Enter(new HandBuiltModel().Model))
        {
            Assert.NotSame(first, FlowGraphs.Shared.SurveyOf(body, isClosure: false));
        }

        Assert.NotSame(FlowGraphs.Shared.SurveyOf(body, isClosure: false), FlowGraphs.Shared.SurveyOf(body, isClosure: false));
    }

    [Fact]
    public void ExitDropsFoundWhileTheOwnershipCheckIsBeingMadeAreFoundAgainWithItsAnswers()
    {
        var body = HandBuiltModel.Block();
        using var graphs = FlowGraphs.Enter(c.U.F.Model.Model);
        List<string> during = [];

        _ = FlowGraphs.Shared.Checked(() =>
        {
            during = [.. Names(body, null, "during"), .. Names(body, null, "again")];
            return c.Results(_ => Promise.None);
        });

        Assert.Equal(["during", "during"], during);
        Assert.Equal(["after"], Names(body, null, "after"));
        Assert.Equal(["after"], Names(body, null, "later"));
    }

    [Fact]
    public void ExitDropsAreKeptForTheMemberTheyWereFoundForAndOnlyInsideACompile()
    {
        var body = HandBuiltModel.Block();
        var member = new object();

        using(FlowGraphs.Enter(c.U.F.Model.Model))
        {
            Assert.Equal(["none"], Names(body, null, "none"));
            Assert.Equal(["member"], Names(body, member, "member"));
            Assert.Equal(["none"], Names(body, null, "other"));
        }

        Assert.Equal(["first"], Names(body, null, "first"));
        Assert.Equal(["second"], Names(body, null, "second"));
    }

    [Fact]
    public void WhetherATypeSynthesizesADropIsDecidedOncePerCompileAndOutsideACompileOnEveryAsk()
    {
        var held = HandBuiltModel.Struct("Held");
        var holder = HandBuiltModel.Struct("Holder");
        held.Modifiers = holder.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        holder.FieldsList.Add(new Field("held", held, OwnershipKind.Unrestricted, default) { DeclaringType = holder });

        using(FlowGraphs.Enter(c.U.F.Model.Model))
        {
            Assert.False(LocalLifetimes.IsTracked(holder));
            held.MethodsList.Add(new Method("Drop", new HandBuiltModel().Type("Void"), [], default) { DeclaringType = held });
            Assert.False(FlowGraphs.Shared.SynthesizesDrop(holder));
        }

        using(FlowGraphs.Enter(new HandBuiltModel().Model))
        {
            Assert.True(FlowGraphs.Shared.SynthesizesDrop(holder));
        }

        Assert.True(FlowGraphs.Shared.SynthesizesDrop(holder));
        held.MethodsList.Clear();
        Assert.False(FlowGraphs.Shared.SynthesizesDrop(holder));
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

    private static IEnumerable<string> Names(object body, object? member, string name)
    {
        var drop = new Method("Drop", new HandBuiltModel().Type("Void"), [], default);
        return FlowGraphs.Shared.ExitsOf(body, member, [new ExitDrop(name, drop, HandBuiltModel.Node(), IsAwait: false)]).Select(found => found.Name).ToList();
    }
}