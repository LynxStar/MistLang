using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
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

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(Accessibility.Public, Accessibility.Public, Accessibility.Public)]
    [InlineData(Accessibility.Public, Accessibility.Internal, Accessibility.Internal)]
    [InlineData(Accessibility.Protected, Accessibility.Internal, Accessibility.Internal)]
    [InlineData(Accessibility.Internal, Accessibility.Internal, Accessibility.Internal)]
    [InlineData(Accessibility.Private, Accessibility.Internal, Accessibility.Private)]
    public void AMethodCopy_IsNoMoreVisibleThanATopLevelTypeInItsSignature(
        Accessibility declared, Accessibility argument, Accessibility expected)
    {
        var run = copies.Run(copies.Api, declared, copies.Declare("Held", null, argument));

        Assert.Equal(expected, Copied(run));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(Accessibility.Public, Accessibility.Private, true, Accessibility.Internal)]
    [InlineData(Accessibility.Public, Accessibility.Protected, true, Accessibility.Internal)]
    [InlineData(Accessibility.Protected, Accessibility.Private, true, Accessibility.Internal)]
    [InlineData(Accessibility.Protected, Accessibility.Protected, false, Accessibility.Protected)]
    [InlineData(Accessibility.Private, Accessibility.Private, false, Accessibility.Private)]
    public void AMethodCopyClosedByItsOwnersNestedType_IsGrantedThatTypeOnlyWhereTheMethodIsMoreVisible(
        Accessibility declared, Accessibility argument, bool granted, Accessibility expected)
    {
        var held = copies.Declare("Held", copies.Api, argument);
        var run = copies.Run(copies.Api, declared, held);

        Assert.Equal(expected, Copied(run));

        using var specialization = UnionSpecialization.Enter(copies.Built.Model, new DiagnosticBag());
        Assert.Equal(granted, UnionSpecialization.GrantsAssemblyAccess(held));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(Accessibility.Private)]
    [InlineData(Accessibility.Protected)]
    public void AMethodCopyClosedByAnotherTypesNestedType_IsGrantedIt(Accessibility argument)
    {
        var held = copies.Declare("Held", copies.Outer, argument);
        var run = copies.Run(copies.Api, Accessibility.Public, held);

        Assert.Equal(Accessibility.Internal, Copied(run));

        using var specialization = UnionSpecialization.Enter(copies.Built.Model, new DiagnosticBag());
        Assert.True(UnionSpecialization.GrantsAssemblyAccess(held));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AMethodCopyInAnInternalType_KeepsItsDeclaredAccessibility()
    {
        var api = copies.Declare("Hidden", null, Accessibility.Internal);
        var run = copies.Run(api, Accessibility.Public, copies.Declare("Held", null, Accessibility.Internal));

        Assert.Equal(Accessibility.Public, Copied(run));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnExtensionMethodCopy_HasNoOwnerToConfineIt()
    {
        var held = copies.Declare("Held", null, Accessibility.Internal);
        var run = copies.Run(copies.Api, Accessibility.Private, held);

        using var specialization = UnionSpecialization.Enter(copies.Built.Model, new DiagnosticBag());
        using var closed = TypeNameEmitter.Substituting(TypeSubstitution.ForMethod(run, [held]));

        Assert.Equal(Accessibility.Internal, UnionSpecialization.CopyAccessibility(run, owner: null, Accessibility.Public));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AMethodCopy_IsWrittenAtTheAccessibilityItsClosingLeavesIt()
    {
        var held = copies.Declare("Held", null, Accessibility.Internal);
        var run = copies.Run(copies.Api, Accessibility.Public, held);
        var writer = new CSharpWriter();

        using(UnionSpecialization.Enter(copies.Built.Model, new DiagnosticBag()))
        using(UnionSpecialization.For(run, [held]))
        using(TypeNameEmitter.Substituting(TypeSubstitution.ForMethod(run, [held])))
        {
            MethodEmitter.Emit(run, emitReadonly: false, writer, new DiagnosticBag());
        }

        Assert.StartsWith("internal static int Run__Probe_Held(", writer.ToString(), StringComparison.Ordinal);
    }

    private Accessibility Copied(Method run)
    {
        using var specialization = UnionSpecialization.Enter(copies.Built.Model, new DiagnosticBag());
        var arguments = Assert.Single(UnionSpecialization.InstancesOf(run));
        using var closed = TypeNameEmitter.Substituting(TypeSubstitution.ForMethod(run, arguments));

        return UnionSpecialization.CopyAccessibility(run, run.DeclaringType as ClassType, run.Modifiers.Accessibility);
    }
}