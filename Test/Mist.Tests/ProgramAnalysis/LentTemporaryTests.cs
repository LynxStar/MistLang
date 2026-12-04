using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class LentTemporaryTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("frozen-argument")]
    [InlineData("receiver")]
    public void AReplacedOutValueThatIsOnlyLentIsHeldUntilTheStatementEnds(string use)
    {
        var replace = new ReplaceExpression(HandBuiltModel.Node(), Ref(f.Local("slot")), f.New(1), f.Token);
        var statement = Run(use == "receiver" ? f.CallOn(replace, conditional: false) : f.Call(f.Peek, replace));

        Assert.Contains(replace, LentValues.Once(statement));
    }

    [Fact]
    public void AFreshReceiverOfItsOwnDropIsNotHeld()
    {
        var made = f.New(1);

        Assert.DoesNotContain(made, LentValues.Once(Run(DropOf(made))));
    }
}