// Asserted on the MODEL: a positional element and a slice scrutinee DIFFERENT types -- an element and a
// sub-sequence -- yet a slice typed as an element still emits `.. var middle`, which Roslyn types
// correctly by itself. The negatives are compile failures and so exist nowhere else.

using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ListPatternResolutionTests
{
    private readonly BindingFragments f = new();
    private readonly ConstructedType numbers;
    private readonly ClassType ledger;
    private readonly ClassType greeter = HandBuiltModel.Class("Greeter");

    public ListPatternResolutionTests()
    {
        numbers = PatternBindingTypes.IntegerArray(f);
        ledger = HandBuiltModel.Class("Ledger");
        var integer = f.Built.Type("Int32");
        var text = f.Built.Type("String");
        _ = PatternBindingTypes.Property(ledger, "Count", integer);
        ledger.IndexersList.Add(new Indexer(text, [new Parameter("key", text)], DeclarationFragments.Public)
        {
            DeclaringType = ledger,
            Getter = new PropertyAccessor(),
        });
        ledger.IndexersList.Add(new Indexer(integer, [new Parameter("i", integer)], DeclarationFragments.Public)
        {
            DeclaringType = ledger,
            Getter = new PropertyAccessor(),
        });
    }

    [Fact]
    public void APositionalListPatternCarriesOneElementPerPosition()
    {
        var pattern = BindListPattern("[10, 20]", numbers);

        Assert.Equal(2, pattern.Elements.Count);
        Assert.All(pattern.Elements, element => Assert.False(element.IsSlice));
        Assert.Null(pattern.Binding);
    }

    [Fact]
    public void EachPositionalElementIsTypedByTheScrutineesElement()
    {
        var pattern = BindListPattern("[var a, var b]", numbers);

        Assert.Equal(
            ["Standard.Int32", "Standard.Int32"],
            pattern.Elements.Select(element => element.Subpattern!.NarrowedType.FullyQualifiedName));
    }

    [Fact]
    public void APositionalElementIsTypedByTheIndexerAPositionSelects_NotTheFirstDeclared()
    {
        var pattern = BindListPattern("[var a, var b]", ledger);

        Assert.Equal(
            ["Standard.Int32", "Standard.Int32"],
            pattern.Elements.Select(element => element.Subpattern!.NarrowedType.FullyQualifiedName));
    }

    /// <summary>
    /// Both types are asserted together because a slice typed as its element is the failure to rule out.
    /// </summary>
    [Fact]
    public void ASliceIsTypedByTheSubsequence_NotByTheElement()
    {
        var pattern = BindListPattern("[var first, .. var middle, var last]", numbers);

        var slice = Assert.Single(pattern.Elements, element => element.IsSlice);
        var sliceType = Assert.IsType<ConstructedType>(slice.Subpattern!.NarrowedType);

        Assert.Equal("Standard.Array<,>", sliceType.Definition.FullyQualifiedName);
        Assert.Equal("Standard.Int32", sliceType.TypeArguments[0].FullyQualifiedName);

        Assert.Equal(
            ["Standard.Int32", "Standard.Int32"],
            pattern.Elements
                .Where(element => !element.IsSlice)
                .Select(element => element.Subpattern!.NarrowedType.FullyQualifiedName));
    }

    /// <summary>
    /// Every binder a list pattern contributes lives on an element, the slice included, which is what
    /// <see cref="Pattern.Binding"/> being singular per node means here -- the grammar spells no trailing
    /// name for a list pattern at all.
    /// </summary>
    [Fact]
    public void TheBindersLiveOnTheElements_IncludingTheSlices()
    {
        var pattern = BindListPattern("[var first, .. var middle, var last]", numbers);

        Assert.Equal(
            ["first", "middle", "last"],
            pattern.Elements.Select(element => element.Subpattern!.Binding?.Name));
        Assert.Null(pattern.Binding);
    }

    [Fact]
    public void AnElementSubpatternMayBeRelational()
    {
        var pattern = BindListPattern("[> 0, > 0]", numbers);

        Assert.All(pattern.Elements, element => Assert.IsType<ComparisonPattern>(element.Subpattern));
    }

    [Fact]
    public void MoreThanOneSliceIsRefused()
    {
        _ = f.BindPattern("[.. var a, 30, .. var b]", numbers);

        _ = Assert.Single(f.Errors("MIST0357"));
    }

    [Fact]
    public void AScrutineeThatCannotBeIndexedIsRefused()
    {
        _ = f.BindPattern("[var a]", greeter);

        _ = Assert.Single(f.Errors("MIST0356"));
    }

    /// <summary>
    /// Refused where a tuple pattern would type-test, and the asymmetry is C#'s: a tuple pattern can
    /// name the ValueTuple ahead of itself, but <c>[...]</c> is the only spelling C# has for a list
    /// pattern and it requires a countable scrutinee, so there is no type to name first.
    /// </summary>
    [Fact]
    public void AnUnknownScrutineeIsRefusedRatherThanTypeTested()
    {
        _ = f.BindPattern("[var a]", UnknownType.Instance);

        _ = Assert.Single(f.Errors("MIST0356"));
    }

    [Fact]
    public void AnElementBinderUnderOrIsRefused()
    {
        _ = f.BindPattern("[var a, 20] or [10, var b]", numbers);

        Assert.Equal(2, f.Errors("MIST0348").Count());
    }

    [Fact]
    public void ASliceBinderUnderNotIsRefused()
    {
        _ = f.BindPattern("not [.. var middle]", numbers);

        _ = Assert.Single(f.Errors("MIST0348"));
    }

    [Fact]
    public void ADiscardSliceIsMarkedAsASliceAndCarriesNoSubpattern()
    {
        var pattern = BindListPattern("[10, ..]", numbers);

        var slice = Assert.Single(pattern.Elements, element => element.IsSlice);
        Assert.Null(slice.Subpattern);
    }

    private ListPattern BindListPattern(string text, IMistType input)
    {
        var pattern = Assert.IsType<ListPattern>(f.BindPattern(text, input));
        Assert.False(pattern.IsFailed);
        Assert.Same(input, pattern.NarrowedType);
        return pattern;
    }
}