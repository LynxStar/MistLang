using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

/// <summary>
/// ownership-v3 Requirement 6.5 at a selection: only a lease is cloned, so a selection that may yield a value it owns clones
/// each lease leaf where it is selected, lifted when the leaf is optional, and moves its fresh and owned leaves.
/// </summary>
[Trait("Tier", "1")]
public sealed class SelectionLeafCloneTests
{
    private static readonly CloneDerivation NoClones = new([]);
    private readonly ClassType holder = HandBuiltModel.OwnedClass("Holder");
    private readonly ClassType gear = HandBuiltModel.OwnedClass("Gear");
    private readonly ClassType bare = HandBuiltModel.OwnedClass("Bare");
    private readonly StructType point = new("Point", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>());
    private readonly Field spare;

    public SelectionLeafCloneTests()
    {
        gear.MethodsList.Add(new Method("Clone", gear, [], new MemberModifiers { IsOwned = true }) { DeclaringType = gear });
        spare = new Field("Spare", Optional(gear), OwnershipKind.Unrestricted, default) { DeclaringType = holder };
    }

    [Theory]
    [InlineData("an optional lease and a construction", "lifted fresh")]
    [InlineData("a lease and a construction", "clone fresh")]
    [InlineData("an owned local and a lease", "owned clone")]
    [InlineData("a nested selection", "clone fresh fresh")]
    [InlineData("a chain of optional leases and a construction", "lifted lifted fresh")]
    [InlineData("an optional lease of a type with no Clone and a construction", "lease fresh")]
    [InlineData("an owned optional local and an optional lease", "owned lifted")]
    [InlineData("an owned optional local and an optional lease of a type with no Clone", "owned lease")]
    [InlineData("an optional lease arm and a construction", "lifted fresh")]
    [InlineData("an optional lease arm of a type with no Clone and a construction", "lease fresh")]
    [InlineData("a lease and a construction selected into an optional", "clone fresh")]
    [InlineData("a lease of a type with no Clone and a construction selected into an optional", "lease fresh")]
    [InlineData("an optional field through an unrestricted this and a construction", "slot fresh")]
    [InlineData("an optional field through a frozen this and a construction", "lifted fresh")]
    [InlineData("an optional borrowed ref parameter and a construction", "lease fresh")]
    [InlineData("an optional copyable struct lease and a construction", "lease fresh")]
    [InlineData("a selection behind a conversion", "lifted fresh")]
    [InlineData("a nested selection behind a conversion", "clone fresh fresh")]
    [InlineData("two leases", "whole")]
    [InlineData("two constructions", "fresh fresh")]
    public void ASelectionThatMayYieldAnOwnedValueClonesOnlyItsLeaseLeaves(string source, string leaves)
    {
        var bound = OwnedProvenance.At(NoClones, OwnershipKind.Owned, Mixed(source));

        Assert.Equal(leaves, Leaves(bound));
    }

    [Fact]
    public void ASelectionBehindAConversionKeepsTheConversion()
    {
        var value = Cast(Coalesce(Lease(Optional(gear)), Fresh(gear), gear));

        var bound = Assert.IsType<CastExpression>(OwnedProvenance.At(NoClones, OwnershipKind.Owned, value));

        Assert.Equal("lifted fresh", Leaves(bound.Operand));
    }

    [Theory]
    [InlineData("an optional lease", true)]
    [InlineData("an optional lease of a type with no Clone", false)]
    [InlineData("an optional field through an unrestricted this", false)]
    [InlineData("an optional field through a frozen this", true)]
    public void AnOptionalLeaseIsClonedLiftedAtAnOwnedDestination(string source, bool lifted)
    {
        Expression value = source switch
        {
            "an optional lease" => Lease(Optional(gear)),
            "an optional lease of a type with no Clone" => Lease(Optional(bare)),
            "an optional field through an unrestricted this" => Spare(new ThisExpression(HandBuiltModel.Node(), holder)),
            _ => Spare(new ThisExpression(HandBuiltModel.Node(), holder) { DeclaredTier = ThisTier.Frozen }),
        };

        var bound = OwnedProvenance.At(NoClones, OwnershipKind.Owned, value);

        Assert.Equal(lifted, bound is CloneExpression { IsLifted: true, Source: var cloned } && ReferenceEquals(cloned, value));
        Assert.Equal(!lifted, ReferenceEquals(bound, value));
    }

    [Theory]
    [InlineData("a switch", true)]
    [InlineData("a coalesce", true)]
    [InlineData("a switch", false)]
    [InlineData("a coalesce", false)]
    public void ASelectionIntoAnInferredLocalLeavesEachLeaseLeafsCloneToInference(string selection, bool inferred)
    {
        var made = Fresh(gear);
        Expression value = selection == "a switch" ? Switch(gear, Lease(gear), made) : Coalesce(Lease(Optional(gear)), made, gear);
        var into = new LocalVariable("x", gear) { InfersOwnership = inferred };

        var bound = OwnedProvenance.At(NoClones, OwnershipKind.Unrestricted, value, into: into);

        var selected = OwnershipAnalyzer.Selected(bound).ToList();
        Assert.Equal(!inferred, ReferenceEquals(bound, value));
        Assert.Same(made, selected[^1]);
        Assert.Equal(inferred, selected[0] is CloneExpression { PendingInto: var pending } && ReferenceEquals(pending, into));
    }

    private Expression Mixed(string source)
    {
        return source switch
        {
            "an optional lease and a construction" => Coalesce(Lease(Optional(gear)), Fresh(gear), gear),
            "a lease and a construction" => Switch(gear, Lease(gear), Fresh(gear)),
            "an owned local and a lease" => Switch(gear, Owned(gear), Lease(gear)),
            "a nested selection" => Switch(gear, Switch(gear, Lease(gear), Fresh(gear)), Fresh(gear)),
            "a chain of optional leases and a construction" => Coalesce(Coalesce(Lease(Optional(gear)), Lease(Optional(gear)), Optional(gear)), Fresh(gear), gear),
            "an optional lease of a type with no Clone and a construction" => Coalesce(Lease(Optional(bare)), Fresh(bare), bare),
            "an owned optional local and an optional lease" => Coalesce(Owned(Optional(gear)), Lease(Optional(gear)), Optional(gear)),
            "an owned optional local and an optional lease of a type with no Clone" => Coalesce(Owned(Optional(bare)), Lease(Optional(bare)), Optional(bare)),
            "an optional lease arm and a construction" => Switch(Optional(gear), Lease(Optional(gear)), Fresh(gear)),
            "an optional lease arm of a type with no Clone and a construction" => Switch(Optional(bare), Lease(Optional(bare)), Fresh(bare)),
            "a lease and a construction selected into an optional" => Switch(Optional(gear), Lease(gear), Fresh(gear)),
            "a lease of a type with no Clone and a construction selected into an optional" => Switch(Optional(bare), Lease(bare), Fresh(bare)),
            "an optional field through an unrestricted this and a construction" => Coalesce(Spare(new ThisExpression(HandBuiltModel.Node(), holder)), Fresh(gear), gear),
            "an optional field through a frozen this and a construction"
                => Coalesce(Spare(new ThisExpression(HandBuiltModel.Node(), holder) { DeclaredTier = ThisTier.Frozen }), Fresh(gear), gear),
            "an optional borrowed ref parameter and a construction" => Coalesce(Lease(Optional(gear), new ParameterModifier(false, true, OwnershipKind.Borrowed)), Fresh(gear), gear),
            "an optional copyable struct lease and a construction" => Coalesce(Lease(Optional(point)), Fresh(point), point),
            "a selection behind a conversion" => Cast(Coalesce(Lease(Optional(gear)), Fresh(gear), gear)),
            "a nested selection behind a conversion" => Switch(gear, Cast(Switch(gear, Lease(gear), Fresh(gear))), Fresh(gear)),
            "two leases" => Switch(gear, Lease(gear), Lease(gear)),
            _ => Switch(gear, Fresh(gear), Fresh(gear)),
        };
    }

    private static string Leaves(Expression bound)
    {
        return bound is CloneExpression ? "whole" : string.Join(" ", OwnershipAnalyzer.Selected(bound).Select(leaf => leaf switch
        {
            CloneExpression { IsLifted: true } => "lifted",
            CloneExpression => "clone",
            NewExpression => "fresh",
            LocalReferenceExpression { Local.Ownership: OwnershipKind.Owned } => "owned",
            MemberAccessExpression => "slot",
            _ => "lease",
        }));
    }

    private static UnionType Optional(IMistType member)
    {
        return new UnionType([member, new ClassType("Void", "Standard", new Scope(null), null, null)]);
    }

    private static LocalReferenceExpression Lease(IMistType type, ParameterModifier? modifier = null)
    {
        var taken = modifier ?? new ParameterModifier(false, false, OwnershipKind.Frozen);
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("p", type)
        {
            Ownership = taken.Ownership,
            IsRef = taken.IsRef,
            Parameter = new Parameter("p", type, taken),
        });
    }

    private static LocalReferenceExpression Owned(IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("o", type) { Ownership = OwnershipKind.Owned });
    }

    private static NewExpression Fresh(MemberType type)
    {
        return new NewExpression(HandBuiltModel.Node(), type, [], null, [], []);
    }

    private MemberAccessExpression Spare(ThisExpression self)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), self, "Spare", spare.Type, member: new FieldResult(spare, holder, []));
    }

    private static CastExpression Cast(Expression operand)
    {
        return new CastExpression(HandBuiltModel.Node(), operand, operand.Type, [], operand.Type);
    }

    private static CoalesceExpression Coalesce(Expression left, Expression right, IMistType type)
    {
        return new CoalesceExpression(HandBuiltModel.Node(), left, right, type);
    }

    private SwitchExpression Switch(IMistType type, Expression first, Expression second)
    {
        return new SwitchExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(gear, 0),
            [new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), gear, null), null, first),
                new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), gear, null), null, second)], type);
    }
}