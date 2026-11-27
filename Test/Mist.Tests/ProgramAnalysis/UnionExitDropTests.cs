using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class UnionExitDropTests
{
    private readonly LifetimeFragments f = new();

    private Method TokenDrop => f.Token.MethodsList.Single(method => method.Name == "Drop");

    [Fact]
    public void AnAssignmentEndingATrackedValueDropsItAtTheAssignmentUnderTheHoldersName()
    {
        var u = f.Local("u", f.TokenOrText);
        var assignment = Assign(u, f.New(2));

        var replaced = Assert.Single(PurityJudge.ExitDrops(HandBuiltModel.Block(Declare(u, f.New(1)), Run(assignment)), member: null),
            exit => ReferenceEquals(exit.At, assignment.Node));

        Assert.Equal("u", replaced.Name);
        Assert.Same(TokenDrop, replaced.Drop);
    }

    [Fact]
    public void AnAssignmentEndingARelevantUnionsValueDropsItAtTheAssignment()
    {
        var r = f.Local("r", new UnionType([f.Text, f.Shared]));
        var assignment = Assign(r, f.New(2, f.Shared));

        var replaced = Assert.Single(PurityJudge.ExitDrops(HandBuiltModel.Block(Declare(r, f.New(1, f.Shared)), Run(assignment)), member: null),
            exit => ReferenceEquals(exit.At, assignment.Node));

        Assert.Equal("r", replaced.Name);
        Assert.Same(f.Shared.MethodsList.Single(), replaced.Drop);
    }

    [Fact]
    public void ATestedTemporaryIsDroppedWhereItIsMade()
    {
        var t = f.Local("t");
        var tested = f.Call(f.Making("Open", f.TokenOrText));

        var exit = Assert.Single(PurityJudge.ExitDrops(HandBuiltModel.Block(When(f.Lending(tested, t), HandBuiltModel.Block())), member: null));

        Assert.Equal("tested value", exit.Name);
        Assert.Same(tested.Node, exit.At);
        Assert.Same(TokenDrop, exit.Drop);
    }

    [Fact]
    public void AMovingPatternsVariableIsDroppedAtItsBranch()
    {
        var u = f.Local("u", f.TokenOrText);
        var t = f.Local("t");
        var then = HandBuiltModel.Block();

        var exit = Assert.Single(PurityJudge.ExitDrops(HandBuiltModel.Block(Declare(u, f.New(1)), When(f.Moving(Ref(u), t), then)), member: null),
            exit => exit.Name == "t");

        Assert.Same(then.Node, exit.At);
        Assert.Same(TokenDrop, exit.Drop);
    }
}