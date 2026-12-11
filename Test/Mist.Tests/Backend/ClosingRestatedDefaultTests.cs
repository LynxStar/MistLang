using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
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
        var bound = new AbstractType("IB<,>", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { Accessibility = Accessibility.Public } };
        var a = new TypeParameter("A", 0, bound.Scope, bound);
        bound.TypeParametersList.Add(a);
        bound.TypeParametersList.Add(new TypeParameter("N", 1, bound.Scope, bound) { IsDependent = true, Domain = (MistType)slots.Int });
        TypeParameterDomainResolver.ProjectValues(bound);
        var t = new TypeParameter("T", 0, bound.Scope, null);
        t.ConstraintsList.Add(new TypeConstraint(a));
        var h = new Method("H", slots.Int, [new Parameter("x", t)], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = bound,
            Scope = bound.Scope,
            Body = HandBuiltModel.Block(new ReturnStatement(new TypeReferenceExpression(HandBuiltModel.Node(), bound.TypeParametersList[1]), slots.Int)),
        };
        h.TypeParametersList.Add(t);
        t.DeclaringMethod = h;
        bound.MethodsList.Add(h);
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