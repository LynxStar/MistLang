using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A temporary scrutinee no arm binds ends at the switch's exit (ownership-v3 Requirement 10.6), so its Drop is a
/// call the enclosing readonly member makes (readonly-contexts Requirement 11.7).
/// </summary>
[Trait("Tier", "2")]
public sealed class ReadonlyHeldScrutineeExitTests
{
    private const string Refused = "MIST0257: Cannot call 'Drop' from readonly method 'Peek': it is not readonly. A non-readonly call requires a local member on an owned receiver.";

    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("call", "type-test")]
    [InlineData("call", "discard")]
    [InlineData("selection", "type-test")]
    public void AnUnboundTemporaryScrutineesDropIsOneExitDropAtTheScrutinee(string scrutinee, string arm)
    {
        var choice = Choose(scrutinee, arm);

        var exit = Assert.Single(PurityJudge.ExitDropEffects(HandBuiltModel.Block(Return(choice)), member: null));

        Assert.Equal("matched temporary", exit.Name);
        Assert.Same(choice.Scrutinee.Node, exit.At);
    }

    [Theory]
    [InlineData("call", "binding")]
    [InlineData("local", "type-test")]
    public void AScrutineeAnArmTakesOrALocalOwnsIsNotEndedByTheSwitchItself(string scrutinee, string arm)
    {
        var choice = Choose(scrutinee, arm);

        var exits = PurityJudge.ExitDropEffects(HandBuiltModel.Block(Return(choice)), member: null);

        Assert.DoesNotContain(exits, exit => ReferenceEquals(exit.At, choice.Scrutinee.Node));
    }

    [Theory]
    [InlineData("type-test")]
    [InlineData("binding")]
    public void AReadonlyMemberIsRefusedOnceForTheScrutineeItsSwitchEnds(string arm)
    {
        Assert.Equal([Refused], Reported(arm, isReadonly: true));
        Assert.Empty(Reported(arm, isReadonly: false));
    }

    private List<string> Reported(string arm, bool isReadonly)
    {
        var peek = new Method("Peek", f.Int32, [], new MemberModifiers { IsReadonly = isReadonly })
        {
            Body = HandBuiltModel.Block(Return(Choose("call", arm))),
            DeclaringType = f.Box,
        };

        return [.. f.Model.Analyze(new ReadonlyAnalyzer(), peek.Body, owner: f.Box, member: peek).Select(finding => $"{finding.Number.Value}: {finding.Message}")];
    }

    private SwitchExpression Choose(string scrutinee, string arm)
    {
        var make = new Method("Make", f.Token, [], new MemberModifiers { IsStatic = true, IsReadonly = true }) { DeclaringType = f.Sink };
        var matched = scrutinee switch
        {
            "selection" => f.Selected("switch", f.Call(make), f.Call(make)),
            "local" => Ref(f.Local("source", f.Token, OwnershipKind.Owned)),
            _ => f.Call(make),
        };
        Pattern first = arm switch
        {
            "discard" => new CatchAllPattern(HandBuiltModel.Node(), f.Token, null),
            "binding" => new CatchAllPattern(HandBuiltModel.Node(), f.Token, f.Local("bound")),
            _ => new TypeTestPattern(HandBuiltModel.Node(), f.Token, null),
        };

        return new SwitchExpression(HandBuiltModel.Node(), matched,
            [
                new SwitchArm(HandBuiltModel.Node(), first, null, HandBuiltModel.Literal(f.Int32, 1L)),
                new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Token, null), null, HandBuiltModel.Literal(f.Int32, 0L)),
            ], f.Int32);
    }
}