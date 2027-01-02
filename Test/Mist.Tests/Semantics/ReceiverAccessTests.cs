using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ReceiverAccessTests
{
    private readonly HandBuiltModel model = new();
    private readonly ClassType declaring = HandBuiltModel.Class("Token");
    private readonly ClassType derived;

    public ReceiverAccessTests()
    {
        derived = HandBuiltModel.Class("Forger", declaring);
    }

    [Fact]
    public void AProtectedOverloadOutOfTheReceiversReachLeavesItsPublicSibling()
    {
        var hidden = Say(Accessibility.Protected);
        var open = Say(Accessibility.Public);

        Assert.Equal([open], Reachable([hidden, open], declaring));
        Assert.Equal([hidden, open], Reachable([hidden, open], derived));
    }

    [Fact]
    public void AStaticProtectedOverloadNeedsNoReceiver()
    {
        var shared = Say(Accessibility.Protected, isStatic: true);

        Assert.Equal([shared], Reachable([shared], declaring));
    }

    [Fact]
    public void APrivateOverloadStaysForTheAccessRuleToRefuse()
    {
        Method[] candidates = [Say(Accessibility.Private)];

        Assert.Same(candidates, Reachable(candidates, declaring));
    }

    [Fact]
    public void AProtectedConstructorGivesWayToAPublicOneOutsideItsDeclaringType()
    {
        var hidden = Constructor(Accessibility.Protected);
        var open = Constructor(Accessibility.Public);

        Assert.Equal([open], ReceiverAccess.Creatable([hidden, open], derived.Scope));
        Assert.Equal([hidden, open], ReceiverAccess.Creatable([hidden, open], declaring.Scope));
    }

    [Fact]
    public void AProtectedConstructorWithNoSiblingStaysForTheAccessRuleToRefuse()
    {
        Constructor[] candidates = [Constructor(Accessibility.Protected)];

        Assert.Same(candidates, ReceiverAccess.Creatable(candidates, derived.Scope));
    }

    private IReadOnlyList<Method> Reachable(IReadOnlyList<Method> candidates, ClassType receiver)
    {
        return ReceiverAccess.Reachable(candidates, method => method.Modifiers, receiver, derived.Scope);
    }

    private Method Say(Accessibility access, bool isStatic = false)
    {
        return new Method("Say", model.Type("Int32"), [], new MemberModifiers { Accessibility = access, IsStatic = isStatic }) { DeclaringType = declaring };
    }

    private Constructor Constructor(Accessibility access)
    {
        return new Constructor("Token", declaring, [], new MemberModifiers { Accessibility = access }) { DeclaringType = declaring };
    }
}