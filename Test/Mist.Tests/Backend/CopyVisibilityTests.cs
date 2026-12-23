using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class CopyVisibilityTests
{
    [Theory]
    [InlineData(Accessibility.Public, Accessibility.Public, true)]
    [InlineData(Accessibility.Public, Accessibility.Internal, false)]
    [InlineData(Accessibility.Internal, Accessibility.Internal, true)]
    [InlineData(Accessibility.Internal, Accessibility.Public, true)]
    public void ATopLevelDeclarationExposesOnlyWhatIsAtLeastAsVisible(Accessibility declaring, Accessibility argument, bool expected)
    {
        var fragments = new DeclarationFragments();

        Assert.Equal(expected, CopyVisibility.Exposes(
            fragments.Class("Holder", access: declaring), fragments.Class("Held", access: argument)));
    }

    [Theory]
    [InlineData(Accessibility.Private, Accessibility.Private, true)]
    [InlineData(Accessibility.Private, Accessibility.Protected, true)]
    [InlineData(Accessibility.Protected, Accessibility.Protected, true)]
    [InlineData(Accessibility.Protected, Accessibility.Private, false)]
    [InlineData(Accessibility.Public, Accessibility.Private, false)]
    [InlineData(Accessibility.Internal, Accessibility.Protected, false)]
    public void ANestedDeclarationExposesASiblingNoLessVisibleThanItself(Accessibility declaring, Accessibility argument, bool expected)
    {
        var fragments = new DeclarationFragments();
        var outer = fragments.Class("Outer");

        Assert.Equal(expected, CopyVisibility.Exposes(
            fragments.Class("Holder", outer, declaring), fragments.Class("Held", outer, argument)));
    }

    [Theory]
    [InlineData(Accessibility.Public, Accessibility.Protected, false)]
    [InlineData(Accessibility.Public, Accessibility.Internal, true)]
    [InlineData(Accessibility.Public, Accessibility.Private, true)]
    [InlineData(Accessibility.Internal, Accessibility.Protected, true)]
    public void ANestedDeclarationExposesAnInternalTypeOnlyUnderALevelConfinedToTheAssembly(
        Accessibility outer, Accessibility declaring, bool expected)
    {
        var fragments = new DeclarationFragments();

        Assert.Equal(expected, CopyVisibility.Exposes(
            fragments.Class("Holder", fragments.Class("Outer", access: outer), declaring),
            fragments.Class("Held", access: Accessibility.Internal)));
    }

    [Theory]
    [InlineData("internal, signature", false)]
    [InlineData("internal, body", true)]
    [InlineData("private, body", false)]
    public void ACopyIsAdmittedByWhatItsSignatureExposesAndWhatItsBodyCanName(string argument, bool expected)
    {
        var fragments = new DeclarationFragments();
        var held = argument.StartsWith("internal", StringComparison.Ordinal)
            ? fragments.Class("Held", access: Accessibility.Internal)
            : fragments.Class("Held", fragments.Class("Outer"), Accessibility.Private);
        var holder = fragments.Class("Holder");
        var parameter = new TypeParameter("T", 0, holder.Scope, null);
        var method = DeclarationFragments.Method(holder, "Run", fragments.Class("Result"),
            argument.EndsWith("signature", StringComparison.Ordinal) ? [parameter] : []);
        method.TypeParametersList.Add(parameter);

        Assert.Equal(expected, CopyVisibility.Admits(holder, method, [held]));
    }

    [Theory]
    [InlineData(MistAssemblyKind.Self, Accessibility.Internal, true)]
    [InlineData(MistAssemblyKind.Self, Accessibility.Private, true)]
    [InlineData(MistAssemblyKind.Ambient, Accessibility.Public, true)]
    [InlineData(MistAssemblyKind.Ambient, Accessibility.Protected, false)]
    public void ACopyIsAdmittedInTheAssemblyUnlessItNamesARestrictedTypeNothingCanWiden(MistAssemblyKind kind, Accessibility access, bool expected)
    {
        var fragments = new DeclarationFragments();
        var held = fragments.Class("Held", fragments.Class("Outer"), access);
        held.Assembly = new MistAssembly("Probe", kind);
        var holder = fragments.Class("Holder");
        var parameter = new TypeParameter("T", 0, holder.Scope, null);
        var method = DeclarationFragments.Method(holder, "Run", parameter, parameter);
        method.TypeParametersList.Add(parameter);

        Assert.Equal(expected, CopyVisibility.AdmitsInAssembly(holder, method, [held]));
    }
}