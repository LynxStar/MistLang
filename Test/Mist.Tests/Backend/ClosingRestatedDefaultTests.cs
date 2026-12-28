using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A default restated into a conformer of an abstract with a dependent slot (abstract-type-unification 14.10 and 15.7 as
/// the runtime-dependent-values design reads them).
/// </summary>
public sealed class ClosingRestatedDefaultTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly AbstractType sized;
    private readonly TypeParameter n;
    private readonly Method size;
    private readonly AbstractType told;

    public ClosingRestatedDefaultTests()
    {
        sized = (AbstractType)HandBuiltSlots.Generic(new AbstractType("ISized<>", "Probe", new Scope(null), null, null), "N", slots.Int);
        sized.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        TypeParameterDomainResolver.ProjectValues(sized);
        n = sized.TypeParametersList[0];
        size = Defaulting(sized, new TypeReferenceExpression(HandBuiltModel.Node(), n));
        told = new AbstractType("ITold", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { Accessibility = Accessibility.Public } };
        _ = Defaulting(told, HandBuiltModel.Literal(slots.Int, 7L));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACallOnTheTypeThatReachesAnotherAbstractsDefaultIsRefusedWithNoSlotHeldByValue()
    {
        var hand = new HandBuiltModel();
        var rivalled = Conforming(HandBuiltModel.Class("Rivalled"), 2);
        rivalled.BaseAbstractTypes.Insert(0, told);
        var held = HandBuiltRefinements.Local(rivalled, "s");
        var call = new InvocationExpression(
            HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), held, "Size", slots.Int, []), [], slots.Int, size, []);

        var refusal = Assert.Single(hand.Analyze(new AbstractDefaultCallAnalyzer(), root: call));

        Assert.Equal(ProgramModelDiagnostics.AbstractClosingAmbiguous.Number, refusal.Number);
        Assert.Empty(hand.Analyze(new AbstractDefaultCallAnalyzer(), root: new InvocationExpression(
            HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(Conforming(HandBuiltModel.Class("Alone"), 2), "a"), "Size", slots.Int, []),
            [], slots.Int, size, [])));
    }

    private T Conforming<T>(T type, params long[] values)
        where T : ConcreteType
    {
        type.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };

        foreach(var value in values)
        {
            type.BaseAbstractTypes.Add(slots.Closed(sized, slots.Literal(value)));
        }

        return type;
    }

    private Method Defaulting(AbstractType owner, Expression returned, string name = "Size")
    {
        var method = Size(owner, returned, name);
        owner.MethodsList.Add(method);
        return method;
    }

    private Method Size(MemberType owner, Expression returned, string name = "Size")
    {
        return new Method(name, slots.Int, [], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = owner,
            Scope = owner.Scope,
            Body = HandBuiltModel.Block(new ReturnStatement(returned, slots.Int)),
        };
    }
}