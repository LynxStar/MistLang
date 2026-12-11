using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A default restated into a conformer of an abstract with a dependent slot: the slot it reads at the conformer's
/// closing, the method constraints it keeps, and, where a call on the type could not say which default it takes,
/// the copy per closing that answers only its own slot (abstract-type-unification 14.10 and 15.7 as the
/// runtime-dependent-values design reads them, and the owner's ruling of 2026-12-09 on another abstract's default).
/// </summary>
public sealed class ClosingRestatedDefaultTests
{
    private const string Mark = "ǀ";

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
    [Trait("Tier", "1")]
    public void ASlotReadUnderAConformersClosingIsTheClosingsValueAndOutsideItTheCarrier()
    {
        var flex = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Flex<>"), "M", slots.Int);

        using(TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(slots.Closed(sized, slots.Literal(1)))))
        {
            Assert.Equal("((int)1)", DependentCarrierNames.ValueRead(n));
        }

        using(TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(slots.Closed(sized, flex.TypeParametersList[0]))))
        {
            Assert.Equal("((int)TM.Value)", DependentCarrierNames.ValueRead(n));
        }

        Assert.Equal("((int)TN.Value)", DependentCarrierNames.ValueRead(n));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ADefaultIsRestatedPerClosingWhereACallOnTheTypeCouldNotNameItAndPubliclyWhereItCould()
    {
        var alone = Conforming(HandBuiltModel.Class("Alone"), 2);
        var both = Conforming(HandBuiltModel.Class("Both"), 1, 2);
        var rivalled = Conforming(HandBuiltModel.Class("Rivalled"), 2);
        rivalled.BaseAbstractTypes.Insert(0, told);
        var based = HandBuiltModel.Class("Based");
        based.BaseAbstractTypes.Add(told);
        var derived = Conforming(HandBuiltModel.Class("Derived", based), 2);
        var answering = Conforming(HandBuiltModel.Class("Answering"), 1, 2);
        answering.BaseAbstractTypes.Insert(0, told);
        answering.MethodsList.Add(Size(answering, HandBuiltModel.Literal(slots.Int, 3L)));

        Assert.Equal([("Size", null)], Restated(alone));
        Assert.Equal([("Size", "ISized<1>"), ("Size", "ISized<2>")], Restated(both));
        Assert.Equal([("Size", "ITold"), ("Size", "ISized<2>")], Restated(rivalled));
        Assert.Equal([("Size", null)], Restated(based));
        Assert.Equal([("Size", "ISized<2>")], Restated(derived));
        Assert.Empty(Restated(answering));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ACallReachesTheCopyForTheClosingTheRestatedDefaultBeingWrittenReachesAndOtherwiseOnlyAnOnlyCopy()
    {
        var both = Conforming(HandBuiltModel.Class("Both"), 3, 4);
        var rivalled = Conforming(HandBuiltModel.Class("Rivalled"), 2);
        rivalled.BaseAbstractTypes.Insert(0, told);
        var copies = DefaultMemberDuplication.For(both, both.MethodsList);

        using(DefaultMemberDuplication.Writing(copies[1]))
        {
            Assert.Equal($"Size{Mark}Restated{Mark}Probe_ISized_Const_4", DefaultMemberDuplication.ClosingCallName(size, both));
        }

        Assert.Null(DefaultMemberDuplication.ClosingCallName(size, both));
        Assert.Equal($"Size{Mark}Restated{Mark}Probe_ISized_Const_2", DefaultMemberDuplication.ClosingCallName(size, rivalled));
        Assert.Null(DefaultMemberDuplication.ClosingCallName(size, Conforming(HandBuiltModel.Class("Alone"), 2)));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AConformerAtOneClosingRestatesTheDefaultPubliclyReadingTheSlotAtThatClosing()
    {
        var lines = TypeBody(Conforming(HandBuiltModel.Class("One"), 1));

        Assert.Contains("public int Size()", lines);
        Assert.Contains("return ((int)1);", lines);
        Assert.DoesNotContain(lines, line => line.Contains("TN", StringComparison.Ordinal));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void AnotherAbstractsDefaultAnswersOnlyItsOwnSlotAndEachCopyIsCalledByItsOwnName(bool structure)
    {
        _ = Defaulting(sized, new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), size, []), [], slots.Int, size, []), "Twice");
        var type = Conforming(structure ? (ConcreteType)HandBuiltModel.Struct("S") : HandBuiltModel.Class("S"), 2);
        type.BaseAbstractTypes.Insert(0, told);

        var lines = TypeBody(type);

        Assert.Contains($"int ITold.Size() => this.Size{Mark}Restated{Mark}Probe_ITold();", lines);
        Assert.Contains($"int Probe.ISized<Const_2>.Size() => this.Size{Mark}Restated{Mark}Probe_ISized_Const_2();", lines);
        Assert.Contains($"public int Size{Mark}Restated{Mark}Probe_ISized_Const_2()", lines);
        Assert.Contains("public int Twice()", lines);
        Assert.Contains($"return Size{Mark}Restated{Mark}Probe_ISized_Const_2();", lines);
        Assert.DoesNotContain("public int Size()", lines);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void ARestatedGenericDefaultKeepsItsMethodConstraintsAtTheConformersClosingOnEitherRoute(bool valueRouted)
    {
        var bound = Bounded();
        var based = HandBuiltModel.Class("Base");
        var c = HandBuiltModel.Class("C");
        c.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        c.BaseAbstractTypes.Add(slots.Closed(bound, based, slots.Literal(3)));
        var twice = HandBuiltModel.Class("Twice");
        twice.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        twice.BaseAbstractTypes.Add(slots.Closed(bound, based, slots.Literal(3)));
        twice.BaseAbstractTypes.Add(slots.Closed(bound, based, slots.Literal(4)));

        using var routes = SlotRoutes.Enter(valueRouted ? [bound.TypeParametersList[1]] : []);
        using var store = SlotPredicates.Enter(new SlotRefinements());
        var lines = TypeBody(c);

        Assert.Contains(valueRouted ? $"public int H{Mark}Restated{Mark}Probe_IB<T>(int __N, T x)" : "public int H<T>(T x)", lines);
        Assert.Equal("where T : Base", lines[lines.FindIndex(line => line.StartsWith("public int H", StringComparison.Ordinal)) + 1]);

        if(!valueRouted)
        {
            var copies = TypeBody(twice);

            Assert.Contains($"int Probe.IB<Base, Const_4>.H<T>(T x) => this.H{Mark}Restated{Mark}Probe_IB_Probe_Base_Const_4<T>(x);", copies);
            Assert.Equal("where T : Base", copies[copies.IndexOf($"public int H{Mark}Restated{Mark}Probe_IB_Probe_Base_Const_4<T>(T x)") + 1]);
            Assert.Contains("return ((int)4);", copies);
        }
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false)]
    [InlineData(true)]
    public void AConstraintClosedWhereCSharpTakesNoneIsReleasedForItsBoundsOwnAndItsDefaultRestatedPerClosing(bool structure)
    {
        var shown = new AbstractType("IShown", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { Accessibility = Accessibility.Public } };
        var bound = Bounded(shown);
        var t = bound.MethodsList[0].TypeParametersList[0];
        var refused = Refusing(structure);
        var based = HandBuiltModel.Class("Base");
        var released = new HashSet<TypeParameter>();

        using(TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(slots.Closed(bound, refused, slots.Literal(3)))))
        {
            Assert.Equal(["where T : IShown"], ConstraintEmitter.Lines([t], liftSlots: true, released: released));
            Assert.Equal([t], released);
            Assert.Equal(["where T : Leaf"], ConstraintEmitter.Lines([t], liftSlots: true));
        }

        released.Clear();

        using(TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(slots.Closed(bound, based, slots.Literal(3)))))
        {
            Assert.Equal(["where T : Base"], ConstraintEmitter.Lines([t], liftSlots: true, released: released));
            Assert.Empty(released);
        }

        var leafy = HandBuiltModel.Class("Leafy");
        leafy.BaseAbstractTypes.Add(slots.Closed(bound, refused, slots.Literal(3)));
        var basic = HandBuiltModel.Class("Basic");
        basic.BaseAbstractTypes.Add(slots.Closed(bound, based, slots.Literal(3)));

        Assert.Equal([("H", "IB<Leaf, 3>")], Restated(leafy));
        Assert.Equal([("H", null)], Restated(basic));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ARestatedDefaultWhoseConstraintClosesWhereCSharpTakesNoneImplementsItsSlotExplicitlyAndEntersTheClosingThroughObject(bool valueRouted, bool structure)
    {
        var shown = new AbstractType("IShown", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { Accessibility = Accessibility.Public } };
        var bound = Bounded(shown);
        var c = HandBuiltModel.Class("C");
        c.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        c.BaseAbstractTypes.Add(slots.Closed(bound, Refusing(structure), slots.Literal(3)));

        using var routes = SlotRoutes.Enter(valueRouted ? [bound.TypeParametersList[1]] : []);
        using var store = SlotPredicates.Enter(new SlotRefinements());
        var lines = TypeBody(c);
        var copy = lines.FindIndex(line => line.StartsWith($"public Leaf H{Mark}Restated{Mark}", StringComparison.Ordinal));

        Assert.True(copy >= 0, string.Join("\n", lines));
        Assert.Equal("where T : IShown", lines[copy + 1]);
        Assert.Contains("return ((Leaf)(object)x);", lines);
        Assert.DoesNotContain(lines, line => line.StartsWith("where T : Leaf", StringComparison.Ordinal) || line.StartsWith("public Leaf H<T>", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith("Leaf Probe.IB<Leaf", StringComparison.Ordinal) && line.Contains(".H<T>(", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains($"this.H{Mark}Restated{Mark}", StringComparison.Ordinal) && line.Contains("<T>(", StringComparison.Ordinal));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AMethodParameterBoundedByAReleasedOneEntersTheClosingThroughObjectButNotTheParameterItIsBoundedBy(bool valueRouted, bool structure)
    {
        var shown = new AbstractType("IShown", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { Accessibility = Accessibility.Public } };
        var bound = Bounded(shown);
        bound.MethodsList.Clear();
        var a = bound.TypeParametersList[0];
        bound.MethodsList.Add(Chained(bound, "Pick", t => a));
        bound.MethodsList.Add(Chained(bound, "Lift", t => t));
        var c = HandBuiltModel.Class("C");
        c.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        c.BaseAbstractTypes.Add(slots.Closed(bound, Refusing(structure), slots.Literal(3)));

        using var routes = SlotRoutes.Enter(valueRouted ? [bound.TypeParametersList[1]] : []);
        using var store = SlotPredicates.Enter(new SlotRefinements());
        var lines = TypeBody(c);
        var pick = lines.FindIndex(line => line.StartsWith($"public Leaf Pick{Mark}Restated{Mark}", StringComparison.Ordinal));
        var lift = lines.FindIndex(line => line.StartsWith($"public T Lift{Mark}Restated{Mark}", StringComparison.Ordinal));

        Assert.True(pick >= 0 && lift >= 0, string.Join("\n", lines));
        Assert.Equal(["where T : IShown", "where U : T", "{", "return ((Leaf)(object)u);"], lines[(pick + 1)..(pick + 5)]);
        Assert.Equal(["where T : IShown", "where U : T", "{", "return u;"], lines[(lift + 1)..(lift + 5)]);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AnExplicitCastOfAMethodParameterBoundedByAReleasedOneToTheClosingGoesThroughObjectButNotACastToTheParameterItIsBoundedBy(bool valueRouted, bool structure)
    {
        var shown = new AbstractType("IShown", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { Accessibility = Accessibility.Public } };
        var bound = Bounded(shown);
        bound.MethodsList.Clear();
        var a = bound.TypeParametersList[0];
        bound.MethodsList.Add(Chained(bound, "Pick", t => a, cast: true));
        bound.MethodsList.Add(Chained(bound, "Lift", t => t, cast: true));
        var c = HandBuiltModel.Class("C");
        c.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        c.BaseAbstractTypes.Add(slots.Closed(bound, Refusing(structure), slots.Literal(3)));

        using var routes = SlotRoutes.Enter(valueRouted ? [bound.TypeParametersList[1]] : []);
        using var store = SlotPredicates.Enter(new SlotRefinements());
        var lines = TypeBody(c);
        var pick = lines.FindIndex(line => line.StartsWith($"public Leaf Pick{Mark}Restated{Mark}", StringComparison.Ordinal));
        var lift = lines.FindIndex(line => line.StartsWith($"public T Lift{Mark}Restated{Mark}", StringComparison.Ordinal));

        Assert.True(pick >= 0 && lift >= 0, string.Join("\n", lines));
        Assert.Equal(["where T : IShown", "where U : T", "{", "return ((Leaf)(object)(u));"], lines[(pick + 1)..(pick + 5)]);
        Assert.Equal(["where T : IShown", "where U : T", "{", "return ((T)(u));"], lines[(lift + 1)..(lift + 5)]);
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

    private static ConcreteType Refusing(bool structure)
    {
        ConcreteType leaf = structure ? HandBuiltModel.Struct("Leaf") : HandBuiltModel.Class("Leaf");
        leaf.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public, IsSealed = !structure };
        return leaf;
    }

    private AbstractType Bounded(AbstractType? shown = null)
    {
        var bound = new AbstractType("IB<,>", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { Accessibility = Accessibility.Public } };
        var a = new TypeParameter("A", 0, bound.Scope, bound);

        if(shown is not null)
        {
            a.ConstraintsList.Add(new TypeConstraint(shown));
        }

        bound.TypeParametersList.Add(a);
        bound.TypeParametersList.Add(new TypeParameter("N", 1, bound.Scope, bound) { IsDependent = true, Domain = (MistType)slots.Int });
        TypeParameterDomainResolver.ProjectValues(bound);
        var t = new TypeParameter("T", 0, bound.Scope, null);
        t.ConstraintsList.Add(new TypeConstraint(a));
        var h = new Method("H", shown is null ? slots.Int : a, [new Parameter("x", t)], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = bound,
            Scope = bound.Scope,
            Body = shown is null
                ? HandBuiltModel.Block(new ReturnStatement(new TypeReferenceExpression(HandBuiltModel.Node(), bound.TypeParametersList[1]), slots.Int))
                : HandBuiltModel.Block(new ReturnStatement(HandBuiltRefinements.Local(t, "x"), a)),
        };
        h.TypeParametersList.Add(t);
        t.DeclaringMethod = h;
        bound.MethodsList.Add(h);
        return bound;
    }

    /// <summary>
    /// <c>R Name&lt;T, U&gt;(T x, U u) where T : A where U : T { return u; }</c>, returning what <paramref name="returned"/>
    /// picks, and casting <c>u</c> to it explicitly where <paramref name="cast"/> says.
    /// </summary>
    private static Method Chained(AbstractType bound, string name, Func<TypeParameter, IMistType> returned, bool cast = false)
    {
        var a = bound.TypeParametersList[0];
        var t = new TypeParameter("T", 0, bound.Scope, null);
        t.ConstraintsList.Add(new TypeConstraint(a));
        var u = new TypeParameter("U", 1, bound.Scope, null);
        u.ConstraintsList.Add(new TypeConstraint(t));
        var type = returned(t);
        var method = new Method(name, type, [new Parameter("x", t), new Parameter("u", u)], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = bound,
            Scope = bound.Scope,
            Body = HandBuiltModel.Block(new ReturnStatement(
                cast ? new CastExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(u, "u"), type, [], type) : HandBuiltRefinements.Local(u, "u"), type)),
        };
        method.TypeParametersList.Add(t);
        method.TypeParametersList.Add(u);
        t.DeclaringMethod = method;
        u.DeclaringMethod = method;
        return method;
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

    private static List<(string Name, string? Closing)> Restated(ConcreteType type)
    {
        return DefaultMemberDuplication.For(type, type.MethodsList).ConvertAll(entry => (entry.Method.Name, entry.Closing is null ? null : TypeDisplay.Mist(entry.Closing)));
    }

    private List<string> TypeBody(MemberType type)
    {
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        TypeEmitter.EmitTypeBody(type, ConstraintClosureMap.Build(slots.Refinements.Built.Model, diagnostics), slots.Refinements.Built.Model.VariadicUses, writer, diagnostics);
        Assert.False(diagnostics.HasErrors, string.Join("\n", diagnostics.ToImmutableArray().Select(diagnostic => diagnostic.Message)));
        return [.. writer.ToString().Split('\n').Select(line => line.Trim())];
    }
}