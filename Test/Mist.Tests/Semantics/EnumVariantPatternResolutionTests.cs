// An enum variant in pattern position, asserted on the MODEL. Output cannot carry any of this: a
// program that prints True for `d is Direction.North` is equally consistent with a type test that
// happened to succeed, and the load-bearing claim is that the dotted name resolved as a VALUE at
// all. The negatives -- a dotted name that is NOT a variant, which must keep reporting an unresolved
// type -- are compile failures and exist nowhere else.

using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class EnumVariantPatternResolutionTests
{
    private readonly BindingFragments f = new();
    private readonly EnumType direction;
    private readonly EnumType level;
    private readonly ClassType animal = HandBuiltModel.Class("Animal");

    public EnumVariantPatternResolutionTests()
    {
        direction = HandBuiltModel.Enum("Direction", f.Built.Type("Int32"));
        direction.MembersList.AddRange([new("North", false, null), new("South", false, null)]);
        level = HandBuiltModel.Enum("Level", f.Built.Type("String"));
        level.MembersList.AddRange([new("Info", false, null), new("Warning", false, null)]);
        var outer = HandBuiltModel.Class("Outer");
        outer.NestedTypes.Add(new ClassType("Inner", "Probe", outer.Scope, outer, null)
        {
            Modifiers = DeclarationFragments.Public,
        });
        f.Register(outer);
        f.Register(direction);
        f.Register(level);
        f.Register(animal);
        _ = f.Local("d", direction);
    }

    [Fact]
    public void AnEnumVariantPattern_IsAnEqualityComparison()
    {
        var comparison = Assert.IsType<ComparisonPattern>(f.BindPattern("Direction.North", direction));

        Assert.Equal(ComparisonKind.Equal, comparison.Kind);
        var bound = Assert.IsType<MemberAccessExpression>(comparison.Bound);
        Assert.Equal("North", bound.MemberName);
        Assert.Equal("Probe.Direction", bound.Type.FullyQualifiedName);
    }

    /// <summary>
    /// A Mist variant is a VALUE, so <c>Direction.North</c> names no
    /// type -- and the reading has to be tried BEFORE type resolution, which reports what it cannot find
    /// rather than declining. A test that only checked the bound pattern would pass with the diagnostic
    /// still being emitted alongside it.
    /// </summary>
    [Fact]
    public void AnEnumVariantPattern_ResolvesAsAValueWithoutReportingAnUnresolvedType()
    {
        _ = f.BindPattern("Direction.North", direction);

        Assert.Empty(f.Errors("MIST0298"));
        Assert.Empty(f.Errors());
    }

    [Fact]
    public void AVariantPattern_NarrowsNothingAndKeepsNothing()
    {
        var pattern = Assert.IsAssignableFrom<Pattern>(f.BindPattern("Direction.South", direction));

        Assert.Equal("Probe.Direction", pattern.NarrowedType.FullyQualifiedName);
        Assert.Null(pattern.Binding);
    }

    [Fact]
    public void AnIsExpressionOverAVariant_StillTypesAsBoolean()
    {
        Assert.Equal("Standard.Boolean", f.BindRelational("d is Direction.North").Type.FullyQualifiedName);
    }

    [Fact]
    public void AVariantOverAnyUnderlyingType_Binds()
    {
        _ = Assert.IsType<ComparisonPattern>(f.BindPattern("Level.Warning", level));
        Assert.Empty(f.Errors());
    }

    [Fact]
    public void AVariantPattern_IsReadFromTheNameRatherThanTheScrutinee()
    {
        _ = Assert.IsType<ComparisonPattern>(f.BindPattern("Direction.North", UnknownType.Instance));
        Assert.Empty(f.Errors());
    }

    [Fact]
    public void AnUndottedTypeName_StaysATypeTest()
    {
        _ = Assert.IsType<TypeTestPattern>(f.BindPattern("Animal", animal));
    }

    [Fact]
    public void ADottedTypeName_StaysATypeTest()
    {
        var pattern = Assert.IsType<TypeTestPattern>(f.BindPattern("Outer.Inner", UnknownType.Instance));

        Assert.Equal("Probe.Outer.Inner", pattern.NarrowedType.FullyQualifiedName);
        Assert.Empty(f.Errors());
    }

    [Fact]
    public void ADottedNameQualifiedByANonEnum_FallsBackToReportingAnUnresolvedType()
    {
        _ = f.BindPattern("Animal.Nope", UnknownType.Instance);
        _ = Assert.Single(f.Errors("MIST0298"));
    }

    [Fact]
    public void AVariantNameTheEnumDoesNotDeclare_FallsBackToReportingAnUnresolvedType()
    {
        _ = f.BindPattern("Direction.Up", direction);
        _ = Assert.Single(f.Errors("MIST0298"));
    }

    [Fact]
    public void AVariantPattern_BindsInASwitchArm()
    {
        var switchExpression = Assert.IsType<SwitchExpression>(
            f.BindPostfix("""d switch { Direction.North => "up", _ => "other" }"""));

        _ = Assert.IsType<ComparisonPattern>(switchExpression.Arms[0].Pattern);
        Assert.Empty(f.Errors());
    }

    [Fact]
    public void AVariantUnderACombinator_BindsAndIsLeftForEmissionToRefuse()
    {
        var disjunction = Assert.IsType<DisjunctionPattern>(
            f.BindPattern("Direction.North or Direction.South", direction));

        Assert.Equal(2, disjunction.Operands.Count);
        Assert.Empty(f.Errors());
    }

}