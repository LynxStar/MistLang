using Mist.ProgramModel.Model.Enums;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PurityAssertions;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class FrozenInputTests
{
    private const string Writes = "MIST0137";
    private const string CallsImpure = "MIST0139";
    private const string StoresUnowned = "MIST0141";
    private const string ReadsMutable = "MIST0138";

    private readonly PurityFragments fragments = new();

    [Fact]
    public void RefLocalOverARefReturningCallOnAFrozenReceiver()
    {
        Refused(fragments.RefReturningCall(OwnershipKind.Frozen, throughLocal: true), Writes, "a frozen input");
    }

    [Fact]
    public void WriteThroughARefReturningCallOnAFrozenReceiver()
    {
        Refused(fragments.RefReturningCall(OwnershipKind.Frozen, throughLocal: false), Writes, "a frozen input");
    }

    [Fact]
    public void ARefReturnedByALocalMemberOfAnOwnedReceiver_IsTheScopesOwn()
    {
        Assert.Empty(fragments.RefReturningCall(OwnershipKind.Owned, throughLocal: true));
    }

    [Fact]
    public void ListEnumeratorStructCopyObservesTheList()
    {
        Refused(fragments.PureMethodAdvancesAnIntrinsicEnumeratorCopy(), CallsImpure, "'MoveNext'");
    }

    [Fact]
    public void ParamsArrayPassedDirectlyIsTreatedAsTheCalleesOwn()
    {
        Refused(fragments.PureMethodWritesItsParamsArray(), Writes, "'xs'");
    }

    [Fact]
    public void PureMethodStoresAReadonlyClassHoldingAnOwnedMutableField()
    {
        Refused(fragments.PureMethodStoresAReadonlyClass(fragments.Holding(ownedBox: true)), StoresUnowned, "'ext'");
    }

    [Fact]
    public void PureMethodStoresAReadonlyClassWithASettableProperty()
    {
        Refused(fragments.PureMethodStoresAReadonlyClass(fragments.Settable()), StoresUnowned, "'ext'");
    }

    [Fact]
    public void AReadonlyClassHoldingOnlyStableValues_StillCannotChange()
    {
        Assert.Empty(fragments.PureMethodStoresAReadonlyClass(fragments.Holding(ownedBox: false)));
    }

    [Fact]
    public void FrozenLocalDeclaredOverAnUnrestrictedInput()
    {
        Refused(fragments.FrozenLocalDeclaredOver(owned: false), ReadsMutable, "field 'N'");
    }

    [Fact]
    public void FrozenLocalDeclaredOverAnOwnedBinding_ReadsWhatTheScopeOwns()
    {
        Assert.Empty(fragments.FrozenLocalDeclaredOver(owned: true));
    }

    [Fact]
    public void FrozenParameterLentAFieldOfAnUnrestrictedInput()
    {
        Refused(fragments.FrozenParameterLent(PurityFragments.LentFrom.Field), ReadsMutable, "'h.Items'");
    }

    [Fact]
    public void FrozenParameterLentACallResult()
    {
        Refused(fragments.FrozenParameterLent(PurityFragments.LentFrom.Call), ReadsMutable, "lent to 'Size'");
    }

    [Fact]
    public void FrozenParameterLentAReadonlyReference()
    {
        Refused(fragments.FrozenParameterLentAReadonlyReference(), ReadsMutable, "lent to 'Size'");
    }

    [Fact]
    public void FrozenParameterLentAnOwnedBinding_IsALoanTheScopeCanMake()
    {
        Assert.Empty(fragments.FrozenParameterLent(PurityFragments.LentFrom.Owned));
    }

    [Fact]
    public void ASharedAliasDoesNotSatisfyTheFrozenReceiverPurityPremise()
    {
        Refused(fragments.WithFrozenReceiver(OwnershipKind.Unrestricted), CallsImpure, "only while its receiver is frozen");
    }

    [Fact]
    public void WithFrozenReceiverThroughAFrozenParameter_IsAdmitted()
    {
        Assert.Empty(fragments.WithFrozenReceiver(OwnershipKind.Frozen));
    }

    [Fact]
    public void ParamsArrayPassedDirectlyReadAsFrozenWithoutAFrozenLend()
    {
        Refused(fragments.ParamsArrayPassed(expanded: false), ReadsMutable, "lent to 'Sum'");
    }

    [Fact]
    public void ParamsArrayFilledFromExpandedArguments_IsTheCalleesOwn()
    {
        Assert.Empty(fragments.ParamsArrayPassed(expanded: true));
    }

    [Fact]
    public void PatternBindingReassignedKeepsItsScrutineeOrigin()
    {
        Refused(fragments.PatternBindingReassignedKeepsItsScrutineeOrigin(), Writes, "field 'N'");
    }

    [Fact]
    public void RefReturnOnAnOwnedReceiverPointsIntoAFrozenArgument()
    {
        Refused(fragments.RefReturnOnAnOwnedReceiverPointsIntoAFrozenArgument(), Writes, "'r'");
    }

    [Fact]
    public void TypePatternUnboxedStructCopiedIntoAnOwnLocal()
    {
        Refused(fragments.TypePatternUnboxedStructCopiedIntoAnOwnLocal(), ReadsMutable, "boxed in 'b'");
    }

    [Fact]
    public void ReadonlyClassWithAMutableSubclassCountsAsUnchangeable()
    {
        Refused(fragments.ReadonlyBaseNarrowedToAMutableSubclass(), Writes, "field 'V'");
    }

    [Fact]
    public void FrozenLocalReassigned()
    {
        Refused(fragments.FrozenBindingReassigned(PurityFragments.FrozenSource.Local), ReadsMutable, "field 'N'");
    }

    [Fact]
    public void FrozenParameterReassigned()
    {
        Refused(fragments.FrozenBindingReassigned(PurityFragments.FrozenSource.Parameter), ReadsMutable, "field 'N'");
    }

    [Fact]
    public void ParamsArrayReassigned()
    {
        Refused(fragments.FrozenBindingReassigned(PurityFragments.FrozenSource.Params), ReadsMutable, "an element of 'xs'");
    }
}