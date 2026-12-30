// Pattern binding and the SCOPE of what a pattern introduces, asserted on the MODEL. No sample can
// carry the binding-scope boundary: a sample that compiles proves a binding IS reachable somewhere,
// and the claim being made is where it stops being reachable. Those cases are compile failures, so
// they exist only here.

using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class PatternResolutionTests
{
    private readonly BindingFragments f = new();
    private readonly ClassType animal;

    public PatternResolutionTests()
    {
        (animal, _) = PatternBindingTypes.AnimalAndDog(f);
        _ = PatternBindingTypes.Box(f);
        f.Register(f.Built.Type("Char"));
        _ = f.Local("u", UnknownType.Instance);
        _ = f.Local("a", animal);
    }

    [Fact]
    public void ATypePatternBinding_HasTheTestedType()
    {
        var narrowed = BranchLocal("if (u is int i) { var probe = i; }");

        Assert.Equal("Standard.Int32", narrowed.Type.FullyQualifiedName);
    }

    [Fact]
    public void ATypePatternBinding_NarrowsAwayFromTheScrutineesType()
    {
        var narrowed = BranchLocal("if (a is Dog d) { var probe = d; }");

        Assert.Equal("Probe.Dog", narrowed.Type.FullyQualifiedName);
    }

    [Fact]
    public void AConstructedGenericTypePattern_KeepsItsTypeArgument()
    {
        var narrowed = BranchLocal("if (u is Box<int> bx) { var probe = bx; }");

        var constructed = Assert.IsType<ConstructedType>(narrowed.Type);
        Assert.Equal("Standard.Int32", Assert.Single(constructed.TypeArguments).FullyQualifiedName);
    }

    [Fact]
    public void AVarPattern_NarrowsToTheScrutineesStaticType()
    {
        var caught = BranchLocal("if (u is var v) { var probe = v; }");

        _ = Assert.IsType<UnknownType>(caught.Type);
    }

    [Fact]
    public void AnIsExpression_TypesAsBoolean()
    {
        var local = f.BindRelational("u is int");

        Assert.Equal("Standard.Boolean", local.Type.FullyQualifiedName);
    }

    [Fact]
    public void ANamedTypePattern_KeepsItsBinding()
    {
        var pattern = Assert.IsAssignableFrom<Pattern>(f.BindPattern("int i", UnknownType.Instance));

        Assert.Equal("Standard.Int32", pattern.NarrowedType.FullyQualifiedName);
        Assert.NotNull(pattern.Binding);
        Assert.Equal("i", pattern.Binding.Name);
    }

    [Fact]
    public void ADiscardNamedTypePattern_StillTestsTheTypeAndKeepsNothing()
    {
        var pattern = Assert.IsAssignableFrom<Pattern>(f.BindPattern("int _", UnknownType.Instance));

        _ = Assert.IsType<TypeTestPattern>(pattern);
        Assert.Equal("Standard.Int32", pattern.NarrowedType.FullyQualifiedName);
        Assert.Null(pattern.Binding);
    }

    [Fact]
    public void ABareTypePattern_KeepsNothing()
    {
        var pattern = Assert.IsAssignableFrom<Pattern>(f.BindPattern("Dog", animal));

        _ = Assert.IsType<TypeTestPattern>(pattern);
        Assert.Equal("Probe.Dog", pattern.NarrowedType.FullyQualifiedName);
        Assert.Null(pattern.Binding);
    }

    [Fact]
    public void AllThreeCatchAllForms_ClassifyAsCatchAll()
    {
        _ = Assert.IsType<CatchAllPattern>(f.BindPattern("var v", UnknownType.Instance));
        _ = Assert.IsType<CatchAllPattern>(f.BindPattern("var _", UnknownType.Instance));
        _ = Assert.IsType<CatchAllPattern>(f.BindPattern("_", UnknownType.Instance));
    }

    [Fact]
    public void ADiscardedCatchAll_KeepsNothingWhileAVarPatternDoes()
    {
        Assert.Null(Assert.IsType<CatchAllPattern>(f.BindPattern("var _", UnknownType.Instance)).Binding);
        Assert.Null(Assert.IsType<CatchAllPattern>(f.BindPattern("_", UnknownType.Instance)).Binding);
        Assert.NotNull(Assert.IsType<CatchAllPattern>(f.BindPattern("var v", UnknownType.Instance)).Binding);
    }

    /// <summary>
    /// An emission that writes the test as the condition and hoists the binding into the branch cannot
    /// express this: the binding would not exist yet where this conjunction reads it.
    /// </summary>
    [Fact]
    public void ATypePatternBinding_IsReadableLaterInItsOwnCondition()
    {
        _ = f.BindStatement("if (u is int i && i > 0) { }");

        Assert.Empty(f.Errors("MIST0296"));
    }

    [Fact]
    public void ATypePatternBinding_IsReadableInTheGuardedBranch()
    {
        _ = f.BindStatement("if (u is int i) { var probe = i; }");

        Assert.Empty(f.Errors("MIST0296"));
    }

    [Fact]
    public void ATypePatternBinding_IsNotReadableInTheElseBranch()
    {
        _ = f.BindStatement("if (u is int i) { } else { var probe = i; }");

        _ = Assert.Single(f.Errors("MIST0296"));
    }

    [Fact]
    public void ATypePatternBinding_IsNotReadableAfterTheIf()
    {
        _ = f.BindStatements("if (u is int i) { } var probe = i;");

        _ = Assert.Single(f.Errors("MIST0296"));
    }

    [Fact]
    public void SiblingConditions_MayReuseABindingName()
    {
        _ = f.BindStatements("if (u is int i) { } if (u is string i) { }");

        Assert.Empty(f.Errors("MIST0367"));
        Assert.Empty(f.Errors("MIST0296"));
    }

    [Fact]
    public void AWhileConditionsBinding_IsReadableInTheLoopBody()
    {
        _ = f.BindStatement("while (u is int i) { var probe = i; u = \"done\"; }");

        Assert.Empty(f.Errors("MIST0296"));
    }

    [Fact]
    public void AConstantPattern_IsAnEqualityComparison()
    {
        var comparison = Assert.IsType<ComparisonPattern>(f.BindPattern("42", f.Built.Type("Int32")));

        Assert.Equal(ComparisonKind.Equal, comparison.Kind);
        Assert.Equal(42, Assert.IsType<LiteralExpression>(comparison.Bound).Value);
    }

    [Fact]
    public void EachRelationalPattern_CarriesItsOwnOperator()
    {
        Assert.Equal(ComparisonKind.LessThan, KindOf("< 10"));
        Assert.Equal(ComparisonKind.GreaterThan, KindOf("> 10"));
        Assert.Equal(ComparisonKind.LessThanOrEqual, KindOf("<= 10"));
        Assert.Equal(ComparisonKind.GreaterThanOrEqual, KindOf(">= 10"));
    }

    [Theory]
    [InlineData("\"mist\"", "String")]
    [InlineData("'a'", "Char")]
    [InlineData("true", "Boolean")]
    [InlineData("1.5", "Double")]
    public void EveryPrimitiveConstantForm_Binds(string text, string inputType)
    {
        _ = Assert.IsType<ComparisonPattern>(f.BindPattern(text, f.Built.Type(inputType)));
    }

    /// <summary>
    /// A value test says nothing about which type holds the value, so it must not narrow.
    /// </summary>
    [Fact]
    public void AComparisonPattern_NarrowsNothing()
    {
        var pattern = Assert.IsType<ComparisonPattern>(f.BindPattern("> 5", f.Built.Type("Int32")));

        Assert.Equal("Standard.Int32", pattern.NarrowedType.FullyQualifiedName);
        Assert.Null(pattern.Binding);
    }

    /// <summary>
    /// Three operands, because two cannot catch the trap: the generated Right slot holds the LAST
    /// repeated operand and also appears in the array, so a fold reading Left and Right drops the middle
    /// one and still passes every two-operand test.
    /// </summary>
    [Fact]
    public void AThreeOperandDisjunction_KeepsItsMiddleOperand()
    {
        var disjunction = Assert.IsType<DisjunctionPattern>(f.BindPattern("1 or 3 or 5", f.Built.Type("Int32")));

        Assert.Equal(3, disjunction.Operands.Count);
    }

    [Fact]
    public void AThreeOperandConjunction_KeepsItsMiddleOperand()
    {
        var conjunction = Assert.IsType<ConjunctionPattern>(
            f.BindPattern("> 0 and < 100 and not 50", f.Built.Type("Int32")));

        Assert.Equal(3, conjunction.Operands.Count);
    }

    /// <summary>
    /// Matching a conjunction requires every operand, so each sees what its predecessors proved. C#
    /// narrows the same way and emission hands it the pattern verbatim, so a wider answer here would put
    /// the model at odds with the C# it produced.
    /// </summary>
    [Fact]
    public void AConjunction_NarrowsAsItGoes()
    {
        var conjunction = Assert.IsType<ConjunctionPattern>(f.BindPattern("Dog and var d", animal));

        Assert.Equal("Probe.Dog", conjunction.NarrowedType.FullyQualifiedName);
        Assert.Equal("Probe.Dog", Assert.Single(conjunction.Operands.Skip(1)).NarrowedType.FullyQualifiedName);
    }

    /// <summary>
    /// A disjunction declines to narrow to the union of its operands even though a match proves it.
    /// Interning that union would add a carrier struct to the emitted output as a side effect of writing
    /// a pattern, because the emitter discovers carriers by reading the interner.
    /// </summary>
    [Fact]
    public void ADisjunction_NarrowsToTheScrutineeAndInternsNoUnion()
    {
        var pattern = Assert.IsType<DisjunctionPattern>(f.BindPattern("int or string", UnknownType.Instance));

        Assert.Same(UnknownType.Instance, pattern.NarrowedType);
        Assert.Empty(f.Built.Interner.UnionTypes);

        _ = f.BindStatement("int | string w = 1;");
        Assert.NotEmpty(f.Built.Interner.UnionTypes);
    }

    [Fact]
    public void ANegation_NarrowsNothingAndKeepsNothing()
    {
        var negated = Assert.IsType<NegatedPattern>(f.BindPattern("not int", UnknownType.Instance));

        _ = Assert.IsType<UnknownType>(negated.NarrowedType);
        Assert.Null(negated.Binding);
    }

    /// <summary>
    /// Grouping is not modelled: the parentheses are dropped here and re-derived from precedence at
    /// emission, as they are for expressions.
    /// </summary>
    [Fact]
    public void AGroupedPattern_BindsToWhatItWraps()
    {
        _ = Assert.IsType<TypeTestPattern>(f.BindPattern("(int)", UnknownType.Instance));
        _ = Assert.IsType<DisjunctionPattern>(f.BindPattern("(1 or 2)", f.Built.Type("Int32")));
    }

    [Fact]
    public void AConjunctionOperand_MayBind()
    {
        var conjunction = Assert.IsType<ConjunctionPattern>(f.BindPattern("int i and > 40", UnknownType.Instance));

        Assert.Empty(f.Errors("MIST0348"));
        Assert.Equal("i", Assert.Single(conjunction.Operands.Take(1)).Binding?.Name);
    }

    [Fact]
    public void ADisjunctionOperand_MayNotBind()
    {
        _ = f.BindPattern("int i or string", UnknownType.Instance);

        _ = Assert.Single(f.Errors("MIST0348"));
    }

    [Fact]
    public void ANegatedOperand_MayNotBind()
    {
        _ = f.BindPattern("not int i", UnknownType.Instance);

        _ = Assert.Single(f.Errors("MIST0348"));
    }

    /// <summary>
    /// The ban reaches through grouping and through a nesting conjunction, since what forbids the binding
    /// is the disjunction above it rather than its own position.
    /// </summary>
    [Fact]
    public void TheBanOnBinding_ReachesNestedPatterns()
    {
        _ = f.BindPattern("(int i or string)", UnknownType.Instance);
        _ = Assert.Single(f.Errors("MIST0348"));

        _ = f.BindPattern("(int i or string) and not Dog", UnknownType.Instance);
        Assert.Equal(2, f.Errors("MIST0348").Count());
    }

    /// <summary>
    /// A rejected binding does not stop the pattern being built, so nothing declares the name and the
    /// second error is a consequence of the first rather than a separate fault.
    /// </summary>
    [Fact]
    public void ARejectedBinding_IsNotDeclared()
    {
        _ = f.BindStatement("if (u is int i or string) { var probe = i; }");

        _ = Assert.Single(f.Errors("MIST0348"));
        _ = Assert.Single(f.Errors("MIST0296"));
    }

    [Fact]
    public void AnUnresolvableTestedType_ErrorsOnceAndDoesNotPark()
    {
        _ = Assert.IsType<ErrorExpression>(f.BindRelational("u is Nonexistent n"));

        _ = Assert.Single(f.Errors("MIST0298"));
    }

    private ComparisonKind KindOf(string text)
    {
        return Assert.IsType<ComparisonPattern>(f.BindPattern(text, f.Built.Type("Int32"))).Kind;
    }

    private LocalVariable BranchLocal(string statement)
    {
        var branch = Assert.IsType<IfStatement>(f.BindStatement(statement));
        return Assert.IsType<LocalDeclarationStatement>(Assert.Single(branch.ThenBranch.Statements)).Local;
    }
}