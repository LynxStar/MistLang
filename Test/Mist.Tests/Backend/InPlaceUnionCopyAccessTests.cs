using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class InPlaceUnionCopyAccessTests
{
    private readonly InPlaceUnionCopies copies = new();

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(Accessibility.Private)]
    [InlineData(Accessibility.Protected)]
    public void ATopLevelCopyIsGrantedTheNestedTypeThatClosesIt_AndWhatThatExposes(Accessibility access)
    {
        var id = copies.Declare("Id", copies.Outer, access);
        var root = copies.Declare("Root", copies.Outer, access);
        var hidden = copies.Declare("Hidden", copies.Outer, access);
        InPlaceUnionCopies.AddField(id, "Root", root, Accessibility.Public);
        InPlaceUnionCopies.AddField(id, "Hidden", hidden, Accessibility.Private);
        copies.Close(copies.Holder, id);

        using var specialization = UnionSpecialization.Enter(copies.Built.Model, new DiagnosticBag());

        Assert.True(UnionSpecialization.GrantsAssemblyAccess(id));
        Assert.True(UnionSpecialization.GrantsAssemblyAccess(root));
        Assert.False(UnionSpecialization.GrantsAssemblyAccess(hidden));
        Assert.False(UnionSpecialization.GrantsAssemblyAccess(copies.Outer));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ACopyBesideTheTypeThatClosesIt_IsGrantedNothing()
    {
        var id = copies.Declare("Id", copies.Outer, Accessibility.Private);
        var inner = copies.Declare("Inner<>", copies.Outer, Accessibility.Public);
        copies.AddUnion(inner);
        copies.Close(inner, id);

        using var specialization = UnionSpecialization.Enter(copies.Built.Model, new DiagnosticBag());

        Assert.False(UnionSpecialization.GrantsAssemblyAccess(id));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(Accessibility.Private, "internal class Id")]
    [InlineData(Accessibility.Protected, "protected internal class Id")]
    public void ANestedTypeThatClosesATopLevelCopy_IsDeclaredWhereTheCopyCanNameIt(Accessibility access, string expected)
    {
        var id = copies.Declare("Id", copies.Outer, access);
        copies.Close(copies.Holder, id);
        var writer = new CSharpWriter();
        var anyEmitted = false;

        using(UnionSpecialization.Enter(copies.Built.Model, new DiagnosticBag()))
        {
            TypeEmitter.Emit(id, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, new DiagnosticBag(), ref anyEmitted);
        }

        Assert.Contains(expected, writer.ToString(), StringComparison.Ordinal);
    }
}