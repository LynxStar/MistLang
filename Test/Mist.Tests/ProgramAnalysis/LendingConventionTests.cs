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

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class LendingConventionTests
{
    [Theory]
    [InlineData("linear struct", "borrowed", true)]
    [InlineData("affine struct", "borrowed", true)]
    [InlineData("linear type parameter", "borrowed", true)]
    [InlineData("affine type parameter", "borrowed", true)]
    [InlineData("refined linear struct", "borrowed", true)]
    [InlineData("owned struct", "borrowed", false)]
    [InlineData("linear class", "borrowed", false)]
    [InlineData("owned type parameter", "borrowed", false)]
    [InlineData("optional linear struct", "borrowed", false)]
    [InlineData("linear struct", "frozen", false)]
    [InlineData("linear struct", "borrowed ref", false)]
    [InlineData("linear struct", "readonly ref", false)]
    public void OnlyANonRefBorrowOfALinearOrAffineStructIsLentByLocation(string type, string tier, bool expected)
    {
        Assert.Equal(expected, LendingConvention.ByLocation(Declared(Type(type), tier)));
    }

    [Theory]
    [InlineData("linear struct", "borrowed", true)]
    [InlineData("owned struct", "borrowed", false)]
    [InlineData("owned struct", "borrowed ref", true)]
    [InlineData("owned struct", "readonly ref", true)]
    [InlineData("owned struct", "frozen", false)]
    public void ALocationPassesForEveryRefParameterAndEveryLendByLocation(string type, string tier, bool expected)
    {
        Assert.Equal(expected, LendingConvention.PassesLocation(Declared(Type(type), tier)));
    }

    [Theory]
    [InlineData("linear struct", "Location")]
    [InlineData("affine struct", "Location")]
    [InlineData("linear type parameter", "Location")]
    [InlineData("owned class", "Reference")]
    [InlineData("linear class", "Reference")]
    [InlineData("owned struct", "Copy")]
    [InlineData("owned type parameter", "Copy")]
    public void AnObjectBorrowLendsAClassByReferenceAStructByCopyAndALinearStructByLocation(string type, string expected)
    {
        Assert.Equal(Enum.Parse<LendForm>(expected), LendingConvention.Of(Type(type), new CloneDerivation([])));
    }

    [Fact]
    public void AStructWhoseOwnedSlotsACopyWouldShareIsLentAsAClone()
    {
        var (type, clones) = StructCopyDecisionTests.Mixed("mixed");

        Assert.Equal(LendForm.Clone, LendingConvention.Of(type, clones));
    }

    [Theory]
    [InlineData("owned type parameter", "borrowed", true)]
    [InlineData("owned type parameter", "frozen", false)]
    [InlineData("owned type parameter", "borrowed ref", false)]
    [InlineData("linear type parameter", "borrowed", false)]
    [InlineData("owned struct", "borrowed", false)]
    public void AnOpenOwnedArgumentOfAnObjectBorrowIsLentThroughACopyOfItsClosing(string type, string tier, bool expected)
    {
        var argument = Type(type);

        Assert.Equal(expected, LendingConvention.LendsCopy(Declared(argument, tier), argument));
    }

    [Theory]
    [InlineData("local", "borrowed", true)]
    [InlineData("construction", "borrowed", false)]
    [InlineData("local", "frozen", false)]
    public void AnOperandOfABorrowedStructIsClonedUnlessItIsMadeForTheLend(string operand, string tier, bool expected)
    {
        var (type, clones) = StructCopyDecisionTests.Mixed("mixed");
        Expression value = operand == "local"
            ? new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("m", type))
            : new NewExpression(HandBuiltModel.Node(), type, [], constructor: null, initializer: [], parameterTypes: null);

        Assert.Equal(expected, LendingConvention.ClonesOperand(Declared(type, tier), value, clones));
    }

    internal static IMistType Type(string shape)
    {
        var scope = new Scope(null);
        return shape switch
        {
            "linear struct" => Disciplined(HandBuiltModel.OwnedStruct("Ticket"), SubstructuralDiscipline.Linear),
            "affine struct" => Disciplined(HandBuiltModel.OwnedStruct("Chit"), SubstructuralDiscipline.Affine),
            "owned struct" => HandBuiltModel.OwnedStruct("Gauge"),
            "owned class" => HandBuiltModel.OwnedClass("Engine"),
            "linear class" => Disciplined(HandBuiltModel.OwnedClass("Seal"), SubstructuralDiscipline.Linear),
            "refined linear struct" => HandBuiltModel.Refined(Type("linear struct")),
            "linear type parameter" => Constrained(scope, TypeParameterConstraintKind.Linear),
            "affine type parameter" => Constrained(scope, TypeParameterConstraintKind.Affine),
            "owned type parameter" => Constrained(scope, TypeParameterConstraintKind.Owned),
            _ when shape.StartsWith("optional ", StringComparison.Ordinal)
                => new UnionType([Type(shape["optional ".Length..]), new StructType("Void", "Standard", scope, null, null)]),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
    }

    internal static Parameter Declared(IMistType type, string tier)
    {
        var modifier = tier switch
        {
            "borrowed" => new ParameterModifier(false, false, OwnershipKind.Borrowed),
            "frozen" => new ParameterModifier(false, false, OwnershipKind.Frozen),
            "borrowed ref" => new ParameterModifier(false, true, OwnershipKind.Borrowed, ByRefDirection.Ref),
            "readonly ref" => new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.In),
            _ => throw new ArgumentOutOfRangeException(nameof(tier)),
        };

        return new Parameter("p", type, modifier);
    }

    private static ConcreteType Disciplined(ConcreteType type, SubstructuralDiscipline discipline)
    {
        type.Modifiers = type.Modifiers with { Discipline = discipline };
        return type;
    }

    private static TypeParameter Constrained(Scope scope, TypeParameterConstraintKind kind)
    {
        var parameter = DeclarationFragments.Parameter(HandBuiltModel.OwnedClass("Box"), scope, "T");
        parameter.ConstraintsList.Add(new KeywordConstraint(kind));
        return parameter;
    }
}