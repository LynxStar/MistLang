using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class FieldLoanOwnershipTests
{
    private readonly UsesFragments u = new();

    [Theory]
    [InlineData("frozen then replace", "MIST0229")]
    [InlineData("frozen then move receiver", "MIST0229")]
    [InlineData("borrowed then read", "MIST0229")]
    [InlineData("live view then replace", "MIST0229")]
    [InlineData("live view then move receiver", "MIST0229")]
    [InlineData("frozen then replace sibling", null)]
    [InlineData("frozen then freeze receiver", null)]
    [InlineData("frozen scope ends then replace", null)]
    [InlineData("borrowed then read sibling", null)]
    [InlineData("read string twice", null)]
    [InlineData("clone then read", null)]
    [InlineData("freeze received field", null)]
    [InlineData("infer a view then read", null)]
    [InlineData("move received field to a parameter", "MIST0584")]
    [InlineData("move received field to a local", "MIST0584")]
    [InlineData("move frozen receivers field", "MIST0584")]
    public void AFieldGrantAppliesToItsPath(string shape, string? expected)
    {
        var pair = new LocalVariable("pair", u.Gauge) { Ownership = OwnershipKind.Owned };
        var left = Field(pair, u.Inner);
        var spare = OwnedSlotFragments.Hold(u.Gauge, "Spare", u.F.Engine);
        var right = Field(pair, spare);
        var readLeft = Run(OwnedSlotFragments.Access(left, u.F.Rpm));
        var readRight = Run(OwnedSlotFragments.Access(right, u.F.Rpm));
        var frozen = Declare(new LocalVariable("f", u.F.Engine) { Ownership = OwnershipKind.Frozen }, left);
        var borrowed = Declare(new LocalVariable("b", u.F.Engine) { Ownership = OwnershipKind.Borrowed }, left);
        var view = Declare(new LocalVariable("r", u.F.Engine) { IsRef = true, IsReadonly = true }, left);
        var receive = Declare(new LocalVariable("q", u.Gauge) { Ownership = OwnershipKind.Owned }, located(pair));
        var replace = Run(StoreFragments.Assign(Field(pair, u.Inner, 37), Fresh(u.F.Engine)));
        var take = OwnedSlotFragments.Static("Take", u.F.Void, UsesFragments.Taking("owned", u.F.Engine));
        var clone = new Method("Clone", u.F.Engine, [], default)
        {
            DeclaringType = u.F.Engine,
            IsDerivedClone = true,
            ReturnOwnership = OwnershipKind.Owned,
        };
        u.F.Engine.DerivedClone = clone;
        Statement[] statements = shape switch
        {
            "frozen then replace" => [frozen, replace],
            "frozen then move receiver" => [frozen, receive],
            "borrowed then read" => [borrowed, readLeft],
            "live view then replace" => [view, replace],
            "live view then move receiver" => [view, receive],
            "frozen then replace sibling" => [frozen, Run(StoreFragments.Assign(right, Fresh(u.F.Engine)))],
            "frozen then freeze receiver" => [frozen, Declare(new LocalVariable("q", u.Gauge) { Ownership = OwnershipKind.Frozen }, Ref(pair))],
            "frozen scope ends then replace" => [HandBuiltModel.Block(frozen), replace],
            "borrowed then read sibling" => [borrowed, readRight],
            "read string twice" => [Run(Field(pair, u.Label)), Run(Field(pair, u.Label, 37))],
            "clone then read" => [Declare(new LocalVariable("q", u.F.Engine), UsesFragments.Call(clone, left)), readLeft],
            "freeze received field" => [frozen],
            "infer a view then read" => [Declare(new LocalVariable("inferred", u.F.Engine), left), readLeft],
            "move received field to a parameter" => [Run(UsesFragments.Call(take, null, Field(pair, u.Inner, 37)))],
            "move received field to a local" => [Declare(new LocalVariable("q", u.F.Engine) { Ownership = OwnershipKind.Owned }, Field(pair, u.Inner, 37))],
            "move frozen receivers field" =>
            [
                Declare(new LocalVariable("q", u.Gauge) { Ownership = OwnershipKind.Frozen }, Ref(pair)),
                Declare(new LocalVariable("taken", u.F.Engine) { Ownership = OwnershipKind.Owned }, Field(pair, u.Inner, 37)),
            ],
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
        var body = HandBuiltModel.Block([Declare(pair, Fresh(u.Gauge)), .. statements]);
        var diagnostics = u.F.Model.Analyze(new OwnershipCheckAnalyzer(), body, [.. u.F.Types, u.Gauge]);

        if(expected is null)
        {
            Assert.Empty(diagnostics);
        }
        else
        {
            Assert.Equal(expected, Assert.Single(diagnostics).Number.Value);
        }

        static LocalReferenceExpression located(LocalVariable local)
        {
            return new LocalReferenceExpression(HandBuiltModel.Node(37), local);
        }
    }

    [Fact]
    public void AConflictingReplacementPointsAtTheFieldOperand()
    {
        var pair = new LocalVariable("pair", u.Gauge);
        var frozen = new LocalVariable("f", u.F.Engine) { Ownership = OwnershipKind.Frozen };
        var body = HandBuiltModel.Block(
            Declare(pair, Fresh(u.Gauge)),
            Declare(frozen, Field(pair, u.Inner)),
            Run(StoreFragments.Assign(Field(pair, u.Inner, 37), Fresh(u.F.Engine))));

        var diagnostic = Assert.Single(u.F.Model.Analyze(new OwnershipCheckAnalyzer(), body, [.. u.F.Types, u.Gauge]));

        Assert.Equal("MIST0229", diagnostic.Number.Value);
        Assert.Equal("hand-built.mist", diagnostic.Location.Path);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }

    private static MemberAccessExpression Field(LocalVariable receiver, Field field, int offset = 0)
    {
        var node = HandBuiltModel.Node(offset);
        return new MemberAccessExpression(node, new LocalReferenceExpression(node, receiver), field.Name, field.Type, member: new FieldResult(field, receiver.Type, []));
    }
}