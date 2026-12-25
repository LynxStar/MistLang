using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// Which type parameters <see cref="ClosingWitnesses"/> gives a witness.
/// </summary>
[Trait("Tier", "1")]
public sealed class ClosingWitnessDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType ring;
    private readonly TypeParameter capacity;
    private readonly ClassType tester;
    private readonly TypeParameter t;

    public ClosingWitnessDecisionTests()
    {
        ring = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
        capacity = ring.TypeParametersList[0];
        tester = HandBuiltModel.Class("Tester<>");
        t = Parameter(tester, "T");
    }

    [Fact]
    public void ATestedParameterAClosingOfAValueRoutedTypeFillsTakesAWitness()
    {
        using var routes = SlotRoutes.Enter([capacity]);

        var found = Decide([TestOf(t)], [(tester, [slots.Closed(ring, slots.Literal(5))])]);

        Assert.Equal([t], found);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATypeNamedInsideTheValueRoutedTypeItIsNestedInTakesAWitness(bool routed)
    {
        var node = new ClassType("Node", "Probe", new Scope(ring.Scope), ring, null);
        using var routes = SlotRoutes.Enter(routed ? [capacity] : []);

        Assert.Equal(routed ? [t] : [], Decide([TestOf(t)], [(tester, [new TupleType([node, slots.Int])])]));
    }

    [Fact]
    public void AMethodCalledOnAViewTakesTheWitnessTheClassBehindItKeeps()
    {
        var box = HandBuiltModel.Class("Box<>");
        var stored = Parameter(box, "V");
        var derived = HandBuiltModel.Class("Derived<>");
        var forwarded = Parameter(derived, "D");
        var union = new UnionType([slots.Int, slots.Refinements.Built.Type("String")]);
        List<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> closings = [(box, [forwarded]), (derived, [union])];
        var sensitivity = SlotSensitivity.Discover([TestOf(t)], [], closings);

        Assert.Empty(ClosingWitnesses.Decide(sensitivity, closings, []));
        Assert.Equal([derived.Name, box.Name, tester.Name], ClosingWitnesses.Decide(sensitivity, closings, [], viewed: [(t, stored)])
            .Select(parameter => parameter.DeclaringType!.Name).OrderBy(name => name == tester.Name).ThenByDescending(name => name));
    }

    [Fact]
    public void AUnionOfPlainTypesCarriesAWitness()
    {
        var union = new UnionType([slots.Int, slots.Refinements.Built.Type("String")]);

        Assert.True(ClosingWitnesses.Carries(union, new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance)));
    }

    [Fact]
    public void ATestedParameterOnlyPlainTypesFillTakesNone()
    {
        using var routes = SlotRoutes.Enter([capacity]);

        Assert.Empty(Decide([TestOf(t)], [(tester, [slots.Int]), (tester, [slots.Closed(HandBuiltModel.Class("Plain"))])]));
    }

    [Fact]
    public void AClosingOfACarrierRoutedTypeTakesNone()
    {
        using var routes = SlotRoutes.Enter([]);

        Assert.Empty(Decide([TestOf(t)], [(tester, [slots.Closed(ring, slots.Literal(5))])]));
    }

    [Fact]
    public void AChainTakesAWitnessAtEveryStepFromTheOutermostWriterInward()
    {
        var outer = HandBuiltModel.Class("Outer<>");
        var o = Parameter(outer, "O");
        var inner = HandBuiltModel.Class("Inner<>");
        var i = Parameter(inner, "I");
        using var routes = SlotRoutes.Enter([capacity]);

        var found = Decide([TestOf(t)], [(tester, [i]), (inner, [o]), (outer, [slots.Closed(ring, slots.Literal(5))])]);

        Assert.Equal(3, found.Count);
        Assert.Contains(o, found);
        Assert.Contains(i, found);
        Assert.Contains(t, found);
    }

    [Fact]
    public void AnAbstractsMethodSlotAndTheMethodAnsweringItTakeAWitnessTogether()
    {
        var (slot, s) = Generic(new AbstractType("IChecker", "Probe", new Scope(null), null, null), "S");
        var (answer, a) = Generic(HandBuiltModel.Class("Checker"), "A");
        using var routes = SlotRoutes.Enter([capacity]);
        var sensitivity = SlotSensitivity.Discover([TestOf(a)], [], [], [(slot, answer)]);

        var found = ClosingWitnesses.Decide(sensitivity, [(slot, [slots.Closed(ring, slots.Literal(5))])], [(slot, answer)]);

        Assert.Contains(s, found);
        Assert.Contains(a, found);
    }

    [Fact]
    public void AParameterMarkedOnlyForATypeValueTakesNone()
    {
        using var routes = SlotRoutes.Enter([capacity]);
        var literal = new TypeLiteralExpression(HandBuiltModel.Node(), t, slots.Refinements.Built.Type("Type"));

        Assert.Empty(Decide([literal], [(tester, [slots.Closed(ring, slots.Literal(5))])]));
    }

    [Fact]
    public void AWitnessIsOnlyAsWideAsTheDecision()
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t]);

        Assert.True(ClosingWitnesses.IsWitnessed(t));
        Assert.Equal([t], ClosingWitnesses.Stored(tester));
        Assert.Equal([t], SlotRoutes.Carried(tester));
        Assert.Equal("__closing_T", SlotRoutes.Hidden(t));
        Assert.Equal("MistClosing<T>", SlotRoutes.Keyword(t));
        Assert.Empty(ClosingWitnesses.Stored(HandBuiltModel.Class("Plain<>")));
    }

    [Fact]
    public void ACloneWitnessUsesTheArgumentBoundToItsNewtypeParameter()
    {
        var newtype = new Newtype("Repeated<>", "Probe", new Scope(null), null, new NewtypeDeclarationNode());
        var parameter = new TypeParameter("T", 0, newtype.Scope, newtype);
        newtype.TypeParametersList.Add(parameter);
        var clone = HandBuiltModel.Class("Repeated<>");
        clone.TypeParametersList.AddRange(newtype.TypeParametersList);
        var tuple = new TupleType([slots.Int, slots.Refinements.Built.Type("String")]);
        var closing = new ConstructedType(clone, [tuple]);

        Assert.Same(tuple, BodyEmitter.WitnessArgument(closing, parameter));
    }

    [Fact]
    public void ANewConstrainedParameterAWitnessedTypeFillsIsFactoredAndSoIsOneItIsForwardedTo()
    {
        var creator = HandBuiltModel.Class("Creator<>");
        var c = Constructed(Parameter(creator, "C"));
        var holder = HandBuiltModel.Class("Holder<>");
        var h = Constructed(Parameter(holder, "H"));
        var plain = HandBuiltModel.Class("Plain<>");
        var p = Constructed(Parameter(plain, "P"));
        var bare = HandBuiltModel.Class("Bare<>");
        var b = Parameter(bare, "B");
        using var routes = SlotRoutes.Enter([capacity]);

        var factored = ClosingWitnesses.Factored(
            [(creator, [h]), (holder, [slots.Closed(tester, slots.Int)]), (plain, [slots.Closed(HandBuiltModel.Class("Widget"))]), (bare, [slots.Closed(tester, slots.Int)])],
            [],
            new HashSet<TypeParameter>([t], ReferenceEqualityComparer.Instance));

        Assert.Equal(2, factored.Count);
        Assert.Contains(h, factored);
        Assert.Contains(c, factored);
        Assert.DoesNotContain(p, factored);
        Assert.DoesNotContain(b, factored);
    }

    [Fact]
    public void ANewConstrainedParameterThatNeedsAWitnessTakesOneForAWitnessedTypeWithNoClosing()
    {
        var kept = HandBuiltModel.Class("Kept<>");
        var k = Constructed(Parameter(kept, "K"));
        using var routes = SlotRoutes.Enter([capacity]);
        var closings = new List<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)>
        {
            (tester, [slots.Closed(ring, slots.Literal(5))]),
            (kept, [slots.Closed(tester, slots.Int)]),
        };

        var found = ClosingWitnesses.Decide(SlotSensitivity.Discover([TestOf(t), TestOf(k)], [], closings), closings, []);

        Assert.Contains(t, found);
        Assert.Contains(k, found);
    }

    [Fact]
    public void AStaticConstructorOrStaticPropertyBuildingAFactoredParameterTakesAWitnessAndAStaticMethodNone()
    {
        var made = HandBuiltModel.Class("Made<>");
        var m = Constructed(Parameter(made, "M"));
        made.ConstructorsList.Add(new Constructor("Made", made, [], new MemberModifiers { IsStatic = true }) { DeclaringType = made });
        var shown = HandBuiltModel.Class("Shown<>");
        var s = Constructed(Parameter(shown, "S"));
        shown.PropertiesList.Add(new Property("Fresh", s, new MemberModifiers { IsStatic = true }) { DeclaringType = shown });
        var called = HandBuiltModel.Class("Called<>");
        var c = Constructed(Parameter(called, "C"));
        called.MethodsList.Add(new Method("Fresh", c, [], new MemberModifiers { IsStatic = true }) { DeclaringType = called, Scope = called.Scope });
        using var routes = SlotRoutes.Enter([capacity]);
        var filled = slots.Closed(tester, slots.Closed(ring, slots.Literal(5)));
        var closings = new List<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)>
        {
            (tester, [slots.Closed(ring, slots.Literal(5))]), (made, [filled]), (shown, [filled]), (called, [filled]),
        };

        var found = ClosingWitnesses.Decide(SlotSensitivity.Discover([TestOf(t)], [made, shown, called], closings), closings, []);
        var factored = ClosingWitnesses.Factored(closings, [], found);

        Assert.Contains(m, found);
        Assert.Contains(s, found);
        Assert.DoesNotContain(c, found);
        Assert.Contains(m, factored);
        Assert.Contains(s, factored);
        Assert.Contains(c, factored);
    }

    private static TypeParameter Constructed(TypeParameter parameter)
    {
        parameter.ConstraintsList.Add(new ConstructorConstraint([]));
        return parameter;
    }

    private static HashSet<TypeParameter> Decide(IEnumerable<object> roots, IEnumerable<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)> fills)
    {
        var closings = fills.ToList();
        return ClosingWitnesses.Decide(SlotSensitivity.Discover(roots, [], closings), closings, []);
    }

    private IsPatternExpression TestOf(IMistType type)
    {
        return new IsPatternExpression(
            HandBuiltModel.Node(), HandBuiltRefinements.Local(UnknownType.Instance, "x"), new TypeTestPattern(HandBuiltModel.Node(), type, binding: null), slots.Refinements.Bool);
    }

    private (Method Method, TypeParameter Parameter) Generic(MemberType host, string parameter)
    {
        var declared = new TypeParameter(parameter, 0, new Scope(null), null);
        var method = new Method("Is", slots.Refinements.Bool, [new Parameter("x", UnknownType.Instance)], new MemberModifiers())
        {
            DeclaringType = host,
            Scope = host.Scope,
        };
        method.TypeParametersList.Add(declared);
        declared.DeclaringMethod = method;
        host.MethodsList.Add(method);
        return (method, declared);
    }

    private static TypeParameter Parameter(MemberType owner, string name)
    {
        var parameter = new TypeParameter(name, owner.TypeParametersList.Count, owner.Scope, owner);
        owner.TypeParametersList.Add(parameter);
        return parameter;
    }
}