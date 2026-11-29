using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

/// <summary>
/// ownership-v3 Requirement 6.5 through every conversion that keeps the value: a lease moved into an owned destination behind
/// an identity cast, a cast or implicit conversion to its optional or to a union it is a member of, or several of them, is
/// cloned beneath the conversion, as the bare lease is; what owns its value, what cannot be cloned and a lending destination
/// are left alone. A tuple holding an owned value is lent and copied by cloning that value.
/// </summary>
[Trait("Tier", "1")]
public sealed class ConvertedLeaseCloneTests
{
    private static readonly CloneDerivation NoClones = new([]);
    private readonly ClassType gear = HandBuiltModel.OwnedClass("Gear");
    private readonly ClassType bare = HandBuiltModel.OwnedClass("Bare");
    private readonly StructType number = new("Int32", "Standard", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsReadonly = true, IsOwned = true } };

    public ConvertedLeaseCloneTests()
    {
        gear.MethodsList.Add(new Method("Clone", gear, [], new MemberModifiers { IsOwned = true }) { DeclaringType = gear });
    }

    private static readonly string[] Wrappers =
    [
        "no conversion", "an identity cast", "a cast to its optional", "a cast to a union it is a member of", "an implicit conversion to its optional",
        "an implicit conversion to a union it is a member of", "a cast of an implicit conversion",
    ];

    private static readonly string[] Destinations = ["an owned local", "a field of an owned type", "an owned parameter or result", "an inferred local"];

    public static TheoryData<string, string> Stores()
    {
        var stores = new TheoryData<string, string>();
        foreach(var wrapper in Wrappers)
        {
            foreach(var destination in Destinations)
            {
                stores.Add(wrapper, destination);
            }
        }

        return stores;
    }

    [Theory]
    [MemberData(nameof(Stores))]
    public void ALeaseBehindAConversionThatKeepsTheValueIsClonedBeneathItAtEveryOwnedDestination(string wrapper, string destination)
    {
        var lease = Lease(gear);
        var value = Wrap(wrapper, lease);
        var holder = HandBuiltModel.OwnedClass("Holder");
        var slot = new Field("Slot", value.Type, OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = holder };
        holder.FieldsList.Add(slot);
        var owned = new LocalVariable("o", value.Type) { Ownership = OwnershipKind.Owned };
        var into = destination == "an inferred local" ? new LocalVariable("x", value.Type) { InfersOwnership = true } : null;
        var target = destination switch
        {
            "an owned local" => OwnedProvenance.StoreTier(new LocalReferenceExpression(HandBuiltModel.Node(), owned), value, NoClones),
            "a field of an owned type" => OwnedProvenance.StoreTier(new FieldReferenceExpression(HandBuiltModel.Node(), slot), value, NoClones),
            "an inferred local" => OwnershipKind.Unrestricted,
            _ => OwnershipKind.Owned,
        };

        var bound = OwnedProvenance.At(NoClones, target, value, into: into);

        var clone = Assert.IsType<CloneExpression>(OwnershipAnalyzer.Unwrapped(bound));
        Assert.Same(lease, clone.Source);
        Assert.Same(into, clone.PendingInto);
        Assert.True(wrapper == "no conversion" || bound is not CloneExpression);
    }

    [Theory]
    [InlineData("an identity cast")]
    [InlineData("a cast to its optional")]
    [InlineData("a cast to a union it is a member of")]
    [InlineData("an implicit conversion to its optional")]
    [InlineData("an implicit conversion to a union it is a member of")]
    [InlineData("a cast of an implicit conversion")]
    public void ALeaseBehindAConversionThatKeepsTheValueIsClonedBeneathIt(string wrapper)
    {
        var lease = Lease(gear);
        var value = Wrap(wrapper, lease);

        var bound = OwnedProvenance.At(NoClones, OwnershipKind.Owned, value);

        Assert.IsNotType<CloneExpression>(bound);
        Assert.Equal(value.GetType(), bound.GetType());
        Assert.Same(lease, Assert.IsType<CloneExpression>(OwnershipAnalyzer.Unwrapped(bound)).Source);
    }

    [Theory]
    [InlineData("an owned local")]
    [InlineData("a lease of a type with no Clone")]
    [InlineData("a frozen destination")]
    [InlineData("a borrowed destination")]
    public void AConvertedValueThatOwnsItselfCannotBeClonedOrIsOnlyLentIsLeftAlone(string source)
    {
        var operand = source switch
        {
            "an owned local" => new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("o", gear) { Ownership = OwnershipKind.Owned }),
            "a lease of a type with no Clone" => Lease(bare),
            _ => Lease(gear),
        };
        var value = Wrap("a cast to its optional", operand);
        var target = source switch
        {
            "a frozen destination" => OwnershipKind.Frozen,
            "a borrowed destination" => OwnershipKind.Borrowed,
            _ => OwnershipKind.Owned,
        };

        Assert.Same(value, OwnedProvenance.At(NoClones, target, value));
    }

    [Fact]
    public void AConvertedLeaseIntoAnInferredLocalLeavesTheCloneToInference()
    {
        var into = new LocalVariable("x", Optional(gear)) { InfersOwnership = true };

        var bound = OwnedProvenance.At(NoClones, OwnershipKind.Unrestricted, Wrap("a cast to its optional", Lease(gear)), into: into);

        Assert.Same(into, Assert.IsType<CloneExpression>(OwnershipAnalyzer.Unwrapped(bound)).PendingInto);
    }

    [Theory]
    [InlineData("a tuple holding an owned value", true)]
    [InlineData("a tuple of copyable values", false)]
    public void ATupleHoldingAnOwnedValueIsLentByAClone(string held, bool cloned)
    {
        var tuple = held == "a tuple holding an owned value" ? new TupleType([gear, number]) : new TupleType([number, number]);

        Assert.Equal(cloned ? LendForm.Clone : LendForm.Copy, LendingConvention.Of(tuple, NoClones));
        Assert.Equal(cloned, OwnedStructCopies.Of(tuple, NoClones).Required);
    }

    private Expression Wrap(string wrapper, Expression operand)
    {
        var optional = Optional(operand.Type);
        var union = new UnionType([operand.Type, number]);
        return wrapper switch
        {
            "no conversion" => operand,
            "an identity cast" => Cast(operand, operand.Type),
            "a cast to its optional" => Cast(operand, optional),
            "a cast to a union it is a member of" => Cast(operand, union),
            "an implicit conversion to its optional" => new ImplicitConversionExpression(HandBuiltModel.Node(), operand, optional, []),
            "an implicit conversion to a union it is a member of" => new ImplicitConversionExpression(HandBuiltModel.Node(), operand, union, []),
            _ => Cast(new ImplicitConversionExpression(HandBuiltModel.Node(), operand, optional, []), optional),
        };
    }

    private static CastExpression Cast(Expression operand, IMistType type)
    {
        return new CastExpression(HandBuiltModel.Node(), operand, type, [], type);
    }

    private static UnionType Optional(IMistType member)
    {
        return new UnionType([member, new ClassType("Void", "Standard", new Scope(null), null, null)]);
    }

    private static LocalReferenceExpression Lease(IMistType type)
    {
        var taken = new ParameterModifier(false, false, OwnershipKind.Frozen);
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("p", type)
        {
            Ownership = taken.Ownership,
            Parameter = new Parameter("p", type, taken),
        });
    }
}