using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class MemberAdmissionTests
{
    private readonly ClassType declaring = HandBuiltModel.Class("Base");

    [Fact]
    [Trait("Tier", "1")]
    public void InternalUsesTheAssemblyInstanceEvenWithoutAnOwner()
    {
        declaring.Assembly = new MistAssembly("Library", MistAssemblyKind.Self);
        var other = new MistAssembly("Library", MistAssemblyKind.Self);

        Assert.True(MemberAccess.Admits(null, declaring.Assembly, Accessibility.Internal, declaring));
        Assert.False(MemberAccess.Admits(null, other, Accessibility.Internal, declaring));
        Assert.False(MemberAccess.Admits(null, null, Accessibility.Internal, declaring));
        Assert.True(MemberAccess.Admits(null, null, Accessibility.Public, declaring));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void PrivateRequiresTheActualEnclosingDeclaration()
    {
        var nested = new ClassType("Nested", "Probe", declaring.Scope, declaring, null);
        var inner = new ClassType("Inner", "Probe", nested.Scope, nested, null);

        Assert.True(MemberAccess.Admits(inner, null, Accessibility.Private, declaring));
        Assert.False(MemberAccess.Admits(inner, null, Accessibility.Private, HandBuiltModel.Class("Base")));
        Assert.False(MemberAccess.CreationRefuses(inner, null, Accessibility.Protected, declaring));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AConstructedBaseIsTraversedByDefinitionIdentityAtEachStep()
    {
        var middle = HandBuiltModel.Class("Middle", new ConstructedType(declaring, [declaring]));
        var derived = new ConstructedType(middle, [declaring]);

        Assert.True(MemberAccess.IsOrDerivesFrom(derived, declaring));
        Assert.False(MemberAccess.IsOrDerivesFrom(derived, HandBuiltModel.Class("Base")));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AParameterUsesItsConstraintPathOnlyForAClass()
    {
        var parameter = new TypeParameter("T", 0, declaring.Scope, declaring);
        var value = HandBuiltModel.Struct("Value");
        parameter.ConstraintsList.Add(new TypeConstraint(HandBuiltModel.Class("Derived", declaring)));
        parameter.ConstraintsList.Add(new TypeConstraint(value));

        Assert.True(MemberAccess.IsOrDerivesFrom(parameter, declaring));
        Assert.False(MemberAccess.IsOrDerivesFrom(parameter, value));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void OnlyReceiverRefusalPeelsTheNominalReceiver()
    {
        var derived = HandBuiltModel.Class("Derived", declaring);
        var alias = new TypeAlias("Alias", "Probe", declaring.Scope, null, null!);
        var receiver = new QualifiedType(new RefinedType(alias, null!, "Restricted"), OwnershipKind.Borrowed);

        Assert.False(MemberAccess.ReceiverRefuses(derived, null, Accessibility.Protected, declaring, receiver));
        alias.AliasedType = new ConstructedType(declaring, [derived]);
        Assert.True(MemberAccess.ReceiverRefuses(derived, null, Accessibility.Protected, declaring, receiver));
        alias.AliasedType = derived;
        Assert.False(MemberAccess.ReceiverRefuses(derived, null, Accessibility.Protected, declaring, receiver));
        Assert.False(MemberAccess.Admits(derived, null, Accessibility.Protected, declaring, receiver));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void OrdinaryDenialDoesNotBecomeASiteRefusal()
    {
        var unrelated = HandBuiltModel.Class("Other");

        Assert.False(MemberAccess.Admits(unrelated, null, Accessibility.Protected, declaring));
        Assert.False(MemberAccess.ReceiverRefuses(unrelated, null, Accessibility.Protected, declaring, declaring));
        Assert.False(MemberAccess.CreationRefuses(unrelated, null, Accessibility.Protected, declaring));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void FilteringStopsTheScanAtProtectedAndSkipsAbsentDeclarations()
    {
        var derived = HandBuiltModel.Class("Derived", declaring);
        var nested = new ClassType("Nested", "Probe", derived.Scope, derived, null);
        var modifiers = new MemberModifiers { Accessibility = Accessibility.Protected };
        var hidden = new Method("Hidden", declaring, [], modifiers) { DeclaringType = declaring };
        var orphan = new Method("Orphan", declaring, [], modifiers);
        var shared = new Method("Static", declaring, [], new MemberModifiers { IsStatic = true }) { DeclaringType = declaring };
        var reads = new List<Method>();

        var result = ReceiverAccess.Reachable([hidden, orphan, shared, orphan], method =>
        {
            reads.Add(method);
            return method.Modifiers;
        }, declaring, nested.Scope);

        Assert.Equal([hidden, hidden, hidden, orphan, shared, orphan], reads);
        Assert.Equal([orphan, shared, orphan], result);
        Assert.Empty(ReceiverAccess.Reachable([hidden], method => method.Modifiers, declaring, nested.Scope));
    }
}