using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model;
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
    [InlineData(3, "rest")]
    public void AChainArgumentIsPassedToTheChainedParameterAtItsPlace(int index, string? parameter)
    {
        var w = HandBuiltModel.Class("W");
        var rest = new Parameter("rest", f.BoxArray) { IsFlattened = true };
        var target = new Constructor("W", w, [new Parameter("x", f.Box), rest], default) { DeclaringType = w };
        Assert.Equal(parameter, CallArguments.ParameterAt(target.ParametersList, index)?.Name);
    }

    [Theory]
    [InlineData("outer name", false)]
    [InlineData("nested function parameter", true)]
    [InlineData("closure parameter", true)]
    [InlineData("declared inside", true)]
    public void AClosureOnlyOwnsNamesDeclaredInItsScope(string shape, bool owns)
    {
        var name = new LocalVariable("name", f.Box);
        var read = Ref(name);
        LocalVariable[] parameters = shape == "closure parameter" ? [name] : [];
        object[] nodes = shape switch
        {
            "declared inside" => [Declare(name, Fresh(f.Box)), read],
            "nested function parameter" => [Local("Look", f.Box, HandBuiltModel.Block(new ReturnStatement(read, f.Box)), isStatic: false, [name]), read],
            _ => [read],
        };

        Assert.Equal(owns, Captures.OwnNames(parameters, nodes).Contains(name));
    }

    [Theory]
    [InlineData("static lambda")]
    [InlineData("static local function")]
    [InlineData("no closure")]
    public void NoncapturingShapesHaveNoCaptureScope(string shape)
    {
        var read = Access(Ref(new LocalVariable("name", f.Box)), f.V);
        object root = shape switch
        {
            "static lambda" => f.Lambda(read, isStatic: true),
            "static local function" => Local("Look", f.Int32, HandBuiltModel.Block(new ReturnStatement(read, f.Int32)), isStatic: true),
            _ => Run(read),
        };

        Assert.Null(Captures.Of(root));
    }
}