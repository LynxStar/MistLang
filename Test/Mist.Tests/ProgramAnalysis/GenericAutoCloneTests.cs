using Mist.ProgramAnalysis;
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
    public void TheCloneOfATypeParameterIsTheIClonableSlotItsConstraintNames(string constraints, bool slot)
    {
        Assert.Equal(slot ? f.Slot : null, PurityJudge.CloneOf(Parameter(constraints)));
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
                _ => new TypeConstraint(f.ClonableOf(CloneFragments.Class("Other", owned: true))),
            };
            t.ConstraintsList.Add(added);
        }

        return t;
    }
}