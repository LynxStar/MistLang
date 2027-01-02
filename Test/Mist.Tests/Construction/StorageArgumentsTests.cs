using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class StorageArgumentsTests
{
    private readonly RecordedArguments entities = new();

    [Theory]
    [InlineData("Plain", nameof(StoragePosition.None), "Plain", "Plain")]
    [InlineData("View", nameof(StoragePosition.None), "View refuse-borrowed", null)]
    [InlineData("MaybeView", nameof(StoragePosition.None), "MaybeView refuse-borrowed", null)]
    [InlineData("Maybe", nameof(StoragePosition.None), "Maybe", "Maybe")]
    [InlineData("View", nameof(StoragePosition.ArrayElement), "View", "View")]
    [InlineData("MaybeView", nameof(StoragePosition.ArrayElement), "MaybeView", "MaybeView")]
    [InlineData("Plain", nameof(StoragePosition.ArrayElement), "Plain", "Plain")]
    [InlineData("View", nameof(StoragePosition.ProjectedArgument), "View", "View")]
    [InlineData("Plain", nameof(StoragePosition.ProjectedArgument), "Plain complete:Plain", "Plain")]
    public void AnUnqualifiedArgumentIsPreparedWhenProjectedAndRefusedWhenItResolvesToAViewInAnOrdinarySlot(
        string written, string position, string log, string? expected)
    {
        var node = Assert.IsType<TypeReferenceTypeArgumentTypeArgumentNode>(Argument(written));

        var argument = StorageArguments.ResolvePlain(node, Enum.Parse<StoragePosition>(position), entities);

        AssertResolved(log, expected, argument);
        Assert.All(entities.Refused, refused => Assert.Same(node, refused));
    }

    [Theory]
    [InlineData("borrowed Plain", nameof(StoragePosition.ArrayElement), "Plain", "Borrowed(Plain)")]
    [InlineData("frozen Plain", nameof(StoragePosition.ArrayElement), "Plain", "Frozen(Plain)")]
    [InlineData("readonly ref Plain", nameof(StoragePosition.ArrayElement), "Plain", "ReadonlyRef(Plain)")]
    [InlineData("borrowed Plain", nameof(StoragePosition.ProjectedArgument), "Plain", "Borrowed(Plain)")]
    [InlineData("readonly ref Owner", nameof(StoragePosition.ProjectedArgument), "Owner", "ReadonlyRef(Owner)")]
    [InlineData("owned Owner", nameof(StoragePosition.ArrayElement), "Owner", "Owner")]
    [InlineData("owned Owner", nameof(StoragePosition.ProjectedArgument), "Owner complete:Owner", "Owned(Owner)")]
    [InlineData("owned Open", nameof(StoragePosition.ArrayElement), "Open", "Open")]
    [InlineData("owned Open", nameof(StoragePosition.ProjectedArgument), "Open", "Owned(Open)")]
    [InlineData("owned Shared", nameof(StoragePosition.ArrayElement), "Shared refuse-owned", null)]
    [InlineData("owned Plain", nameof(StoragePosition.ArrayElement), "Plain refuse-owned", null)]
    [InlineData("owned Plain", nameof(StoragePosition.ProjectedArgument), "Plain complete:Plain refuse-owned", null)]
    [InlineData("owned View", nameof(StoragePosition.ProjectedArgument), "View refuse-owned", null)]
    public void ALoneQualifiedArgumentTakesItsModeAndKeepsOwnedOnlyInAProjectedSlot(string written, string position, string log, string? expected)
    {
        var node = Qualified(written);

        var argument = StorageArguments.Resolve(node, Enum.Parse<StoragePosition>(position), entities);

        AssertResolved(log, expected, argument);
        Assert.All(entities.Refused, refused => Assert.Same(node.First, refused));
    }

    [Theory]
    [InlineData("borrowed Plain")]
    [InlineData("owned Owner")]
    [InlineData("Plain | borrowed Other")]
    public void AQualifiedArgumentInAnOrdinarySlotIsRefusedBeforeItsNamesResolve(string written)
    {
        var node = Qualified(written);

        var argument = StorageArguments.Resolve(node, StoragePosition.None, entities);

        AssertResolved("refuse-borrowed", null, argument);
        Assert.Same(node, Assert.Single(entities.Refused));
    }

    [Theory]
    [InlineData("Last | Plain | borrowed Other | frozen Last | Plain", nameof(StoragePosition.ArrayElement),
        "Other Last Plain Last Plain", "Last|Plain|Borrowed(Other)|Frozen(Last)|Plain")]
    [InlineData("Plain | owned Owner", nameof(StoragePosition.ProjectedArgument), "Owner complete:Owner Plain", "Plain|Owner")]
    [InlineData("owned Owner | Plain | owned Open", nameof(StoragePosition.ProjectedArgument), "Owner complete:Owner Plain Open", "Owner|Plain|Open")]
    [InlineData("owned Owner | Plain | owned Other", nameof(StoragePosition.ProjectedArgument),
        "Owner complete:Owner Plain Other complete:Other refuse-owned", "Owner|Plain|error")]
    [InlineData("Plain | owned Other | owned Owner", nameof(StoragePosition.ArrayElement), "Other refuse-owned Plain Owner", "Plain|error|Owner")]
    public void AlternativesUniteInWrittenOrderAfterTheFirstQualifiedOneResolves(string written, string position, string log, string expected)
    {
        var argument = StorageArguments.Resolve(Qualified(written), Enum.Parse<StoragePosition>(position), entities);

        AssertResolved(log, expected, argument);
    }

    [Fact]
    public void AnAlternativeIsRefusedAtItsOwnQualifier()
    {
        var node = Qualified("owned Owner | owned Plain");

        _ = StorageArguments.Resolve(node, StoragePosition.ArrayElement, entities);

        var second = Assert.IsType<QualifiedStorageStorageAlternativeNode>(Assert.Single(node.StorageAlternatives));
        Assert.Same(second.Qualified, Assert.Single(entities.Refused));
    }

    [Fact]
    public void AReferenceWithoutReadonlyAddsNoQualification()
    {
        var referent = ParsedSyntax.TypeReference("Plain").First;
        var node = new QualifiedTypeArgumentTypeArgumentNode
        {
            SingleTypeRefs = [],
            StorageAlternatives = [],
            First = new QualifiedAlternativeNode { Qualifier = new RefSpecifierOwnershipSpecifierNode(), Referent = referent },
        };

        var argument = StorageArguments.Resolve(node, StoragePosition.ArrayElement, entities);

        AssertResolved("Plain", "Unrestricted(Plain)", argument);
    }

    private void AssertResolved(string log, string? expected, IMistType argument)
    {
        Assert.Equal(log, string.Join(" ", entities.Log));
        Assert.Same(expected is null ? ErrorType.Instance : entities.Named(expected), argument);
    }

    private static TypeArgumentNode Argument(string written)
    {
        return RecordedArguments.Written($"<{written}>").TypeArgument;
    }

    private static QualifiedTypeArgumentTypeArgumentNode Qualified(string written)
    {
        return Assert.IsType<QualifiedTypeArgumentTypeArgumentNode>(Argument(written));
    }
}