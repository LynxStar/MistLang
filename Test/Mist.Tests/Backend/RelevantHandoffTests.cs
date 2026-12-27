using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class RelevantHandoffTests
{
    private readonly LifetimeFragments f = new();
    private readonly Parameter shared;
    private readonly Method keep;

    public RelevantHandoffTests()
    {
        shared = new Parameter("a", f.Shared);
        keep = new Method("Keep", f.Void, [new Parameter("s", f.Shared)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
    }

    [Theory]
    [InlineData("nowhere", "AtExit")]
    [InlineData("on every path", "None")]
    [InlineData("on every path, after a call that may throw", "None")]
    [InlineData("on one branch", "Guarded")]
    [InlineData("on both branches", "None")]
    [InlineData("in a loop", "Guarded")]
    [InlineData("by an early return", "Guarded")]
    [InlineData("before it is assigned again", "Guarded")]
    [InlineData("to a construction on one branch", "Guarded")]
    public void ARelevantParameterIsReleasedOnThePathsThatKeepIt(string handed, string release)
    {
        var body = HandBuiltModel.Block(Statements(handed));
        var method = f.Function("Use", body, shared);
        var released = DropInsertion.ReleasedParameters(method, body, LocalLifetimes.Plan(new FlowGraphs(), body, method));

        Assert.Equal(release, released.Count == 0 ? "None" : Assert.Single(released).Release.ToString());
        Assert.Equal(release != "None", PurityJudge.ExitDrops(new FlowGraphs(), body, method).Any(exit => exit.Name == shared.Name));
    }

    [Fact]
    public void AReleaseOnOnePathReadsTheFlagItsHandoffClears()
    {
        var method = f.Function("Use", HandBuiltModel.Block(Statements("on one branch")), shared);

        Assert.Matches(@"var (?<flag>__e\d+) = true;[\s\S]*Handed\(a, ref \k<flag>\)[\s\S]*finally\s*\{\s*if \(\k<flag>\)\s*\{\s*a\.Drop\(\);", EmittedMethod(method));
    }

    [Theory]
    [InlineData("on one branch", true)]
    [InlineData("on every path", false)]
    public void AConstructorHoldsAheadOfItsBodyWhatThatBodyMayRelease(string handed, bool held)
    {
        var type = HandBuiltModel.Class("Taker");
        var constructor = new Constructor("Taker", type, [shared], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = type,
            Body = HandBuiltModel.Block(Statements(handed)),
        };

        Assert.Equal(held ? [(shared, LifetimeRelease.AtExit)] : [], DropInsertion.ReleasedAheadOf(constructor, LifetimePlan.Empty));
    }

    private Statement[] Statements(string handed)
    {
        var hand = Run(f.Call(keep, Ref(shared)));
        return handed switch
        {
            "on every path" => [hand],
            "on every path, after a call that may throw" => [Run(f.Call(f.Risky)), hand],
            "on one branch" => [f.If(HandBuiltModel.Block(hand))],
            "on both branches" => [f.If(HandBuiltModel.Block(hand), HandBuiltModel.Block(Run(f.Call(keep, Ref(shared)))))],
            "in a loop" => [f.While(HandBuiltModel.Block(hand))],
            "by an early return" => [f.If(HandBuiltModel.Block(Return(Ref(shared))))],
            "before it is assigned again" => [hand, Run(new AssignmentExpression(HandBuiltModel.Node(), Ref(shared), f.New(2, f.Shared), f.Shared))],
            "to a construction on one branch" => [f.If(HandBuiltModel.Block(Run(new NewExpression(HandBuiltModel.Node(), f.Plain, [Ref(shared)], null, [], []))))],
            _ => [],
        };
    }
}