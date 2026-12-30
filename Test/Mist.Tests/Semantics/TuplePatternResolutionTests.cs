// Tuple positional patterns: which grammar alternative a spelling takes, what each element position
// is typed by, and whether matching type-tests or only deconstructs. Asserted on the MODEL because
// output cannot tell these apart -- a program that prints the right answer says only that SOME match
// happened, where the thing that makes the C# correct is whether the tuple type is tested at
// runtime, which is a different construct and not a different spelling. The negatives are compile
// failures and so exist nowhere else.

using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class TuplePatternResolutionTests
{
    private readonly BindingFragments f = new();
    private readonly TupleType coords;
    private readonly TupleType pair;
    private readonly TupleType mystery;
    private readonly TupleType nested;

    public TuplePatternResolutionTests()
    {
        var integer = f.Built.Type("Int32");
        var text = f.Built.Type("String");
        var unknown = UnknownType.Instance;
        var interner = f.Built.Interner;
        coords = interner.GetOrCreateTupleType([integer, integer]);
        pair = interner.GetOrCreateTupleType([integer, text]);
        mystery = interner.GetOrCreateTupleType([unknown, unknown]);
        nested = interner.GetOrCreateTupleType([coords, text]);
        _ = f.Local("u", unknown);
        _ = f.Local("pair", pair);
    }

    /// <summary>
    /// The four spellings below take THREE different grammar alternatives, and nothing but the trailing
    /// name decides which: <c>(int, string)</c> is a valid type reference, so the type alternative claims
    /// any tuple that is followed by one. Recorded as the model each reading produces, since that is the
    /// consequence -- a type pattern narrows to one type and keeps one name, a tuple pattern carries an
    /// element pattern per position.
    /// </summary>
    [Fact]
    public void ATupleWithNoTrailingName_ReadsAsATuplePattern()
    {
        var pattern = Assert.IsType<TuplePattern>(f.BindPattern("(int, string)", mystery));

        Assert.Equal(2, pattern.Elements.Count);
        Assert.All(pattern.Elements, element => Assert.IsType<TypeTestPattern>(element));
        Assert.Null(pattern.Binding);
    }

    [Fact]
    public void ATupleWithNamedElementsAndNoTrailingName_ReadsAsATuplePattern()
    {
        var pattern = Assert.IsType<TuplePattern>(f.BindPattern("(int i, string s)", mystery));

        Assert.Equal(["i", "s"], pattern.Elements.Select(element => element.Binding?.Name));
        Assert.Null(pattern.Binding);
    }

    [Fact]
    public void AnUnnamedTupleWithATrailingName_ReadsAsAPlainTypeTest()
    {
        var pattern = Assert.IsType<TypeTestPattern>(f.BindPattern("(int, string) whole", UnknownType.Instance));

        Assert.Equal("whole", pattern.Binding?.Name);
        _ = Assert.IsType<TupleType>(pattern.NarrowedType);
    }

    [Fact]
    public void ANamedTupleWithATrailingName_LiftsItsElementNamesIntoLocals()
    {
        var pattern = Assert.IsType<TuplePattern>(f.BindPattern("(int x, int y) whole", UnknownType.Instance));

        Assert.Equal(["x", "y"], pattern.Elements.Select(element => element.Binding?.Name));
        Assert.Equal("whole", pattern.Binding?.Name);
    }

    [Fact]
    public void TheWholeValueBindingIsTypedByTheUNNAMEDTuple_SoElementNamesAreNotAlsoMembers()
    {
        var pattern = Assert.IsType<TuplePattern>(f.BindPattern("(int x, int y) whole", UnknownType.Instance));

        _ = Assert.IsType<TupleType>(pattern.Binding?.Type);
        BindsCleanly("if (u is (int x, int y) whole) { var probe = $\"{x}{y}{whole.Item1}\"; }");

        _ = f.BindStatement("if (u is (int x, int y) whole) { var probe = whole.x; }");
        _ = Assert.Single(f.Errors("MIST0301"));
    }

    [Fact]
    public void EachElementIsTypedByTheScrutineesElementAtThatPosition()
    {
        var pattern = Assert.IsType<TuplePattern>(f.BindPattern("(var n, var s)", pair));

        Assert.Equal(
            ["Standard.Int32", "Standard.String"],
            pattern.Elements.Select(element => element.NarrowedType.FullyQualifiedName));
    }

    [Fact]
    public void ANestedTuplePatternScrutineesTheElementTheOuterOneHeld()
    {
        var outer = Assert.IsType<TuplePattern>(f.BindPattern("((var a, var b), \"label\")", nested));
        var inner = Assert.IsType<TuplePattern>(outer.Elements[0]);

        Assert.Equal(
            ["Standard.Int32", "Standard.Int32"],
            inner.Elements.Select(element => element.NarrowedType.FullyQualifiedName));
    }

    [Fact]
    public void ATupleScrutineeIsOnlyDECONSTRUCTED_WithNoRuntimeTypeTest()
    {
        var pattern = Assert.IsType<TuplePattern>(f.BindPattern("(var a, var b)", coords));

        Assert.Null(pattern.TestedType);
    }

    [Fact]
    public void AnUnknownScrutineeIsTYPETESTED_AgainstTheTupleItsElementsName()
    {
        var pattern = Assert.IsType<TuplePattern>(f.BindPattern("(int, string)", UnknownType.Instance));

        Assert.Equal("(Int32, String)", pattern.TestedType?.Name);
    }

    [Fact]
    public void AnUnknownScrutineeWhoseElementsTestVALUES_ParksWithoutADiagnostic()
    {
        _ = Assert.IsType<UnresolvedExpression>(f.BindRelational("u is (0, 0)"));
        Assert.Empty(f.Errors());

        _ = Assert.IsType<TuplePattern>(f.BindPattern("(int, string)", UnknownType.Instance));
    }

    [Fact]
    public void AnArityOtherThanTheScrutineesIsRefused()
    {
        _ = f.BindPattern("(var a, var b, var c)", coords);

        _ = Assert.Single(f.Errors("MIST0351"));
    }

    [Fact]
    public void AScrutineeThatIsNeitherATupleNorUnknownIsRefused()
    {
        _ = f.BindPattern("(var a, var b)", HandBuiltModel.Class("Greeter"));

        _ = Assert.Single(f.Errors("MIST0352"));
    }

    [Fact]
    public void AnElementBinderUnderOr_IsRefused()
    {
        _ = f.BindPattern("(var a, 2) or (1, var b)", coords);

        Assert.Equal(2, f.Errors("MIST0348").Count());
    }

    [Fact]
    public void AnElementBinderUnderNot_IsRefused()
    {
        _ = f.BindPattern("not (var a, var b)", coords);

        Assert.Equal(2, f.Errors("MIST0348").Count());
    }

    [Fact]
    public void ALiftedElementNameUnderNot_IsRefused()
    {
        _ = f.BindPattern("not (int x, int y) whole", UnknownType.Instance);

        Assert.Equal(3, f.Errors("MIST0348").Count());
    }

    [Fact]
    public void AnElementBinderInAConjunction_IsPermitted()
    {
        _ = f.BindPattern("(1, 2) and (var a, var b)", coords);
        Assert.Empty(f.Errors());
    }

    [Fact]
    public void EveryElementBinder_IsReadableInTheGuardedBranch()
    {
        BindsCleanly("if (pair is (var n, var s)) { var probe = $\"{n}{s}\"; }");
    }

    [Fact]
    public void AnElementBinder_IsNotReadableAfterTheIf()
    {
        _ = f.BindStatements("if (pair is (var n, var s)) { } var probe = n;");

        _ = Assert.Single(f.Errors("MIST0296"));
    }

    private void BindsCleanly(string statement)
    {
        _ = f.BindStatement(statement);
        Assert.Empty(f.Errors());
    }
}