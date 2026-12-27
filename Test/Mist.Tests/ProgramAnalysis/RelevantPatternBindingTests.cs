using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class RelevantPatternBindingTests
{
    [Theory]
    [InlineData("call", true)]
    [InlineData("func", true)]
    [InlineData("capture", true)]
    [InlineData("property", true)]
    [InlineData("variable", false)]
    [InlineData("ref return", false)]
    [InlineData("unbound", false)]
    [InlineData("ordinary", false)]
    public void APatternReleasesOnlyANamedRelevantBindingOfAByValueCall(string input, bool releases)
    {
        var f = new LifetimeFragments();
        var type = input == "ordinary" ? f.Plain : f.Shared;
        var producer = new Method("Produce", type, [], new MemberModifiers { IsStatic = true, IsRef = input == "ref return" });
        var local = f.Local("value", type);
        Expression subject = input switch
        {
            "variable" => Ref(local),
            "func" => new InvocationExpression(HandBuiltModel.Node(), Ref(f.Local("produce", f.Model.Interner.GetOrCreateFunctionType([], type))), [], type, null, []),
            _ => f.Call(producer),
        };
        var node = HandBuiltModel.Node();
        Pattern pattern = input switch
        {
            "capture" => new CatchAllPattern(node, type, local),
            "property" => new PropertyPattern(node, type, [], local),
            _ => new TypeTestPattern(node, type, input == "unbound" ? null : local),
        };

        Assert.Same(releases ? pattern : null, PatternBindings.ReleasingCallBinding(new FlowGraphs(), pattern, subject));
    }

    [Theory]
    [InlineData("Task<>", true)]
    [InlineData("ValueTask<>", false)]
    public void TaskPatternsUseRelevantCleanupOnlyForTheSharedTask(string name, bool releases)
    {
        var f = new LifetimeFragments();
        var type = new ConstructedType(f.Model.Type(name), [f.Int32]);
        var producer = new Method("Produce", type, [], new MemberModifiers { IsStatic = true });
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), type, f.Local("task", type));

        Assert.Same(releases ? pattern : null, PatternBindings.ReleasingCallBinding(new FlowGraphs(), pattern, f.Call(producer)));
    }
}