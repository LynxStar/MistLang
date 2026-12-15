using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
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
    [InlineData("owned struct", "borrowed", true)]
    [InlineData("readonly owned struct", "borrowed", false)]
    [InlineData("linear class", "borrowed", false)]
    [InlineData("owned type parameter", "borrowed", true)]
    [InlineData("optional linear struct", "borrowed", true)]
    [InlineData("optional owned struct", "borrowed", true)]
    [InlineData("union owned struct", "borrowed", true)]
    [InlineData("tuple owned struct", "borrowed", true)]
    [InlineData("tuple linear struct", "borrowed", true)]
    [InlineData("optional readonly owned struct", "borrowed", false)]
    [InlineData("tuple readonly owned struct", "borrowed", false)]
    [InlineData("optional owned class", "borrowed", false)]
    [InlineData("optional owned type parameter", "borrowed", false)]
    [InlineData("optional owned struct", "frozen", false)]
    [InlineData("newtype optional owned struct", "borrowed", false)]
    [InlineData("newtype owned struct", "borrowed", false)]
    [InlineData("generic alias optional owned struct", "borrowed", false)]
    [InlineData("generic alias owned struct", "borrowed", false)]
    [InlineData("refined optional owned struct", "borrowed", true)]
    [InlineData("tuple optional owned struct", "borrowed", true)]
    [InlineData("linear struct", "frozen", false)]
    [InlineData("linear struct", "borrowed ref", false)]
    [InlineData("linear struct", "readonly ref", false)]
    public void AMutableOwnedStructBorrowUsesTheLendersLocation(string type, string tier, bool expected)
    {
        Assert.Equal(expected, LendingConvention.ByLocation(Declared(Type(type), tier)));
    }

    [Theory]
    [InlineData("owned struct", true, true)]
    [InlineData("owned type parameter", true, true)]
    [InlineData("refined linear struct", true, true)]
    [InlineData("optional owned struct", false, true)]
    [InlineData("union owned struct", false, true)]
    [InlineData("tuple owned struct", false, true)]
    [InlineData("tuple optional owned struct", false, true)]
    [InlineData("refined optional owned struct", false, true)]
    [InlineData("optional owned type parameter", false, false)]
    [InlineData("tuple readonly owned struct", false, false)]
    [InlineData("newtype owned struct", false, false)]
    public void OnlyAStructIsLocatedForANameThatWritesNoTier(string type, bool alone, bool lent)
    {
        Assert.Equal(alone, LendingConvention.LocatedStruct(Type(type)));
        Assert.Equal(lent, LendingConvention.Located(Type(type)));
    }

    [Theory]
    [InlineData("linear struct", "borrowed", true)]
    [InlineData("owned struct", "borrowed", true)]
    [InlineData("readonly owned struct", "borrowed", false)]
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
    [InlineData("owned struct", "Location")]
    [InlineData("readonly owned struct", "Copy")]
    [InlineData("owned type parameter", "Location")]
    [InlineData("optional owned struct", "Location")]
    [InlineData("union owned struct", "Location")]
    [InlineData("tuple owned struct", "Location")]
    public void AnObjectBorrowPreservesTheLenderForEveryMutableOwner(string type, string expected)
    {
        Assert.Equal(Enum.Parse<LendForm>(expected), LendingConvention.Of(Type(type), new CloneDerivation([])));
    }

    [Theory]
    [InlineData("readonly owned struct", false)]
    [InlineData("owned class", false)]
    [InlineData("owned struct", true)]
    [InlineData("type parameter", true)]
    [InlineData("owned type parameter", true)]
    public void TheOwnershipCheckJudgesTheArgumentsStorage(string closing, bool expected)
    {
        var parameter = Declared(Type("owned type parameter"), "borrowed");

        Assert.Equal(expected, LendingConvention.LendsStorage(parameter, Type(closing)));
    }

    [Theory]
    [InlineData("borrowed", false, true)]
    [InlineData("borrowed", true, false)]
    [InlineData("frozen", false, false)]
    [InlineData("readonly ref", false, false)]
    public void ATypeParameterBorrowsByLocationOnlyInASynchronousSignature(string tier, bool asynchronous, bool expected)
    {
        var type = new TypeParameter("T", 0, new Scope(null), null);
        Assert.Equal(expected, LendingConvention.ByLocation(Declared(type, tier), asynchronous));
    }

    [Theory]
    [InlineData("linear type parameter", true)]
    [InlineData("affine type parameter", true)]
    [InlineData("owned type parameter", false)]
    public void AnAsyncGenericBorrowRetainsStorageWhenTheConstraintForbidsCopying(string shape, bool expected)
    {
        var parameter = Declared(Type(shape), "borrowed");

        Assert.Equal(expected, LendingConvention.ByLocation(parameter, asynchronous: true));
    }

    [Fact]
    public void AFieldThatWouldRequireCloningDoesNotChangeTheLend()
    {
        var (type, clones) = StructCopyDecisionTests.Mixed("mixed");

        Assert.Equal(LendForm.Location, LendingConvention.Of(type, clones));
    }

    [Theory]
    [InlineData("owned type parameter", "owned type parameter", "borrowed", false)]
    [InlineData("owned type parameter", "owned type parameter", "frozen", false)]
    [InlineData("owned type parameter", "owned type parameter", "borrowed ref", false)]
    [InlineData("linear type parameter", "linear type parameter", "borrowed", false)]
    [InlineData("owned struct", "owned struct", "borrowed", false)]
    [InlineData("readonly owned struct", "owned type parameter", "borrowed", true)]
    [InlineData("readonly owned struct", "linear type parameter", "borrowed", false)]
    [InlineData("readonly owned struct", "owned type parameter", "frozen", false)]
    public void AByValueBorrowOfAnOwnedTypeParameterUsesLendCopy(string formal, string operand, string tier, bool expected)
    {
        Assert.Equal(expected, LendingConvention.LendsCopy(Declared(Type(formal), tier), Type(operand)));
    }

    internal static IMistType Type(string shape)
    {
        var scope = new Scope(null);
        return shape switch
        {
            "linear struct" => Disciplined(HandBuiltModel.OwnedStruct("Ticket"), SubstructuralDiscipline.Linear),
            "affine struct" => Disciplined(HandBuiltModel.OwnedStruct("Chit"), SubstructuralDiscipline.Affine),
            "owned struct" => HandBuiltModel.OwnedStruct("Gauge"),
            "readonly owned struct" => UsesFragments.Struct("Point", new MemberModifiers { IsOwned = true, IsReadonly = true }),
            "owned class" => HandBuiltModel.OwnedClass("Engine"),
            "linear class" => Disciplined(HandBuiltModel.OwnedClass("Seal"), SubstructuralDiscipline.Linear),
            "refined linear struct" => HandBuiltModel.Refined(Type("linear struct")),
            "linear type parameter" => Constrained(scope, TypeParameterConstraintKind.Linear),
            "affine type parameter" => Constrained(scope, TypeParameterConstraintKind.Affine),
            "type parameter" => new TypeParameter("T", 0, scope, null),
            "owned type parameter" => Constrained(scope, TypeParameterConstraintKind.Owned),
            _ when shape.StartsWith("refined ", StringComparison.Ordinal) => HandBuiltModel.Refined(Type(shape["refined ".Length..])),
            _ when shape.StartsWith("newtype ", StringComparison.Ordinal)
                => new Newtype("Slot", "Probe", scope, null, DeclarationFragments.At<NewtypeDeclarationNode>()) { SourceType = Type(shape["newtype ".Length..]) },
            _ when shape.StartsWith("generic alias ", StringComparison.Ordinal) => GenericAlias(Type(shape["generic alias ".Length..])),
            _ when shape.StartsWith("optional ", StringComparison.Ordinal)
                => new UnionType([Type(shape["optional ".Length..]), new StructType("Void", "Standard", scope, null, null)]),
            _ when shape.StartsWith("union ", StringComparison.Ordinal) => new UnionType([Type(shape["union ".Length..]), Type("owned class")]),
            _ when shape.StartsWith("tuple ", StringComparison.Ordinal) => new TupleType([Type(shape["tuple ".Length..]), Type("readonly owned struct")]),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
    }

    private static ConstructedType GenericAlias(IMistType closing)
    {
        var alias = new TypeAlias("Held<>", "Probe", new Scope(null), null, DeclarationFragments.At<TypeAliasDeclarationNode>());
        alias.AliasedType = DeclarationFragments.Parameter(alias, alias.Scope, "T");
        return new ConstructedType(alias, [closing]);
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