using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Backend.ValueRouteProbes;

namespace Mist.Tests.Backend;

/// <summary>
/// Members qualified by a closing of a value-routed abstract (explicit-closing-implementations Requirement 7.1 with
/// runtime-dependent-values Requirement 11.2): the one C# interface member of each slot finds the closing's answer by
/// its value, a property through the key its access passes.
/// </summary>
[Trait("Tier", "2")]
public sealed class QualifiedValueRouteEmissionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly AbstractType sized;
    private readonly TypeParameter n;
    private readonly Property count;

    public QualifiedValueRouteEmissionTests()
    {
        sized = new AbstractType("ISized<>", "Probe", new Scope(null), null, null) { Modifiers = Public };
        n = new TypeParameter("N", 0, sized.Scope, sized) { IsDependent = true, Domain = (MistType)slots.Int };
        sized.TypeParametersList.Add(n);
        TypeParameterDomainResolver.ProjectValues(sized);
        sized.MethodsList.Add(new Method("Size", slots.Int, [], Public) { DeclaringType = sized, Scope = sized.Scope });
        count = Declared(sized, closing: null);
    }

    private static MemberModifiers Public => new() { Accessibility = Accessibility.Public };

    private static MemberModifiers Private => new() { Accessibility = Accessibility.Private };

    [Fact]
    public void AMethodQualifiedByEachClosingIsFoundByTheSlotsValue()
    {
        var both = Implementing(1, 2);
        Qualify(both, 1);
        Qualify(both, 2);
        using var routes = SlotRoutes.Enter([n]);

        var lines = Body(both);

        var at = lines.IndexOf("int Probe.ISized.Size(int __N)");
        Assert.Equal(["{", "if(__N == 1)", "{", "return this.__Size_Both0();", "}", "return this.__Size_Both1();", "}"], lines.Skip(at + 1).Take(7));
        Assert.DoesNotContain(lines, line => line.StartsWith("int Probe.ISized.Size()", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, "Leaf", "Leaf", "this.Size()")]
    [InlineData(true, "Leaf", "Leaf", "this.Size()")]
    [InlineData(false, "Leaf", "Middle", "this.Size()")]
    [InlineData(true, "Leaf", "Middle", "this.Size()")]
    [InlineData(false, "Leaf", null, "this.One()")]
    [InlineData(true, "Leaf", null, "this.One()")]
    [InlineData(true, "Middle", "Leaf", "this.One()")]
    [InlineData(true, null, "Middle", "this.One()")]
    public void AClosingListedAgainIsAnsweredByTheTypeThatFillsItAheadOfTheBasesMapping(bool structure, string? lists, string? fills, string call)
    {
        ConcreteType root = structure ? HandBuiltModel.Struct("Root") : HandBuiltModel.Class("Root");
        Map(root, 1, "One");
        Map(root, 2, "Two");
        var leaf = derived("Leaf", derived("Middle", root));
        using var routes = SlotRoutes.Enter([n]);

        var lines = Dispatchers(leaf);

        var at = lines.IndexOf("int Probe.ISized.Size(int __N)");
        Assert.Equal(["{", "if(__N == 1)", "{", $"return {call};", "}", "return this.Two();", "}"], lines.Skip(at + 1).Take(7));

        ConcreteType derived(string name, ConcreteType from)
        {
            ConcreteType type = structure ? new StructType(name, "Probe", new Scope(null), null, null) { BaseType = from } : HandBuiltModel.Class(name, (ClassType)from);
            if(name == lists)
            {
                type.BaseAbstractTypes.Add(At(1));
            }

            if(name == fills)
            {
                _ = Plain(type, "Size");
            }

            return type;
        }
    }

    [Fact]
    public void AnAnswerABaseClassDeclaresIsReachedPastAMemberWhoseCSharpSignatureHidesIt()
    {
        var ring = Ring(slots, out var capacity);
        sized.MethodsList[0] = new Method("Tick", slots.Int, [new Parameter("r", slots.Closed(ring, n))], Public) { DeclaringType = sized, Scope = sized.Scope };
        var root = HandBuiltModel.Class("Root");
        root.BaseAbstractTypes.Add(At(2));
        _ = Plain(root, "Tick", slots.Closed(ring, slots.Literal(2)));
        var leaf = HandBuiltModel.Class("Leaf", root);
        leaf.BaseAbstractTypes.Add(At(1));
        _ = Plain(leaf, "Tick", slots.Closed(ring, slots.Literal(1)));
        using var routes = SlotRoutes.Enter([n, capacity]);

        var lines = Dispatchers(leaf);

        Assert.Contains("return this.Tick(r);", lines);
        Assert.Contains("return ((Root)this).Tick(r);", lines);
    }

    [Theory]
    [InlineData(1, "1")]
    [InlineData(2, "2")]
    public void ACallOnThisPassesTheValueOfTheClosingOverloadResolutionPicked(long picked, string value)
    {
        var both = Implementing(1, 2);
        Map(both, 1, "One");
        Map(both, 2, "Two");
        using var routes = SlotRoutes.Enter([n]);

        Assert.Equal([value], AbstractDispatch.Values(sized.MethodsList[0], receiver: null, both, diagnostics: null, selected: At(picked)));
        Assert.Equal([value], AbstractDispatch.Values(sized.MethodsList[0], new ThisExpression(HandBuiltModel.Node(), both), both, diagnostics: null, selected: At(picked)));
    }

    [Fact]
    public void ACallOnTheTypeThatOneQualifiedMemberAnswersPassesNoSlotValue()
    {
        var only = Implementing(3);
        Qualify(only, 3);
        using var routes = SlotRoutes.Enter([n]);

        Assert.Equal("__Size_Both0", AbstractDispatch.AnswerName(sized.MethodsList[0], only, HandBuiltRefinements.Local(only, "o")));
        Assert.Empty(AbstractDispatch.Values(sized.MethodsList[0], HandBuiltRefinements.Local(only, "o"), enclosing: null, diagnostics: null));
    }

    [Fact]
    public void ADefaultHostedOnAStructCallsTheDispatcherRatherThanOneClosingsQualifiedMember()
    {
        sized.MethodsList.Add(new Method("Name", slots.Int, [], Public)
        {
            DeclaringType = sized,
            Scope = sized.Scope,
            Body = DeclarationFragments.Returning(CloneFragments.Call(sized.MethodsList[0], receiver: null, 40)),
        });
        var both = HandBuiltModel.Struct("Both");
        both.BaseAbstractTypes.AddRange([At(1), At(2)]);
        Qualify(both, 2);
        _ = Plain(both, "Size");
        using var routes = SlotRoutes.Enter([n]);

        var lines = Body(both);

        Assert.Contains("return Size\u01C0Dispatch\u01C0Probe_ISized(__N);", lines);
        Assert.DoesNotContain(lines, line => line.Contains("__Size_Both0(__N)", StringComparison.Ordinal));
    }

    [Fact]
    public void AReceiverClosedByARunTimeValueFindsTheMemberItsTypeQualifiesByItsOwnParameter()
    {
        var forwarding = Ring(slots, out var capacity);
        var closing = slots.Closed(sized, capacity);
        forwarding.BaseAbstractTypes.Add(closing);
        forwarding.MethodsList.Add(new Method("Size", slots.Int, [], Private) { DeclaringType = forwarding, Scope = forwarding.Scope, ImplementedClosing = closing });
        var held = slots.Closed(forwarding, slots.Capture(new LocalVariable("k", slots.Int)).Value);
        using var routes = SlotRoutes.Enter([n, capacity]);

        Assert.Equal("__Size_Ring0", AbstractDispatch.AnswerName(sized.MethodsList[0], held, HandBuiltRefinements.Local(held, "o")));
        Assert.Empty(AbstractDispatch.Values(sized.MethodsList[0], HandBuiltRefinements.Local(held, "o"), enclosing: null, diagnostics: null));
    }

    [Fact]
    public void APropertyQualifiedAtOneOfTwoClosingsIsKeyedAndAPropertyOfOneClosingIsNot()
    {
        var both = Implementing(1, 2);
        _ = Declared(both, At(1));
        var only = Implementing(3);
        _ = Declared(only, At(3));
        using var routes = SlotRoutes.Enter([n]);

        using(ClosingProperties.Enter([only]))
        {
            Assert.False(ClosingProperties.IsKeyed(count));
        }

        using(ClosingProperties.Enter([only, both]))
        {
            Assert.True(ClosingProperties.IsKeyed(count));
        }
    }

    [Fact]
    public void APropertyOfACarrierRoutedAbstractIsNotKeyed()
    {
        var both = Implementing(1, 2);
        _ = Declared(both, At(1));
        using var routes = SlotRoutes.Enter([]);
        using var properties = ClosingProperties.Enter([both]);

        Assert.False(ClosingProperties.IsKeyed(count));
    }

    [Fact]
    public void AKeyedPropertyIsAnsweredForEachClosingTheKeyAdmits()
    {
        var both = Implementing(1, 2);
        _ = Declared(both, At(1));
        _ = Declared(both, closing: null);
        using var routes = SlotRoutes.Enter([n]);
        using var properties = ClosingProperties.Enter([both]);

        var declared = Body(sized);
        var answered = Body(both);

        Assert.Contains("int this[Count\u01C0At __at] { get; set; }", declared);
        Assert.DoesNotContain(declared, line => line.StartsWith("public int Count", StringComparison.Ordinal));
        Assert.Contains("int Probe.ISized.this[Probe.ISized.Count\u01C0At __at]", answered);
        Assert.Contains("get { if(__at.Admits(1)) { return this.__Count_Both0; } return this.Count; }", answered);
        Assert.Contains("set { if(__at.Admits(1)) { this.__Count_Both0 = value; return; } this.Count = value; return; }", answered);
        Assert.DoesNotContain(answered, line => line.StartsWith("int Probe.ISized.Count", StringComparison.Ordinal));
    }

    [Fact]
    public void AnAccessPassesTheClosingItGoesThroughAndAPatternTestsItBesideThePattern()
    {
        var both = Implementing(1, 2);
        _ = Declared(both, At(1));
        var capture = slots.Capture(new LocalVariable("k", slots.Int));
        using var routes = SlotRoutes.Enter([n]);
        using var properties = ClosingProperties.Enter([both]);
        using var kept = Kept((capture, 2, 9));
        var member = new PropertyResult(count, sized, []);
        var pattern = new PropertyPattern(HandBuiltModel.Node(), At(2),
            [new PropertySubpattern(HandBuiltModel.Node(), "Count", new ComparisonPattern(HandBuiltModel.Node(), slots.Int, ComparisonKind.Equal, HandBuiltModel.Literal(slots.Int, 5L)), slots.Int, member)]);

        Assert.Equal("p[new Probe.ISized.Count\u01C0At(2)]", Emit(Read(At(2), member)));
        Assert.Equal("p[new Probe.ISized.Count\u01C0At(__vN => __vN >= 2 && __vN <= 9)]", Emit(Read(slots.Closed(sized, capture.Value), member)));
        Assert.Equal("(p is { } __e1 && (__e1[new Probe.ISized.Count\u01C0At(2)] is 5))", Emit(Is(slots, HandBuiltRefinements.Local(At(2), "p"), pattern)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAssociatedTypeIsPassedToTheInterfaceAndClosedInItsMembers(bool inherited)
    {
        var root = new AbstractType("IRoot", "Probe", new Scope(null), null, null) { Modifiers = Public };
        var owner = inherited ? root : sized;
        var result = new TypeSlot("Result", 0, owner.Scope, owner);
        owner.TypeSlotsList.Add(result);
        sized.BaseAbstractTypes.Add(root);
        sized.MethodsList[0] = new Method("Size", result, [new Parameter("r", result)], Public) { DeclaringType = sized, Scope = sized.Scope };
        var both = Implementing(1, 2);
        both.NestedTypes.Add(new TypeAlias("Result", "Probe", both.Scope, both, null!) { AliasedType = slots.Int });
        _ = Plain(both, "Size", slots.Int);
        _ = Declared(both, At(1));
        _ = Declared(both, closing: null);
        var receiver = new TypeParameter("T", 0, new Scope(null), null);
        receiver.ConstraintsList.Add(new TypeConstraint(At(2)));
        using var routes = SlotRoutes.Enter([n]);
        using var properties = ClosingProperties.Enter([both]);

        var lines = Body(both);

        Assert.Contains("int Probe.ISized<int>.Size(int __N, int r)", lines);
        Assert.Contains(lines, line => line.StartsWith("int Probe.ISized<int>.__Fits(", StringComparison.Ordinal));
        Assert.Contains("int Probe.ISized<int>.this[Probe.ISized<int>.Count\u01C0At __at]", lines);
        Assert.Equal("p[new Probe.ISized<__associated_0_0>.Count\u01C0At(2)]", Emit(Read(receiver, new PropertyResult(count, sized, []))));
    }

    private MemberAccessExpression Read(IMistType held, PropertyResult member)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(held, "p"), "Count", slots.Int, member: member);
    }

    private ConstructedType At(long value)
    {
        return slots.Closed(sized, slots.Literal(value));
    }

    [Theory]
    [InlineData(false, "return this.Take_{0}<")]
    [InlineData(true, "return this.Take\u01C0Restated\u01C0Probe_ISized_{0}<")]
    public void AMethodWithATypePackIsDispatchedOncePerWidth(bool byDefault, string call)
    {
        var slot = Packed(sized, byDefault ? DeclarationFragments.Returning(HandBuiltModel.Literal(slots.Int, 1L)) : null);
        var only = Implementing(1);
        if(!byDefault)
        {
            _ = Packed(only, DeclarationFragments.Returning(HandBuiltModel.Literal(slots.Int, 2L)));
        }

        var uses = new VariadicUseRegistry();
        _ = uses.Record(slot, [1]);
        _ = uses.Record(slot, [2]);
        using var routes = SlotRoutes.Enter([n]);

        var lines = Dispatchers(only, uses);

        Assert.Equal(2, lines.Count(line => line.Contains(".Take", StringComparison.Ordinal) && line.StartsWith("int Probe.ISized.", StringComparison.Ordinal)));
        foreach(var width in new[] { 1, 2 })
        {
            var at = lines.FindIndex(line => line.StartsWith($"int Probe.ISized.Take_{width}<", StringComparison.Ordinal));
            Assert.StartsWith(string.Format(System.Globalization.CultureInfo.InvariantCulture, call, width), lines[at + 2], StringComparison.Ordinal);
        }
    }

    private Method Packed(MemberType owner, Block? body)
    {
        var method = new Method("Take", slots.Int, [], Public) { DeclaringType = owner, Scope = owner.Scope, Body = body };
        var pack = new TypeParameter("U", 0, owner.Scope, null) { PackKind = TypePackKind.Unbracketed };
        method.TypeParametersList.Add(pack);
        method.ParametersList.Add(new Parameter("u", pack));
        owner.MethodsList.Add(method);
        return method;
    }

    private ClassType Implementing(params long[] values)
    {
        var type = HandBuiltModel.Class("Both");
        type.Modifiers = Public;
        type.BaseAbstractTypes.AddRange(values.Select(At));
        return type;
    }

    private void Qualify(ConcreteType owner, long value)
    {
        owner.MethodsList.Add(new Method("Size", slots.Int, [], Private)
        {
            DeclaringType = owner,
            Scope = owner.Scope,
            ImplementedClosing = At(value),
            Body = DeclarationFragments.Returning(HandBuiltModel.Literal(slots.Int, value)),
        });
    }

    private Method Plain(MemberType owner, string name, params IMistType[] taking)
    {
        var method = new Method(name, slots.Int, [.. taking.Select(type => new Parameter("r", type))], Public)
        {
            DeclaringType = owner,
            Scope = owner.Scope,
            Body = DeclarationFragments.Returning(HandBuiltModel.Literal(slots.Int, 7L)),
        };
        owner.MethodsList.Add(method);
        return method;
    }

    private void Map(ConcreteType owner, long value, string source)
    {
        owner.ConformancesList.Add(new ConformanceDeclaration(owner, At(value), "Probe",
            [new MethodMapping(Plain(owner, source), sized.MethodsList[0], At(value))], [], HandBuiltModel.Node()));
    }

    private static List<string> Dispatchers(ConcreteType type, VariadicUseRegistry? uses = null)
    {
        var writer = new CSharpWriter();
        _ = AbstractDispatch.EmitDispatchers(type, [], writer, new DiagnosticBag(), uses);
        return [.. writer.ToString().Split('\n').Select(line => line.Trim())];
    }

    private Property Declared(MemberType owner, IMistType? closing)
    {
        var property = new Property("Count", slots.Int, closing is null ? Public : Private)
        {
            DeclaringType = owner,
            ImplementedClosing = closing,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        owner.PropertiesList.Add(property);
        return property;
    }

    private List<string> Body(MemberType type)
    {
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();
        TypeEmitter.EmitTypeBody(type, ConstraintClosureMap.Build(slots.Refinements.Built.Model, diagnostics), slots.Refinements.Built.Model.VariadicUses, writer, diagnostics);
        Assert.False(diagnostics.HasErrors, string.Join("\n", diagnostics.ToImmutableArray().Select(diagnostic => diagnostic.Message)));
        return [.. writer.ToString().Split('\n').Select(line => line.Trim())];
    }
}