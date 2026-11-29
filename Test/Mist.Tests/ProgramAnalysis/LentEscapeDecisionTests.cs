using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LendFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class LentEscapeDecisionTests
{
    private readonly LendFragments f = new();

    [Theory]
    [InlineData(0, "x")]
    [InlineData(1, "rest")]
    [InlineData(2, "rest")]
    [InlineData(-1, null)]
    public void AChainArgumentIsPassedToTheChainedParameterAtItsPlace(int index, string? parameter)
    {
        var w = HandBuiltModel.Class("W");
        var rest = new Parameter("rest", f.BoxArray) { IsFlattened = true };
        var target = new Constructor("W", w, [new Parameter("x", f.Box), rest], default) { DeclaringType = w };
        Expression[] arguments = [Fresh(f.Box), Fresh(f.Box), Fresh(f.Box)];
        var constructor = Chained(HandBuiltModel.Class("W2"), target, [], arguments);
        var root = new SourceRoot(index < 0 ? Fresh(f.Box) : arguments[index], w, MistAssembly.Synthetic, constructor);

        Assert.Equal(parameter, TierAnalyzer.ChainedParameter(root)?.Name);
    }

    [Theory]
    [InlineData("lambda", true)]
    [InlineData("local function", true)]
    [InlineData("static lambda", false)]
    [InlineData("static local function", false)]
    [InlineData("closure parameter", false)]
    [InlineData("declared inside", false)]
    [InlineData("no closure", false)]
    public void AClosureCapturesWhatItReadsButDoesNotDeclare(string shape, bool captured)
    {
        var kept = new LocalVariable("kept", f.Box);
        var own = Parameter("kept", f.Box, default);
        var read = Access(Ref(shape == "closure parameter" ? own : kept), f.V);
        object root = shape switch
        {
            "lambda" or "static lambda" => f.Lambda(read, isStatic: shape == "static lambda"),
            "local function" or "static local function" or "closure parameter"
                => Local("Look", f.Int32, HandBuiltModel.Block(new ReturnStatement(read, f.Int32)), shape == "static local function", shape == "closure parameter" ? [own] : []),
            "declared inside" => Local("Look", f.Int32, HandBuiltModel.Block(Declare(kept, Fresh(f.Box)), new ReturnStatement(read, f.Int32)), isStatic: false),
            _ => Run(read),
        };

        Assert.Equal(captured, Captures.Captured(BodyWalker.DescendantsAndSelf(root)).Contains(kept));
    }

    [Theory]
    [InlineData("borrowed ref parameter", null)]
    [InlineData("ref local naming a borrowed ref parameter", null)]
    [InlineData("bare ref parameter", "in parameter 'y', which its caller holds")]
    [InlineData("ref local naming a static field", "in 'r', which refers to 'Hook.Shared'")]
    [InlineData("ref local naming a local", null)]
    [InlineData("local", null)]
    [InlineData("owned field", "in 'p.Kept'")]
    public void AStoreLetsALentValueOutOnlyWhereTheStorageOutlivesTheScope(string target, string? destination)
    {
        var shared = Member(f.Hook, "Shared", f.Hook, isStatic: true);
        var alias = new LocalVariable("r", target == "ref local naming a static field" ? f.Hook : f.Box) { IsRef = true };
        var named = new LocalVariable("n", f.Box);
        var slot = Parameter("slot", f.Box, Tier("borrowed ref"));
        Expression written = target switch
        {
            "borrowed ref parameter" => Ref(slot),
            "bare ref parameter" => Ref(Parameter("y", f.Hook, Tier("ref"))),
            "ref local naming a borrowed ref parameter" or "ref local naming a local" or "ref local naming a static field" => Ref(alias),
            "local" => Ref(named),
            _ => Access(Ref(new LocalVariable("p", f.Holder)), f.Kept),
        };

        Expression? referent(LocalVariable local)
        {
            return !ReferenceEquals(local, alias) ? null : target switch
            {
                "ref local naming a borrowed ref parameter" => Ref(slot),
                "ref local naming a static field" => Static(shared),
                _ => Ref(named),
            };
        }

        Assert.Equal(destination, OwnershipFlow.StoredIn(written, referent));
    }
}