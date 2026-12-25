using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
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
using static Mist.Tests.Backend.ValueRouteProbes;

namespace Mist.Tests.Backend;

/// <summary>
/// How a call or method group of an abstract's default names the closing that answers it (abstract-type-unification 15.7,
/// explicit-closing-implementations 8.5).
/// </summary>
[Trait("Tier", "2")]
public sealed class SelfCallRouteTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly AbstractType sized;
    private readonly TypeParameter n;
    private readonly Method size;

    public SelfCallRouteTests()
    {
        (sized, n, size) = Sized("ISized<>", "Size");
    }

    private static MemberModifiers Public => new() { Accessibility = Accessibility.Public };

    [Fact]
    public void ABareGroupInAClasssRestatedDefaultIsReachedThroughTheClosing()
    {
        var both = Reaching(HandBuiltModel.Class("Both"), Group(receiver: null));
        using var routes = SlotRoutes.Enter([n]);

        var lines = Body(both);

        Assert.Contains(lines, line => line.Contains("() => ((Probe.ISized)this).Size(1)", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.Contains("this.Size(", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGroupOnThisInARestatedDefaultBindsTheConformerWhoseMemberItNames(bool structure)
    {
        var child = new AbstractType("IAt", "Probe", new Scope(null), null, null) { Modifiers = Public };
        child.BaseAbstractTypes.Add(At(2));
        _ = Declare(child, "Run", Group(new ThisExpression(HandBuiltModel.Node(), child)));
        ConcreteType only = structure ? HandBuiltModel.Struct("Only") : HandBuiltModel.Class("Only");
        only.Modifiers = Public;
        only.BaseAbstractTypes.Add(child);
        using var routes = SlotRoutes.Enter([n]);

        var bound = Assert.Single(Body(only), line => line.Contains("__receiver =>", StringComparison.Ordinal));

        Assert.StartsWith("return ((System.Func<Only, ", bound, StringComparison.Ordinal);
        Assert.Contains("__receiver.SizeǀRestatedǀProbe_ISized(2)", bound, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("bare")]
    [InlineData("this")]
    [InlineData("lambda")]
    public void AStructsClosureOverItsAbstractsDefaultPassesACopyOfTheSlot(string form)
    {
        var flex = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Flex<>"), "M", slots.Int);
        flex.Modifiers = Public;
        var m = flex.TypeParametersList[0];
        flex.BaseAbstractTypes.Add(slots.Closed(sized, m));
        _ = Declare(flex, "Self", form switch
        {
            "bare" => Group(receiver: null),
            "this" => Group(new ThisExpression(HandBuiltModel.Node(), flex)),
            _ => Lambda(Call(size, [], [], [])),
        });
        using var routes = SlotRoutes.Enter([n, m]);

        var lines = Body(flex);

        Assert.Contains("var __Mǀcaptured = this.__M;", lines);
        Assert.Contains(lines, line => line.Contains("SizeǀRestatedǀProbe_ISized(__Mǀcaptured)", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("plain", "return this.__mistDefaultλ0(3);")]
    [InlineData("group", "__mistDefaultλ0(3)")]
    [InlineData("mapped", "return this.SizeǀRestatedǀProbe_ISized(3);")]
    public void ABodyADerivedStructAbsorbs_PassesTheSlotToTheDefaultItsBaseRan(string form, string call)
    {
        var root = Conforming(HandBuiltModel.Struct("Root"), 3);
        var self = new ThisExpression(HandBuiltModel.Node(), root);
        _ = Declare(root, "Go", form == "group" ? Group(receiver: null) : Through(self, size, [], [], []));
        var leaf = HandBuiltModel.Struct("Leaf");
        (leaf.Modifiers, leaf.BaseType) = (Public, root);
        var own = Declare(leaf, form == "mapped" ? "Own" : "Size", HandBuiltModel.Literal(slots.Int, 5L));
        if(form == "mapped")
        {
            leaf.ConformancesList.Add(new ConformanceDeclaration(leaf, At(3), "Probe", [new MethodMapping(own, size, At(3))], [], HandBuiltModel.Node()));
        }

        using var routes = SlotRoutes.Enter([n]);

        Assert.Contains(Body(leaf), line => line.Contains(call, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACallOnAConcreteReceiverReadsTheRunTimeSlotTheTypeStores(bool structure)
    {
        var flex = (ConcreteType)HandBuiltSlots.Generic(structure ? HandBuiltModel.Struct("Flex<>") : HandBuiltModel.Class("Flex<>"), "M", slots.Int);
        var m = flex.TypeParametersList[0];
        flex.BaseAbstractTypes.Add(slots.Closed(sized, m));
        var held = slots.Closed(flex, slots.Capture(new LocalVariable("k", slots.Int)).Value);
        using var routes = SlotRoutes.Enter([n, m]);

        Assert.Equal(["o.__M"], AbstractDispatch.Values(size, HandBuiltRefinements.Local(held, "o"), enclosing: null, diagnostics: null));
    }

    [Fact]
    public void ACallOnAReceiverViewedAtAnUnknownSlotReadsTheSlotTheTypeStores()
    {
        var flex = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Flex<>"), "M", slots.Int);
        var m = flex.TypeParametersList[0];
        flex.BaseAbstractTypes.Add(slots.Closed(sized, m));
        using var routes = SlotRoutes.Enter([n, m]);

        Assert.Equal(["g.__M"], AbstractDispatch.Values(
            size, HandBuiltRefinements.Local(slots.Closed(flex, new UnknownValueType(slots.Int)), "g"), enclosing: null, diagnostics: null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASelectedDefaultOnThisIsNamedByTheInterfaceItIsCastTo(bool group)
    {
        var told = new AbstractType("ITold", "Probe", new Scope(null), null, null) { Modifiers = Public };
        _ = Declare(told, "Size", HandBuiltModel.Literal(slots.Int, 7L));
        var both = Conforming(HandBuiltModel.Class("Both"), 1);
        both.BaseAbstractTypes.Add(told);
        var self = new ThisExpression(HandBuiltModel.Node(), both);
        var call = new InvocationExpression(
            HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), self, size.Name, slots.Int), [], slots.Int, size, [])
        {
            DefaultClosing = At(1),
        };
        _ = Declare(both, "Self", group ? Group(self, At(1)) : call);

        var lines = Body(both);

        Assert.Contains(group ? "return ((Probe.ISized<Const_1>)this).Size;" : "return ((Probe.ISized<Const_1>)this).Size();", lines);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ASelectedDefaultOnAStructIsItsCopyForThatClosing(long picked)
    {
        var both = Conforming(HandBuiltModel.Struct("Both"), 1, 2);

        Assert.Null(QualifiedCall.ThroughSelectedDefault(both, size, At(picked)));
        Assert.Equal($"SizeǀRestatedǀProbe_ISized_Const_{picked}", QualifiedCall.Name(both, size, At(picked)));
    }

    [Theory]
    [InlineData(false, 1, "((Probe.ISized)this).Size(1)")]
    [InlineData(true, 1, "((Probe.ISized)__receiver).Size(1)")]
    [InlineData(false, 2, "return Size(r);")]
    public void AStructsRestatedDefaultCastsOnlyWhereTheDefaultAnswersItsClosing(bool group, long at, string call)
    {
        var ring = Ring(slots, out var capacity);
        size.ParametersList.Add(new Parameter("r", slots.Closed(ring, n)));
        var both = HandBuiltModel.Struct("Both");
        both.Modifiers = Public;
        foreach(var value in new long[] { 2, 1 })
        {
            var taken = slots.Closed(ring, slots.Literal(value));
            var child = new AbstractType($"IAt{value}", "Probe", new Scope(null), null, null) { Modifiers = Public };
            child.BaseAbstractTypes.Add(At(value));
            _ = Declare(child, $"Run{value}", group ? new FunctionReferenceExpression(HandBuiltModel.Node(), null, size, new FunctionType([taken], slots.Int))
                : Call(size, [], [HandBuiltRefinements.Local(taken, "r")], [taken]));
            both.BaseAbstractTypes.Add(child);
        }

        Declare(both, "Size", HandBuiltModel.Literal(slots.Int, 3L)).ParametersList.Add(new Parameter("r", slots.Closed(ring, slots.Literal(2))));
        using var routes = SlotRoutes.Enter([n, capacity]);

        var lines = Body(both);

        Assert.Contains(lines, line => line.Contains(call.Replace($"({at})", $"({at}, {(group ? "__arg0" : "r")})", StringComparison.Ordinal), StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARoutedDefaultADerivedStructAnswersItself_IsCalledUnderThatMembersName(bool keptForTheBase)
    {
        var child = new AbstractType("IChild", "Probe", new Scope(null), null, null) { Modifiers = Public };
        child.BaseAbstractTypes.Add(At(2));
        _ = Declare(child, "Twice", Call(size, [], [], []));
        var root = HandBuiltModel.Struct("Root");
        root.Modifiers = Public;
        root.BaseAbstractTypes.Add(child);
        if(keptForTheBase)
        {
            _ = Declare(root, "Go", Call(size, [], [], []));
        }

        var leaf = HandBuiltModel.Struct("Leaf");
        leaf.Modifiers = Public;
        leaf.BaseType = root;
        _ = Declare(leaf, "Size", HandBuiltModel.Literal(slots.Int, 3L));
        using var routes = SlotRoutes.Enter([n]);

        Assert.Contains("return SizeǀRestatedǀProbe_ISized(2);", Body(root));
        Assert.Contains("return Size();", Body(leaf));
        Assert.Equal(keptForTheBase, DefaultMemberDuplication.For(leaf, leaf.MethodsList).Exists(entry => ReferenceEquals(entry.Method, size)));
        Assert.Null(AbstractDispatch.RestatedCallName(size, leaf));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARoutedDefaultADerivedStructsWithBlockMaps_IsCopiedOnlyWhereTheProgramCallsItByName(bool called)
    {
        var root = Conforming(HandBuiltModel.Struct("Root"), 2);
        var leaf = HandBuiltModel.Struct("Leaf");
        leaf.Modifiers = Public;
        leaf.BaseType = root;
        var own = Declare(leaf, "Own", HandBuiltModel.Literal(slots.Int, 3L));
        leaf.ConformancesList.Add(new ConformanceDeclaration(leaf, At(2), "Probe", [new MethodMapping(own, size, At(2))], [], HandBuiltModel.Node()));
        Expression[] calls = called ? [Call(size, [], [], [])] : [];
        using var routes = SlotRoutes.Enter([n]);
        using var named = NamedDefaults.Enter(calls.Select(call => new SourceRoot(call, leaf, MistAssembly.Synthetic, Member: null)));

        Assert.Contains("return this.Own();", Body(leaf));
        if(!called)
        {
            Assert.Empty(DefaultMemberDuplication.For(leaf, leaf.MethodsList));
            return;
        }

        Assert.Empty(Assert.Single(DefaultMemberDuplication.For(leaf, leaf.MethodsList)).CalledFrom!);
        Assert.Contains($"public int {AbstractDispatch.RestatedCallName(size, leaf)}(int __N)", Body(leaf));
    }

    [Fact]
    public void AStructsCopyOfADefaultCallsItsParentsSlotAtTheValueItWasGiven()
    {
        var (parent, k, foo) = Sized("IBase<>", "Foo");
        sized.BaseAbstractTypes.Add(slots.Closed(parent, n));
        _ = Declare(sized, "Twice", Call(foo, [], [], []));
        var both = Reaching(HandBuiltModel.Struct("Both"), HandBuiltModel.Literal(slots.Int, 1L));
        using var routes = SlotRoutes.Enter([n, k]);

        Assert.Contains("return FooǀDispatchǀProbe_IBase(__N);", Body(both));
    }

    [Theory]
    [InlineData(true, "s.SizeǀDispatchǀProbe_ISized_Const_1()", "internal")]
    [InlineData(false, "((Probe.ISized<Const_1>)s).Size()", "private")]
    public void ACopyOfAGenericCallsTheRouteOfADefaultWhoseNameTheStructDeclares(bool structure, string expected, string access)
    {
        var hiding = Conforming<ConcreteType>(structure ? HandBuiltModel.Struct("Hiding") : HandBuiltModel.Class("Hiding"), 1);
        hiding.MethodsList.Add(new Method("Size", slots.Int, [], new MemberModifiers { Accessibility = Accessibility.Private })
        {
            DeclaringType = hiding,
            Scope = hiding.Scope,
            Body = Returning(HandBuiltModel.Literal(slots.Int, 3L)),
        });
        var bound = new TypeParameter("T", 0, new Scope(null), null);
        bound.ConstraintsList.Add(new TypeConstraint(At(1)));
        var call = new InvocationExpression(HandBuiltModel.Node(),
            new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(bound, "s"), "Size", slots.Int), [], slots.Int, size, []);
        using var copy = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([bound], [hiding]));

        Assert.Equal(expected, BodyEmitter.Render(call, new DiagnosticBag()));
        Assert.Contains($"{access} int SizeǀDispatchǀProbe_ISized_Const_1()", Body(hiding));
    }

    [Fact]
    public void AStructsGroupOfItsOwnStaticPassesACopyOfTheSlot()
    {
        var box = Box(out var capacity);
        using var routes = SlotRoutes.Enter([capacity]);

        var lines = Body(box);

        Assert.Contains("var __Nǀcaptured = this.__N;", lines);
        Assert.Contains(lines, line => line.Contains("Bump(__Nǀcaptured)", StringComparison.Ordinal));
    }

    [Fact]
    public void AnInheritingStructsGroupOfAStaticNamesItsOwnCopy()
    {
        var box = Box(out var capacity);
        var lone = new StructType("Lone", "Probe", new Scope(null), null, null) { Modifiers = Public, BaseType = slots.Closed(box, slots.Literal(3)) };
        using var routes = SlotRoutes.Enter([capacity]);

        var lines = Body(lone);

        Assert.Contains(lines, line => line.Contains("() => Bump(3)", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AnInheritingStructsGetterPassesACopyOfTheSlotToAnInheritedStatic(bool call, bool own)
    {
        var box = Box(out var capacity);
        var lone = new StructType("Lone", "Probe", new Scope(null), null, null) { Modifiers = Public, BaseType = slots.Closed(box, slots.Literal(3)) };
        var bump = box.MethodsList.Single(method => method.Name == "Bump");
        var owner = own ? lone : box;
        owner.PropertiesList.Add(new Property("Raised", slots.Int, Public)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { Body = Returning(call ? Lambda(Call(bump, [], [], [])) : Raising(bump, receiver: null)) },
        });
        using var routes = SlotRoutes.Enter([capacity]);

        var lines = Body(lone);

        Assert.Contains("var __Nǀcaptured = this.__N;", lines);
        Assert.Contains(lines, line => line.Contains("() => Bump(__Nǀcaptured)", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AGetterNamesTheRestatedDefaultAndPassesTheSlotItsTypeStores(bool structure, bool group)
    {
        var flex = (ConcreteType)HandBuiltSlots.Generic(structure ? HandBuiltModel.Struct("Flex<>") : HandBuiltModel.Class("Flex<>"), "M", slots.Int);
        var m = flex.TypeParametersList[0];
        flex.Modifiers = Public;
        flex.BaseAbstractTypes.Add(slots.Closed(sized, m));
        Expression read = group ? Group(receiver: null) : Call(size, [], [], []);
        flex.PropertiesList.Add(new Property("Read", read.Type, Public) { DeclaringType = flex, Getter = new PropertyAccessor { Body = Returning(read) } });
        using var routes = SlotRoutes.Enter([n, m]);

        var lines = Body(flex);

        Assert.Contains(lines, line => line.StartsWith("return ", StringComparison.Ordinal) && line.Contains("SizeǀRestatedǀProbe_ISized(__M)", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGetterReachesADefaultPastItsClasssOwnOverloadOfTheName(bool group)
    {
        var named = new AbstractType("INamed", "Probe", new Scope(null), null, null) { Modifiers = Public };
        var take = Declare(named, "Take", HandBuiltModel.Literal(slots.Int, 7L));
        take.ParametersList.Add(new Parameter("a", slots.Int));
        var own = HandBuiltModel.Class("Own");
        own.Modifiers = Public;
        own.BaseAbstractTypes.Add(named);
        Declare(own, "Take", HandBuiltModel.Literal(slots.Int, 3L)).ParametersList.Add(new Parameter("a", slots.Refinements.Built.Type("String")));
        Expression read = group
            ? new FunctionReferenceExpression(HandBuiltModel.Node(), null, take, new FunctionType([slots.Int], slots.Int)) { DefaultClosing = named }
            : new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), take) { DefaultClosing = named },
                [HandBuiltModel.Literal(slots.Int, 1L)], slots.Int, take, [slots.Int])
            { DefaultClosing = named };
        own.PropertiesList.Add(new Property("Read", read.Type, Public) { DeclaringType = own, Getter = new PropertyAccessor { Body = Returning(read) } });

        Assert.Contains($"return ((INamed)this).Take{(group ? "" : "(1)")};", Body(own));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ARestatedDefaultNamesAStaticAroundItsAbstractThroughTheTypeDeclaringIt(bool structure, bool group)
    {
        var around = HandBuiltModel.Class("Around");
        var secret = Declare(around, "Secret", HandBuiltModel.Literal(slots.Int, 7L), isStatic: true);
        var nest = new AbstractType("INest", "Probe", new Scope(around.Scope), around, null) { Modifiers = Public };
        _ = Declare(nest, "Run", group ? Raising(secret, receiver: null) : Call(secret, [], [], []));
        ConcreteType taking = structure ? HandBuiltModel.Struct("Taking") : HandBuiltModel.Class("Taking");
        taking.Modifiers = Public;
        taking.BaseAbstractTypes.Add(nest);
        _ = Declare(taking, "Secret", HandBuiltModel.Literal(slots.Int, 3L), isStatic: true);

        Assert.Contains($"return Around.Secret{(group ? "" : "()")};", Body(taking));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AStaticQualifiedInAnInheritedBodyIsPassedACopyOfTheInheritingStructsSlot(bool call, bool constructor)
    {
        var box = Box(out var capacity);
        var bump = box.MethodsList.Single(method => method.Name == "Bump");
        var written = new TypeReferenceExpression(HandBuiltModel.Node(), slots.Closed(box, capacity));
        Expression raised = call ? Lambda(Through(written, bump, [], [], [])) : Raising(bump, written);
        if(constructor)
        {
            box.ConstructorsList.Add(new Constructor(box.Name, box, [], Public)
            {
                DeclaringType = box,
                Scope = box.Scope,
                Body = HandBuiltModel.Block(new LocalDeclarationStatement(new LocalVariable("f", raised.Type), raised)),
            });
        }
        else
        {
            _ = Declare(box, "Written", raised);
        }

        var mid = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Mid<>"), "M", slots.Int);
        mid.Modifiers = Public;
        var passed = mid.TypeParametersList[0];
        mid.BaseType = slots.Closed(box, passed);
        using var routes = SlotRoutes.Enter([capacity, passed]);

        var lines = Body(mid);

        Assert.Contains("var __Mǀcaptured = this.__M;", lines);
        Assert.Contains(lines, line => line.Contains("() => Probe.Box<TM>.Bump(__Mǀcaptured)", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AClosureReadingAStructsBareStaticFindsItsStorageThroughACopyOfTheSlot(bool property)
    {
        var box = Box(out var capacity);
        var shared = new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true };
        var hits = new Field("hits", slots.Int, OwnershipKind.Unrestricted, shared) { DeclaringType = box };
        var size = new Property("hits", slots.Int, shared) { DeclaringType = box, Getter = new PropertyAccessor(), Setter = new PropertyAccessor() };
        Expression read = property ? new PropertyReferenceExpression(HandBuiltModel.Node(), size) : new FieldReferenceExpression(HandBuiltModel.Node(), hits);
        _ = box.MethodsList.RemoveAll(method => method.Name == "Raise");
        box.PropertiesList.AddRange(property ? [size] : []);
        box.FieldsList.AddRange(property ? [] : [hits]);
        _ = Declare(box, "Read", Lambda(read));
        var mid = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Mid<>"), "M", slots.Int);
        mid.Modifiers = Public;
        var passed = mid.TypeParametersList[0];
        mid.BaseType = slots.Closed(box, passed);
        using var routes = SlotRoutes.Enter([capacity, passed]);

        Assert.Contains(Body(box), line => line.Contains("() => Probe.Box<TN>.__StaticsOf(__Nǀcaptured).hits", StringComparison.Ordinal));
        Assert.Contains(Body(mid), line => line.Contains("() => Probe.Mid<TM>.__StaticsOf(__Mǀcaptured).hits", StringComparison.Ordinal));
    }

    private FunctionReferenceExpression Raising(Method bump, Expression? receiver)
    {
        return new FunctionReferenceExpression(HandBuiltModel.Node(), receiver, bump, new FunctionType([], slots.Int));
    }

    private LambdaExpression Lambda(Expression body)
    {
        return new LambdaExpression(HandBuiltModel.Node(), [], body, null, false, new FunctionType([], slots.Int));
    }

    private StructType Box(out TypeParameter capacity)
    {
        var box = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Box<>"), "N", slots.Int);
        box.Modifiers = Public;
        capacity = box.TypeParametersList[0];
        var bump = Declare(box, "Bump", HandBuiltModel.Literal(slots.Int, 1L), isStatic: true);
        _ = Declare(box, "Raise", Raising(bump, receiver: null));
        return box;
    }

    private (AbstractType Type, TypeParameter Slot, Method Member) Sized(string name, string member)
    {
        var type = (AbstractType)HandBuiltSlots.Generic(new AbstractType(name, "Probe", new Scope(null), null, null) { Modifiers = Public }, "N", slots.Int);
        TypeParameterDomainResolver.ProjectValues(type);
        return (type, type.TypeParametersList[0], Declare(type, member, HandBuiltModel.Literal(slots.Int, 7L)));
    }

    private T Reaching<T>(T type, Expression returned)
        where T : ConcreteType
    {
        type.Modifiers = Public;
        foreach(var value in new long[] { 2, 1 })
        {
            var child = new AbstractType($"IAt{value}", "Probe", new Scope(null), null, null) { Modifiers = Public };
            child.BaseAbstractTypes.Add(At(value));
            _ = Declare(child, $"Run{value}", returned);
            type.BaseAbstractTypes.Add(child);
        }

        return type;
    }

    private T Conforming<T>(T type, params long[] values)
        where T : ConcreteType
    {
        type.Modifiers = Public;
        type.BaseAbstractTypes.AddRange(values.Select(At));
        return type;
    }

    private static Method Declare(MemberType owner, string name, Expression returned, bool isStatic = false)
    {
        var method = new Method(name, returned.Type, [], new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = isStatic })
        {
            DeclaringType = owner,
            Scope = owner.Scope,
            Body = Returning(returned),
        };
        owner.MethodsList.Add(method);
        return method;
    }

    private static Block Returning(Expression returned)
    {
        return HandBuiltModel.Block(new ReturnStatement(returned, returned.Type));
    }

    private FunctionReferenceExpression Group(Expression? receiver, IMistType? closing = null)
    {
        return new FunctionReferenceExpression(HandBuiltModel.Node(), receiver, size, new FunctionType([], slots.Int)) { DefaultClosing = closing };
    }

    private ConstructedType At(long value)
    {
        return slots.Closed(sized, slots.Literal(value));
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