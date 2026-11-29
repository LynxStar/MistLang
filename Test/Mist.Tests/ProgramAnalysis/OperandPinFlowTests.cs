using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// An operand already evaluated for a call is pinned until the call runs (ownership-v3 Requirement 7), so a later operand
/// that writes or replaces the pinned place, directly or through a <c>ref</c> local naming it, is refused, as is a later
/// argument of a construction that moves its holder; a sibling place stays free.
/// </summary>
[Trait("Tier", "2")]
public sealed class OperandPinFlowTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly Method look;
    private readonly Method num;
    private readonly Method count;
    private readonly LocalVariable r;

    public OperandPinFlowTests()
    {
        look = Static("Look", f.Int32, Tiered("e", f.Engine, OwnershipKind.Frozen), Tiered("n", f.Int32, OwnershipKind.Unrestricted));
        num = Static("Num", f.Int32, Tiered("e", f.Engine, OwnershipKind.Frozen));
        count = Static("Count", f.Int32, Tiered("n", f.Int32, OwnershipKind.Unrestricted));
        r = Local("r", f.Rig);
    }

    [Theory]
    [InlineData("replaced")]
    [InlineData("assigned")]
    public void APinnedPlaceIsNotWrittenByALaterArgument(string write)
    {
        var slot = Access(Ref(r), f.First, 37);
        Expression later = write == "replaced"
            ? Pass(num, new ReplaceExpression(HandBuiltModel.Node(), slot, New(f.Engine), f.Engine))
            : Pass(count, Access(Assign(slot, New(f.Engine)), f.Rpm));

        AssertPinnedAt37(Flow(Declare(r, New(f.Rig)), Run(Pass(look, Access(Ref(r), f.First), later))));
    }

    [Fact]
    public void ASiblingOfAPinnedPlaceIsFreeToBeReplaced()
    {
        var later = Pass(num, new ReplaceExpression(HandBuiltModel.Node(), Access(Ref(r), f.Second), New(f.Engine), f.Engine));

        Assert.Empty(Flow(Declare(r, New(f.Rig)), Run(Pass(look, Access(Ref(r), f.First), later))));
    }

    [Fact]
    public void APinnedPlaceIsNotReplacedThroughARefLocalThatNamesIt()
    {
        var alias = new LocalVariable("a", f.Engine) { IsRef = true };
        var later = Pass(num, new ReplaceExpression(HandBuiltModel.Node(), Ref(alias, 37), New(f.Engine), f.Engine));

        AssertPinnedAt37(Flow(Declare(r, New(f.Rig)), Declare(alias, Access(Ref(r), f.First)), Run(Pass(look, Access(Ref(r), f.First), later))));
    }

    [Fact]
    public void AConstructionsOperandIsPinnedLikeACallsOperand()
    {
        var pair = Class("Pair", default);
        var constructor = new Constructor("Pair", pair, [Tiered("e", f.Engine, OwnershipKind.Frozen), Tiered("n", f.Int32, OwnershipKind.Unrestricted)], DeclarationFragments.Public)
        {
            DeclaringType = pair,
        };
        var takeRig = Static("TakeRig", f.Int32, Tiered("r", f.Rig, OwnershipKind.Owned));
        var creation = new NewExpression(HandBuiltModel.Node(), pair, [Access(Ref(r), f.First), Pass(takeRig, Ref(r, 37))], constructor, [], [f.Engine, f.Int32]);

        AssertPinnedAt37(Flow(Declare(r, New(f.Rig)), Run(creation)));
    }

    [Fact]
    public void EveryLaterActThatChangesAPinnedOperandIsRefused()
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var y = Local("y", f.Engine, OwnershipKind.Owned);
        var pair = Static("Pair", f.Int32, Tiered("a", f.Engine, OwnershipKind.Frozen), Tiered("b", f.Engine, OwnershipKind.Frozen), Tiered("n", f.Int32, OwnershipKind.Unrestricted));
        var both = Static("Both", f.Int32, Tiered("a", f.Engine, OwnershipKind.Owned), Tiered("b", f.Engine, OwnershipKind.Owned));

        var found = Flow(Declare(x, New(f.Engine)), Declare(y, New(f.Engine)), Run(Pass(pair, Ref(x), Ref(y), Pass(both, Ref(x, 37), Ref(y, 38)))));

        Assert.Equal([("MIST0579", 37), ("MIST0579", 38)], found.Select(diagnostic => (diagnostic.Number.Value, Assert.IsType<SourceRange>(diagnostic.Location).Offset)));
    }

    private static void AssertPinnedAt37(IReadOnlyList<Diagnostic> found)
    {
        var pinned = Assert.Single(found);
        Assert.Equal("MIST0579", pinned.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(pinned.Location).Offset);
    }

    private IReadOnlyList<Diagnostic> Flow(params Statement[] statements)
    {
        return f.Model.Analyze(new OwnershipAnalyzer(), HandBuiltModel.Block(statements));
    }

    private static Parameter Tiered(string name, IMistType type, OwnershipKind ownership)
    {
        return new Parameter(name, type, new ParameterModifier(false, false, ownership)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(41) };
    }

    private static InvocationExpression Pass(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }
}