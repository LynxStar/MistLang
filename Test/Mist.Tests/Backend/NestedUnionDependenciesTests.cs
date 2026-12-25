using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Enums;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class NestedUnionDependenciesTests
{
    [Theory]
    [InlineData(Accessibility.Private)]
    [InlineData(Accessibility.Protected)]
    public void ARelocatedCopyIsGrantedTheRestrictedTypesItNames_AndWhatTheyExpose(Accessibility access)
    {
        var copy = new RelocatedUnionCopy(access);

        using var specialization = UnionSpecialization.Enter(copy.Built.Model, new DiagnosticBag());

        Assert.True(UnionSpecialization.GrantsAssemblyAccess(copy.Leaf));
        Assert.True(UnionSpecialization.GrantsAssemblyAccess(copy.Root));
        Assert.True(UnionSpecialization.GrantsAssemblyAccess(copy.Part));
        Assert.False(UnionSpecialization.GrantsAssemblyAccess(copy.Hidden));
        Assert.False(UnionSpecialization.GrantsAssemblyAccess(copy.Outer));
    }

    [Theory]
    [InlineData(Accessibility.Private, "a class inside the outer type", false)]
    [InlineData(Accessibility.Private, "a class outside", true)]
    [InlineData(Accessibility.Protected, "a class outside", true)]
    [InlineData(Accessibility.Private, "a struct inside the outer type", false)]
    [InlineData(Accessibility.Private, "a struct outside", true)]
    [InlineData(Accessibility.Private, "a struct outside deriving from one inside", true)]
    public void ARestatedDefaultIsGrantedTheRestrictedTypeItsBodyNames_OnlyWhereTheConformerCannotReachIt(Accessibility access, string taking, bool granted)
    {
        var copy = new RestatedDefaultCopy(access);
        var nested = !taking.EndsWith("outside", StringComparison.Ordinal);
        if(taking.StartsWith("a class", StringComparison.Ordinal))
        {
            _ = copy.ClassTakingTheDefault(nested);
        }
        else
        {
            var type = copy.StructTakingTheDefault(nested);
            if(taking.Contains("deriving", StringComparison.Ordinal))
            {
                copy.StructDerivingFrom(type);
            }
        }

        using var specialization = UnionSpecialization.Enter(copy.Built.Model, new DiagnosticBag());

        Assert.Equal(granted, UnionSpecialization.GrantsAssemblyAccess(copy.Inner));
    }

    [Theory]
    [InlineData(Accessibility.Private, "a class inside the outer type", false)]
    [InlineData(Accessibility.Private, "a class outside", true)]
    [InlineData(Accessibility.Protected, "a class outside", true)]
    [InlineData(Accessibility.Private, "a struct outside", true)]
    [InlineData(Accessibility.Private, "a struct outside deriving from one inside", true)]
    [InlineData(Accessibility.Private, "a class outside with its own answer", false)]
    public void ADefaultThatIsNotGenericIsGrantedTheRestrictedTypeItsBodyNames_OnlyWhereItIsWrittenOutOfReach(Accessibility access, string taking, bool granted)
    {
        var copy = new RestatedDefaultCopy(access, isGeneric: false);
        if(taking.EndsWith("own answer", StringComparison.Ordinal))
        {
            copy.ClassAnsweringTheSlot();
        }
        else if(taking.StartsWith("a class", StringComparison.Ordinal))
        {
            _ = copy.ClassTakingTheDefault(nested: !taking.EndsWith("outside", StringComparison.Ordinal));
        }
        else if(taking.Contains("deriving", StringComparison.Ordinal))
        {
            copy.StructDerivingFrom(copy.StructTakingTheDefault(nested: true));
        }
        else
        {
            _ = copy.StructTakingTheDefault(nested: false);
        }

        using var specialization = UnionSpecialization.Enter(copy.Built.Model, new DiagnosticBag());

        Assert.Equal(granted, UnionSpecialization.GrantsAssemblyAccess(copy.Inner));
    }
}