using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class GenericAutoCloneTests
{
    private readonly CloneFragments f = new();
    private readonly CloneDerivation clones = new([]);

    [Theory]
    [InlineData("owned, IClonable<T>", true)]
    [InlineData("linear, IClonable<T>", true)]
    [InlineData("affine, IClonable<T>", true)]
    [InlineData("owned", false)]
    [InlineData("owned, IClonable<Other>", false)]
    [InlineData("IClonable<T>", false)]
    [InlineData("owned, ICopy<T>", true)]
    [InlineData("owned, ICopy<Other>", false)]
    public void ALeaseOfATypeParameterIsClonedAtAnOwnedDestinationOnlyWhereItsConstraintsCloneItIntoItself(string constraints, bool cloned)
    {
        var t = Parameter(constraints);
        var lease = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("x", t)
        {
            Ownership = OwnershipKind.Frozen,
            Parameter = new Parameter("x", t, new ParameterModifier(false, false, OwnershipKind.Frozen)),
        });

        var bound = OwnedProvenance.At(clones, OwnershipKind.Owned, lease);

        Assert.Equal(cloned, bound is CloneExpression { Source: var source } && ReferenceEquals(source, lease));
    }

    [Fact]
    public void AnOwnedBindingOfATypeParameterThatClonesItselfMovesAndIsNotCloned()
    {
        var t = Parameter("owned, IClonable<T>");
        var owner = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("x", t) { Ownership = OwnershipKind.Owned });

        Assert.Same(owner, OwnedProvenance.At(clones, OwnershipKind.Owned, owner));
    }

    [Theory]
    [InlineData("owned, IClonable<T>", true)]
    [InlineData("owned", false)]
    [InlineData("owned, IClonable<Other>", false)]
    [InlineData("owned, ICopy<T>", true)]
    public void TheCloneOfATypeParameterIsTheIClonableSlotItsConstraintNames(string constraints, bool slot)
    {
        Assert.Equal(slot ? f.Slot : null, PurityJudge.CloneOf(Parameter(constraints)));
    }

    [Theory]
    [InlineData("an optional", true)]
    [InlineData("a wider union", false)]
    public void TheCloneOfAnOptionalIsTheCloneOfTheValueItMayHold(string shape, bool slot)
    {
        var t = Parameter("owned, IClonable<T>");
        var none = f.Model.Type("Void");
        var held = shape == "an optional" ? new UnionType([t, none]) : new UnionType([t, CloneFragments.Class("Other", owned: true), none]);

        Assert.Equal(slot ? f.Slot : null, PurityJudge.CloneOf(held));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheCloneOfAnOptionalClassIsTheCloneTheClassDeclaresOrDerives(bool derived)
    {
        var gear = CloneFragments.Class("Gear", owned: true);
        var clone = new Method("Clone", gear, [], CloneFragments.Public with { IsOwned = true }) { DeclaringType = gear, IsDerivedClone = derived };
        if(derived)
        {
            gear.DerivedClone = clone;
        }
        else
        {
            gear.MethodsList.Add(clone);
        }

        Assert.Same(clone, PurityJudge.CloneOf(new UnionType([gear, f.Model.Type("Void")])));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALeaseOfATypeParameterBoundToAClassIsClonedAsTheParameterOnlyWhereTheClassDerivesItsClone(bool derived)
    {
        var gear = CloneFragments.Class("Gear", owned: true);
        gear.FieldsList.Add(new Field("Teeth", f.Model.Type("Int32"), OwnershipKind.Unrestricted, CloneFragments.Public) { DeclaringType = gear });
        var clone = new Method("Clone", gear, [], CloneFragments.Public with { IsOwned = true }) { DeclaringType = gear, IsDerivedClone = derived };
        if(derived)
        {
            gear.DerivedClone = clone;
        }
        else
        {
            gear.MethodsList.Add(clone);
        }

        var t = new TypeParameter("T", 0, new Scope(null), HandBuiltModel.Class("Holder"));
        t.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        t.ConstraintsList.Add(new TypeConstraint(gear));
        var lease = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("x", t)
        {
            Ownership = OwnershipKind.Frozen,
            Parameter = new Parameter("x", t, new ParameterModifier(false, false, OwnershipKind.Frozen)),
        });

        var bound = OwnedProvenance.At(new CloneDerivation([gear]), OwnershipKind.Owned, lease);

        Assert.Equal(derived, bound is CloneExpression { Source: var source } && ReferenceEquals(source, lease));
        Assert.Equal(derived ? clone : null, PurityJudge.CloneOf(t));
    }

    [Theory]
    [InlineData(ThisTier.Borrowed, ThisTier.Borrowed)]
    [InlineData(ThisTier.Frozen, ThisTier.Frozen)]
    [InlineData(ThisTier.Owned, ThisTier.Owned)]
    public void ACloneThroughTheSlotNeedsWhatTheNeediestFillerInTheProgramNeeds(ThisTier fillerTier, ThisTier needed)
    {
        var plain = CloneFragments.Class("Plain", owned: true);
        f.Conform(plain);
        plain.MethodsList.Add(new Method("Clone", plain, [], CloneFragments.Public with { IsOwned = true }) { DeclaringType = plain });
        var needy = CloneFragments.Class("Needy", owned: true);
        f.Conform(needy);
        needy.MethodsList.Add(new Method("Clone", needy, [], CloneFragments.Public with { IsOwned = true }) { DeclaringType = needy, DeclaredThisTier = fillerTier });
        f.Model.Model.Clones = new CloneDerivation([plain, needy]);
        using var entered = FlowGraphs.Enter(f.Model.Model);

        Assert.Equal(needed, new ThisTiers().Required(f.Slot));
    }

    private AbstractType Copy()
    {
        var copy = new AbstractType("ICopy<>", "Probe", new Scope(null), null, null);
        var u = new TypeParameter("U", 0, copy.Scope, copy);
        copy.TypeParametersList.Add(u);
        copy.BaseAbstractTypes.Add(f.ClonableOf(u));
        return copy;
    }

    private TypeParameter Parameter(string constraints)
    {
        var t = new TypeParameter("T", 0, new Scope(null), HandBuiltModel.Class("Holder"));
        foreach(var constraint in constraints.Split(", "))
        {
            TypeParameterConstraint added = constraint switch
            {
                "owned" => new KeywordConstraint(TypeParameterConstraintKind.Owned),
                "linear" => new KeywordConstraint(TypeParameterConstraintKind.Linear),
                "affine" => new KeywordConstraint(TypeParameterConstraintKind.Affine),
                "IClonable<T>" => new TypeConstraint(f.ClonableOf(t)),
                "ICopy<T>" => new TypeConstraint(f.Model.Interner.GetOrCreateConstructedType(Copy(), [t])),
                "ICopy<Other>" => new TypeConstraint(f.Model.Interner.GetOrCreateConstructedType(Copy(), [CloneFragments.Class("Other", owned: true)])),
                _ => new TypeConstraint(f.ClonableOf(CloneFragments.Class("Other", owned: true))),
            };
            t.ConstraintsList.Add(added);
        }

        return t;
    }
}