using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ExitDropEndedValueTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void ADiscardedResultsEndIsAnExitDrop()
    {
        var call = f.Call(f.Make);

        var exit = Assert.Single(PurityJudge.ExitDrops(HandBuiltModel.Block(Run(call)), member: null));

        Assert.Same(f.Token.MethodsList.Single(method => method.Name == "Drop"), exit.Drop);
        Assert.Same(call.Node, exit.At);
    }

    [Fact]
    public void AMovingPatternsBindingReleaseIsAnExitDrop()
    {
        var source = f.Local("source", f.Optional(f.Token), OwnershipKind.Owned);
        var binding = f.Local("binding", f.Token, OwnershipKind.Owned);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Token, binding) { MovesScrutinee = true };
        var test = new IsPatternExpression(HandBuiltModel.Node(), Ref(source), pattern, f.Boolean);
        var body = HandBuiltModel.Block(Declare(source, f.New(1)), new IfStatement(test, HandBuiltModel.Block(), null));

        var exits = PurityJudge.ExitDrops(body, member: null).ToList();

        Assert.Contains(exits, exit => exit.Name == "binding" && ReferenceEquals(exit.At, pattern.Node));
    }
}