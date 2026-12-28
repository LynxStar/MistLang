// Tier 2 (Functional): Requirement 8's inference (specs/purity/design.md), observed through a DECLARED
// pure caller because an inferred promise is never reported on the member that keeps it (Requirement 3).

using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class PurityInferenceTests
{
    private readonly PuritySpecFragments fixture = new();

    private const string CallsImpure = "MIST0139";

    [Fact]
    public void HelperReadingAReadonlyStatic()
    {
        Assert.Empty(fixture.ThroughHelper(PuritySpecFragments.Returning(fixture.Arithmetic(PuritySpecFragments.StaticRead(fixture.Limit), BinaryOperatorKind.Add, fixture.Number(1)))));
    }

    [Fact]
    public void HelperWritingAnArrayItAllocated()
    {
        Assert.Empty(fixture.ThroughHelper(fixture.FillingAnArray()));
    }

    [Fact]
    public void HelperCallingAPureHelper()
    {
        Assert.Empty(fixture.ThroughHelper(PuritySpecFragments.Returning(PuritySpecFragments.Call(PuritySpecFragments.Method(fixture.Host, "Helper2", fixture.Integer, PuritySpecFragments.Static, PuritySpecFragments.Returning(fixture.Number(1)))))));
    }

    [Fact]
    public void HelperReadingAMutableStatic()
    {
        var finding = Assert.Single(fixture.ThroughHelper(PuritySpecFragments.Returning(PuritySpecFragments.StaticRead(fixture.Counter))));

        Assert.Equal(CallsImpure, finding.Number.Value);
        Assert.Contains("Helper", finding.Message, StringComparison.Ordinal);
        Assert.Contains("'Caller'", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void HelperWritingAStatic()
    {
        var finding = Assert.Single(fixture.ThroughHelper(HandBuiltModel.Block(PuritySpecFragments.Set(PuritySpecFragments.StaticRead(fixture.Counter), fixture.Number(1)), PuritySpecFragments.Return(fixture.Number(1)))));

        Assert.Equal(CallsImpure, finding.Number.Value);
        Assert.Contains("Helper", finding.Message, StringComparison.Ordinal);
        Assert.Contains("'Caller'", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void HelperCallingAnImpureHelper()
    {
        var finding = Assert.Single(fixture.ThroughHelper(PuritySpecFragments.Returning(PuritySpecFragments.Call(PuritySpecFragments.Method(fixture.Host, "Helper2", fixture.Integer, PuritySpecFragments.Static, PuritySpecFragments.Returning(PuritySpecFragments.StaticRead(fixture.Counter)))))));

        Assert.Equal(CallsImpure, finding.Number.Value);
        Assert.Contains("Helper", finding.Message, StringComparison.Ordinal);
        Assert.Contains("'Caller'", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MutuallyRecursiveUndeclaredMembers_KeepPurityAsAGreatestFixpoint()
    {
        Assert.Empty(fixture.MutuallyRecursiveHelpers());
    }

    [Fact]
    public void ASelfRecursiveUndeclaredMember_KeepsPurity()
    {
        Assert.Empty(fixture.SelfRecursiveHelper());
    }

    [Fact]
    public void AnAbstractMemberWithAnImpureImplementation_IsRefusedThroughTheAbstract()
    {
        var finding = Assert.Single(fixture.ThroughAnAbstract(PuritySpecFragments.Public, ("Square", PuritySpecFragments.Public, PuritySpecFragments.Returning(fixture.Number(4))), ("Noisy", PuritySpecFragments.Public, HandBuiltModel.Block(PuritySpecFragments.Set(PuritySpecFragments.StaticRead(fixture.Counter), fixture.Number(1)), PuritySpecFragments.Return(fixture.Number(1))))));

        Assert.Equal(CallsImpure, finding.Number.Value);
        Assert.Contains("Area", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAbstractMemberWhoseEveryImplementationIsPure_IsAdmittedThroughTheAbstract()
    {
        Assert.Empty(fixture.ThroughAnAbstract(PuritySpecFragments.Public, ("Square", PuritySpecFragments.Public, PuritySpecFragments.Returning(fixture.Number(4))), ("Round", PuritySpecFragments.Public, PuritySpecFragments.Returning(PuritySpecFragments.StaticRead(fixture.Limit)))));
    }

    [Fact]
    public void AnAbstractMemberWithNoImplementationInTheProgram_KeepsEveryPromise()
    {
        Assert.Empty(fixture.ThroughAnAbstract(PuritySpecFragments.Public));
    }

    [Fact]
    public void AnAbstractMemberDeclaredPure_IsAdmittedWhateverItsImplementationsDeclare()
    {
        Assert.Empty(fixture.ThroughAnAbstract(PuritySpecFragments.Pure, ("Square", PuritySpecFragments.Pure, PuritySpecFragments.Returning(fixture.Number(4)))));
    }

    [Fact]
    public void AutoGetterOverStableStorageReadThroughAnExternalReceiver()
    {
        Assert.Empty(fixture.ThroughAnAutoGetter(settable: false, OwnershipKind.Unrestricted));
    }

    [Fact]
    public void AutoGetterOverMutableStorageReadThroughAFrozenInput()
    {
        Assert.Empty(fixture.ThroughAnAutoGetter(settable: true, OwnershipKind.Frozen));
    }

    [Fact]
    public void AutoGetterOverMutableStorageReadThroughAFreshLocal()
    {
        Assert.Empty(fixture.ThroughAnAutoGetterOfALocal(owned: false));
    }

    [Fact]
    public void AutoGetterOverMutableStorageSetAndReadThroughAnOwnedLocal()
    {
        Assert.Empty(fixture.ThroughAnAutoGetterOfALocal(owned: true));
    }

    [Fact]
    public void AnAutoGetterOverMutableStorage_IsRefusedOnAnExternalReceiver()
    {
        var finding = Assert.Single(fixture.ThroughAnAutoGetter(settable: true, OwnershipKind.Unrestricted));

        Assert.Equal(CallsImpure, finding.Number.Value);
        Assert.Contains("Level", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AGetterWithABodyOverStableFields_IsInferredPure()
    {
        Assert.Empty(fixture.ThroughAGetterOverStableFields());
    }

    [Fact]
    public void AnUndeclaredConstructorThatOnlyAssignsItsOwnFields_IsInferredPure()
    {
        Assert.Empty(fixture.ThroughAnUndeclaredConstructor(writesAStatic: false));
    }

    [Fact]
    public void AnUndeclaredConstructorThatWritesAStatic_IsRefusedAtTheAllocation()
    {
        var finding = Assert.Single(fixture.ThroughAnUndeclaredConstructor(writesAStatic: true));

        Assert.Equal(CallsImpure, finding.Number.Value);
    }
}