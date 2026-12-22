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
}