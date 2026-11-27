using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// The decisions ownership-v3 Requirement 13 makes for one local or one body, each with its inputs built directly: which
/// locals take an inferred tier, what <c>this</c> provides, what a value creates, and what a with scope releases.
/// </summary>
[Trait("Tier", "1")]
public sealed class TierInferenceDecisionTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("var of an owned class", true)]
    [InlineData("var of a linear class", true)]
    [InlineData("var of a non-copyable owned struct", true)]
    [InlineData("var of an ordinary class", false)]
    [InlineData("var of a copyable owned struct", false)]
    [InlineData("declared owned", false)]
    [InlineData("declared borrowed", false)]
    [InlineData("ref local", false)]
    [InlineData("parameter", false)]
    public void OnlyAnUntieredLocalOfAnOwnedValueTypeIsACandidate(string local, bool candidate)
    {
        var tested = local switch
        {
            "var of an owned class" => Local("x", f.Engine, infers: true),
            "var of a linear class" => Local("x", f.Ticket, infers: true),
            "var of a non-copyable owned struct" => Local("x", f.Margin, infers: true),
            "var of an ordinary class" => Local("x", f.Counter, infers: true),
            "var of a copyable owned struct" => Local("x", f.Vec2, infers: true),
            "declared owned" => Local("x", f.Engine, OwnershipKind.Owned),
            "declared borrowed" => Local("x", f.Engine, OwnershipKind.Borrowed),
            "ref local" => new LocalVariable("x", f.Engine) { InfersOwnership = true, IsRef = true },
            _ => new LocalVariable("x", f.Engine) { InfersOwnership = true, Parameter = Parameter("x", f.Engine, OwnershipKind.Borrowed) },
        };

        Assert.Equal(candidate, LocalOwnership.IsCandidate(tested, f.Clones()));
    }

    [Theory]
    [InlineData("constructor", ThisTier.Borrowed)]
    [InlineData("instance initializer", ThisTier.Borrowed)]
    [InlineData("with owned member", ThisTier.Owned)]
    [InlineData("member inferred owned", ThisTier.Owned)]
    [InlineData("member that only reads", ThisTier.ReadonlyRef)]
    [InlineData("with frozen member", ThisTier.Frozen)]
    [InlineData("own Drop of a linear type", ThisTier.Borrowed)]
    [InlineData("getter", ThisTier.ReadonlyRef)]
    [InlineData("setter", ThisTier.Borrowed)]
    [InlineData("unknown member", ThisTier.Owned)]
    public void ThisProvidesTheTierOfTheMemberItIsReachedIn(string member, ThisTier provided)
    {
        var retire = f.Method(f.Engine, "Retire", ThisTier.Owned);
        var getter = new PropertyAccessor { Body = HandBuiltModel.Block() };
        var setter = new PropertyAccessor { Body = HandBuiltModel.Block() };
        var property = new Property("Level", f.Int32, DeclarationFragments.Public) { Getter = getter, Setter = setter, DeclaringType = f.Engine };
        var (subject, root) = member switch
        {
            "constructor" => ((object?)new Constructor("Engine", f.Void, [], DeclarationFragments.Public) { DeclaringType = f.Engine }, (object?)null),
            "instance initializer" => (f.Rpm, null),
            "with owned member" => (retire, null),
            "member inferred owned" => (f.Body(f.Engine, "Finish", null, Run(CallOn(This(f.Engine), retire))), null),
            "member that only reads" => (f.Body(f.Engine, "Look", null), null),
            "with frozen member" => (f.Body(f.Engine, "Peek", ThisTier.Frozen), null),
            "own Drop of a linear type" => (f.Body(f.Ticket, "Drop", null), null),
            "getter" => (property, getter.Body),
            "setter" => (property, setter.Body),
            _ => (null, null),
        };

        Assert.Equal(provided, ThisTiers.Source(subject, root, new ThisTiers()));
    }

    [Theory]
    [InlineData("construction", true)]
    [InlineData("default", true)]
    [InlineData("clone the binder settled", true)]
    [InlineData("clone pending on its local", false)]
    [InlineData("replace", true)]
    [InlineData("tuple literal", true)]
    [InlineData("call returning owned", true)]
    [InlineData("call returning a plain value", false)]
    [InlineData("local", false)]
    public void AValueIsFreshOnlyWhereTheExpressionCreatesIt(string value, bool fresh)
    {
        var x = Local("x", f.Engine, infers: true);
        Expression leaf = value switch
        {
            "construction" => New(f.Engine),
            "default" => new DefaultExpression(HandBuiltModel.Node(), f.Engine),
            "clone the binder settled" => new CloneExpression(HandBuiltModel.Node(), Ref(x)),
            "clone pending on its local" => new CloneExpression(HandBuiltModel.Node(), Ref(x)) { PendingFrom = x },
            "replace" => new ReplaceExpression(HandBuiltModel.Node(), Ref(x), New(f.Engine), f.Engine),
            "tuple literal" => Literal(Tuple(f.Engine, f.Int32), New(f.Engine), HandBuiltModel.Literal(f.Int32, 1L)),
            "call returning owned" => Call(new Method("Make", f.Engine, [], DeclarationFragments.Public with { IsStatic = true }) { ReturnOwnership = OwnershipKind.Owned }),
            "call returning a plain value" => Call(Static("Find", f.Engine)),
            _ => Ref(x),
        };

        Assert.Equal(fresh, LocalOwnership.Fresh(leaf));
    }

    [Theory]
    [InlineData("owned class with a Drop", true)]
    [InlineData("owned class without a Drop", false)]
    [InlineData("linear class with a Drop", true)]
    [InlineData("ordinary class with a Drop", false)]
    public void AWithScopeReleasesAnOwnedValueWhoseTypeDrops(string type, bool releases)
    {
        var declared = type switch
        {
            "owned class with a Drop" or "owned class without a Drop" => Class("Conn", new MemberModifiers { IsOwned = true }),
            "linear class with a Drop" => Class("Conn", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear }),
            _ => Class("Conn", default),
        };

        if(type != "owned class without a Drop")
        {
            _ = f.Body(declared, "Drop", null);
        }

        Assert.Equal(releases, WithScopes.Releases(Local("c", declared, infers: true)));
    }
}