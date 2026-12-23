using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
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

[Trait("Tier", "2")]
public sealed class OverloadNameEmissionTests
{
    private const string Mark = "ǀ";

    private readonly HandBuiltSlots slots = new();
    private readonly ClassType ring;
    private readonly TypeParameter capacity;
    private readonly ClassType show;

    public OverloadNameEmissionTests()
    {
        ring = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
        ring.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        TypeParameterDomainResolver.ProjectValues(ring);
        capacity = ring.TypeParametersList[0];
        show = new ClassType("Show", "Probe", new Scope(null), null, new BodyTypeTypeDeclarationNode()) { Modifiers = new MemberModifiers { Accessibility = Accessibility.Public } };
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OverloadsWhoseEmittedParametersCoincideTakeNamesFromTheirOwnSignatures(bool routed)
    {
        var three = Declare("Name", routed ? Ring(3) : slots.ArrayOf(slots.Literal(3)));
        var four = Declare("Name", routed ? Ring(4) : slots.ArrayOf(slots.Literal(4)));
        var other = Declare("Other", routed ? Ring(4) : slots.ArrayOf(slots.Literal(4)));
        using var routes = SlotRoutes.Enter(routed ? [capacity] : []);
        using var names = OverloadNames.Enter([show.MethodsList]);

        Assert.Equal(routed ? $"Name{Mark}Ring_l3_g" : $"Name{Mark}int_a3_z", OverloadNames.Of(three));
        Assert.Equal(routed ? $"Name{Mark}Ring_l4_g" : $"Name{Mark}int_a4_z", OverloadNames.Of(four));
        Assert.Null(OverloadNames.Of(other));
    }

    [Fact]
    public void OverloadsKeepTheirNamesWhereTheSlotStaysInTheType()
    {
        var three = Declare("Name", Ring(3));
        _ = Declare("Name", Ring(4));
        using var routes = SlotRoutes.Enter([]);
        using var names = OverloadNames.Enter([show.MethodsList]);

        Assert.Null(OverloadNames.Of(three));
        Assert.Equal("Name", OverloadNames.Spelled(three));
    }

    [Fact]
    public void OverloadsApartOnlyInAnOptionalReferenceCoincide()
    {
        var text = Text();
        var required = Declare("Take", text);
        var optional = Declare("Take", SizedSequenceTypes.OptionalOf(text));
        var value = HandBuiltModel.Struct("Value");
        var number = Declare("Num", value);
        _ = Declare("Num", SizedSequenceTypes.OptionalOf(value));
        var constructor = Constructor(text);
        _ = Constructor(SizedSequenceTypes.OptionalOf(text));
        using var names = OverloadNames.Enter([show.MethodsList], [show]);

        Assert.Equal($"Take{Mark}Text", OverloadNames.Of(required));
        Assert.Equal($"Take{Mark}Text_s_b_svoid", OverloadNames.Of(optional));
        Assert.Null(OverloadNames.Of(number));
        Assert.NotNull(OverloadNames.Marker(constructor));
        Assert.NotEqual(OverloadNames.Marker(constructor), OverloadNames.Marker(show.ConstructorsList[1]));
    }

    [Fact]
    public void ConversionsApartOnlyInAnOptionalReferenceTakeNamesCSharpCanDeclare()
    {
        var text = Text();
        var required = HandBuiltModel.Conversion(show, show, text);
        var optional = HandBuiltModel.Conversion(show, show, SizedSequenceTypes.OptionalOf(text));
        using var names = OverloadNames.Enter([show.CastOperatorsList]);
        string[] spelled = [OperatorMethods.Name(required), OperatorMethods.Name(optional)];

        Assert.NotEqual(spelled[0], spelled[1]);
        Assert.All(spelled, name => Assert.All(name, character => Assert.True(char.IsLetterOrDigit(character) || character == '_', name)));
    }

    [Fact]
    public void ANameDoesNotChangeWhenAnotherOverloadIsAdded()
    {
        var three = Declare("Name", Ring(3));
        _ = Declare("Name", Ring(4));
        using var routes = SlotRoutes.Enter([capacity]);
        string? before;

        using(OverloadNames.Enter([show.MethodsList]))
        {
            before = OverloadNames.Of(three);
        }

        _ = Declare("Name", Ring(5));

        using(OverloadNames.Enter([show.MethodsList]))
        {
            Assert.Equal(before, OverloadNames.Of(three));
        }
    }

    [Fact]
    public void AnOverloadCoincidingThroughAHiddenSlotParameterIsRenamedWithItsPartner()
    {
        var n = new TypeParameter("N", 0, new Scope(null), null) { IsDependent = true, Domain = (MistType)slots.Int };
        var len = Declare("Len", slots.ArrayOf(n));
        len.TypeParametersList.Add(n);
        n.DeclaringMethod = len;
        var plain = new Method("Len", slots.Int, [new Parameter("k", slots.Int), new Parameter("a", slots.ArrayOf(UnknownType.Instance))], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = show,
            Scope = show.Scope,
            DeclarationNode = new BodyTypeTypeDeclarationNode(),
        };
        show.MethodsList.Add(plain);
        using var routes = SlotRoutes.Enter([n]);
        using var names = OverloadNames.Enter([show.MethodsList]);

        Assert.Equal($"Len{Mark}int_aN_z", OverloadNames.Of(len));
        Assert.StartsWith($"Len{Mark}int{Mark}int", OverloadNames.Of(plain), StringComparison.Ordinal);
    }

    [Fact]
    public void ASlotErasedInsideAnotherTypesArgumentRenamesTheOverloads()
    {
        var holder = HandBuiltModel.Class("Holder<>");
        holder.TypeParametersList.Add(new TypeParameter("T", 0, holder.Scope, holder));
        var three = Declare("Name", slots.Closed(holder, Ring(3)));
        var four = Declare("Name", slots.Closed(holder, Ring(4)));
        using var routes = SlotRoutes.Enter([capacity]);
        using var names = OverloadNames.Enter([show.MethodsList]);

        Assert.Equal($"Name{Mark}Holder_lRing_l3_g_g", OverloadNames.Of(three));
        Assert.Equal($"Name{Mark}Holder_lRing_l4_g_g", OverloadNames.Of(four));
    }

    [Theory]
    [InlineData("Ring<3>", "Ring<-3>")]
    [InlineData("Ring<a_b>", "Ring<a, b>")]
    [InlineData("int[3]", "int_a3_z")]
    public void TwoSpellingsNeverEncodeAlike(string one, string other)
    {
        Assert.NotEqual(OverloadNames.Encoded(one), OverloadNames.Encoded(other));
        Assert.All(OverloadNames.Encoded(one), character => Assert.True(char.IsLetterOrDigit(character) || character == '_'));
    }

    [Fact]
    public void TheDeclarationACallAndAMethodGroupSpellTheDistinctName()
    {
        var three = Declare("Name", Ring(3));
        var four = Declare("Name", Ring(4));
        using var routes = SlotRoutes.Enter([capacity]);
        using var names = OverloadNames.Enter([show.MethodsList]);
        var created = new NewExpression(HandBuiltModel.Node(), Ring(4), [], null, [], null);
        var call = new InvocationExpression(
            HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), show), "Name", four.ReturnType, []),
            [created], four.ReturnType, four, [Ring(4)]);
        var group = new FunctionReferenceExpression(HandBuiltModel.Node(), null, three, new FunctionType([Ring(3)], three.ReturnType));

        Assert.Contains($" Name{Mark}Ring_l3_g(Probe.Ring r)", MethodEmitter.EmitSignature(three, new DiagnosticBag()), StringComparison.Ordinal);
        Assert.Contains($".Name{Mark}Ring_l4_g(new Probe.Ring(4))", Emit(call), StringComparison.Ordinal);
        Assert.Equal($"Name{Mark}Ring_l3_g", BodyEmitter.FunctionName(group));
    }

    [Fact]
    public void AnExtensionBlocksCoincidingMembersAreDeclaredUnderTheirDistinctNames()
    {
        var block = new ExtensionBlock("self", "Probe", new Scope(null), new ExtensionBlockDeclarationNode()) { CarrierName = "ShowExtensions", ResolvedReceiverType = show };
        foreach(var length in new long[] { 3, 4 })
        {
            block.MethodsList.Add(new Method("Ext", slots.Int, [new Parameter("a", slots.ArrayOf(slots.Literal(length)))], new MemberModifiers { Accessibility = Accessibility.Public })
            {
                DeclaringBlock = block,
                Scope = block.Scope,
                DeclarationNode = new BodyTypeTypeDeclarationNode(),
                Body = HandBuiltModel.Block(new ReturnStatement(new LiteralExpression(HandBuiltModel.Node(), length, slots.Int), slots.Int)),
            });
        }

        using var routes = SlotRoutes.Enter([]);
        using var names = OverloadNames.Enter([block.MethodsList]);
        var writer = new CSharpWriter();
        var anyEmitted = false;

        ExtensionBlockEmitter.Emit(block, writer, new DiagnosticBag(), ref anyEmitted);

        Assert.Contains($"public static int Ext{Mark}int_a3_z(this Show self, int[] a)", Lines(writer));
        Assert.Contains($"public static int Ext{Mark}int_a4_z(this Show self, int[] a)", Lines(writer));
    }

    [Fact]
    public void CoincidingOperatorsAndConversionsBecomeMethodsUnderDistinctNames()
    {
        var modifiers = new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Public };
        var plus3 = new Operator(OperatorKind.Plus, slots.Int, [new Parameter("s", show), new Parameter("r", Ring(3))], modifiers) { DeclaringType = show, DeclarationNode = new BodyTypeTypeDeclarationNode() };
        var plus4 = new Operator(OperatorKind.Plus, slots.Int, [new Parameter("s", show), new Parameter("r", Ring(4))], modifiers) { DeclaringType = show, DeclarationNode = new BodyTypeTypeDeclarationNode() };
        var minus = new Operator(OperatorKind.Minus, slots.Int, [new Parameter("s", show), new Parameter("r", Ring(4))], modifiers) { DeclaringType = show, DeclarationNode = new BodyTypeTypeDeclarationNode() };
        var into3 = new CastOperator(show, new Parameter("r", Ring(3)), isImplicit: true, modifiers) { DeclaringType = show, DeclarationNode = new BodyTypeTypeDeclarationNode() };
        var into4 = new CastOperator(show, new Parameter("r", Ring(4)), isImplicit: false, modifiers) { DeclaringType = show, DeclarationNode = new BodyTypeTypeDeclarationNode() };
        show.OperatorsList.AddRange([plus3, plus4, minus]);
        show.CastOperatorsList.AddRange([into3, into4]);
        using var routes = SlotRoutes.Enter([capacity]);
        using var names = OverloadNames.Enter([show.OperatorsList, show.CastOperatorsList]);

        Assert.True(OperatorMethods.Applies(plus3));
        Assert.True(OperatorMethods.Applies(into4));
        Assert.False(OperatorMethods.Applies(minus));
        Assert.NotEqual(OperatorMethods.Name(plus3), OperatorMethods.Name(plus4));
        Assert.NotEqual(OperatorMethods.Name(into3), OperatorMethods.Name(into4));
        Assert.Contains(Mark, OperatorMethods.Name(into3), StringComparison.Ordinal);
    }

    [Fact]
    public void CoincidingConstructorsTakeAMarkerFirstAndACreationPassesIt()
    {
        var three = Constructor(Ring(3));
        _ = Constructor(Ring(4));
        using var routes = SlotRoutes.Enter([capacity]);
        using var names = OverloadNames.Enter([], [show]);
        var marker = OverloadNames.Marker(three);
        var writer = new CSharpWriter();
        var creation = new NewExpression(HandBuiltModel.Node(), show, [new NewExpression(HandBuiltModel.Node(), Ring(3), [], null, [], null)], three, [], [Ring(3)]);

        ConstructorEmitter.Emit(three, show, writer, new DiagnosticBag());

        Assert.Equal($"Mist.Emission.CSharp.{Mark}New{Mark}Probe_dShow{Mark}Ring_l3_g", marker);
        Assert.NotEqual(marker, OverloadNames.Marker(show.ConstructorsList[1]));
        Assert.Contains($"public Show({marker} {Mark}, Probe.Ring r)", Lines(writer));
        Assert.Equal($"new Show(default({marker}), new Probe.Ring(3))", Emit(creation));
    }

    [Fact]
    public void AConstraintFactoryPassesTheMarkerOfTheConstructorItCalls()
    {
        show.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        var chosen = Constructor(slots.ArrayOf(slots.Refinements.Built.Interner.GetOrCreateUnknownValue(slots.Int)));
        _ = Constructor(slots.ArrayOf(slots.Literal(2)));
        var plain = Constructor(slots.Int);
        using var routes = SlotRoutes.Enter([]);
        using var names = OverloadNames.Enter([], [show]);
        var model = slots.Refinements.Built.Model;
        var made = new TypeParameter("T", 0, new Scope(null), null);
        made.ConstraintsList.AddRange(new[] { chosen, plain }.Select(constructor => new ConstructorConstraint([constructor.ParametersList[0].Type])));
        var maker = HandBuiltModel.Class("Maker<>");
        maker.TypeParametersList.Add(made);
        model.ConstructorConstraintClosures.RecordType(maker, [show], HandBuiltModel.Node());

        var witnesses = ConstraintClosureMap.Build(model, new DiagnosticBag()).For(show);

        Assert.Equal([$"default({OverloadNames.Marker(chosen)}), arg0", "arg0"], witnesses.Select(ConstructorConstraintInterfaces.Arguments));
    }

    [Fact]
    public void CoincidingIndexersTakeAMarkerFirstAndAnAccessPassesIt()
    {
        var three = Indexer(Ring(3));
        _ = Indexer(Ring(4));
        using var routes = SlotRoutes.Enter([capacity]);
        using var names = OverloadNames.Enter([], [show]);
        var marker = OverloadNames.Marker(three)!;
        var writer = new CSharpWriter();
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("s", show));
        var access = new IndexExpression(HandBuiltModel.Node(), receiver, new NewExpression(HandBuiltModel.Node(), Ring(3), [], null, [], null), slots.Int) { Indexer = three };

        IndexerEmitter.Emit(three, emitReadonly: false, readonlyGetter: false, writer, new DiagnosticBag());

        Assert.Contains($"public int this[{marker} {Mark}, Probe.Ring r]", Lines(writer));
        Assert.Equal($"s[default({marker}), new Probe.Ring(3)]", Emit(access));
    }

    [Fact]
    public void ASlotOfAnAbstractThatARenamedMemberAnswersIsImplementedExplicitly()
    {
        var taking = new AbstractType("ITake", "Probe", new Scope(null), null, new BodyTypeTypeDeclarationNode()) { Modifiers = new MemberModifiers { Accessibility = Accessibility.Public } };
        var slot = new Method("Take", slots.Int, [new Parameter("r", Ring(3))], new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = taking, Scope = taking.Scope, DeclarationNode = new BodyTypeTypeDeclarationNode() };
        taking.MethodsList.Add(slot);
        var both = new ClassType("Both", "Probe", new Scope(null), null, new BodyTypeTypeDeclarationNode()) { Modifiers = new MemberModifiers { Accessibility = Accessibility.Public } };
        both.BaseAbstractTypes.Add(taking);
        foreach(var value in new long[] { 3, 4 })
        {
            both.MethodsList.Add(new Method("Take", slots.Int, [new Parameter("r", Ring(value))], new MemberModifiers { Accessibility = Accessibility.Public })
            {
                DeclaringType = both,
                Scope = both.Scope,
                DeclarationNode = new BodyTypeTypeDeclarationNode(),
                Body = HandBuiltModel.Block(),
            });
        }

        using var routes = SlotRoutes.Enter([capacity]);
        using var names = OverloadNames.Enter([taking.MethodsList, both.MethodsList]);
        var writer = new CSharpWriter();
        var anyEmitted = false;

        DistinctAnswerEmitter.Emit(both, writer, new DiagnosticBag(), ref anyEmitted);

        Assert.Null(OverloadNames.Of(slot));
        Assert.Contains($"int ITake.Take(Probe.Ring r) => this.Take{Mark}Ring_l3_g(r);", Lines(writer));
        Assert.Equal($"Take{Mark}Ring_l3_g{Mark}Default", AbstractDispatch.DefaultName(both.MethodsList[0]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMappedSlotOfARenamedMemberIsLeftToItsMapping_WhereTheAbstractIsClosedAndWhereADerivedClassListsItAgain(bool derives)
    {
        var modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        var pairing = new AbstractType("IPair<>", "Probe", new Scope(null), null, new BodyTypeTypeDeclarationNode()) { Modifiers = modifiers };
        var element = new TypeParameter("T", 0, pairing.Scope, pairing);
        pairing.TypeParametersList.Add(element);
        var closing = slots.Closed(pairing, slots.Int);
        var beside = new ClassType("Beside", "Probe", new Scope(null), null, new BodyTypeTypeDeclarationNode()) { Modifiers = modifiers };
        foreach(var value in new long[] { 3, 4 })
        {
            pairing.MethodsList.Add(declare(pairing, "Take", element, value));
            beside.MethodsList.Add(declare(beside, "Take", slots.Int, value));
        }

        var swapped = declare(beside, "Swapped", slots.Int, 3);
        beside.MethodsList.Add(swapped);
        beside.ConformancesList.Add(new ConformanceDeclaration(beside, closing, "Probe",
            [new MethodMapping(swapped, declare(pairing, "Take", slots.Int, 3), closing)], [], HandBuiltModel.Node()));
        var derived = HandBuiltModel.Class("Derived", beside);
        derived.BaseAbstractTypes.Add(closing);
        using var routes = SlotRoutes.Enter([capacity]);
        using var names = OverloadNames.Enter([pairing.MethodsList, beside.MethodsList]);
        var writer = new CSharpWriter();
        var anyEmitted = false;

        DistinctAnswerEmitter.Emit(derives ? derived : beside, writer, new DiagnosticBag(), ref anyEmitted);

        Assert.Equal($"int Probe.IPair<int>.Take{Mark}Ring_l4_g(Probe.Ring r) => this.Take{Mark}Ring_l4_g(r);", writer.ToString().Trim());

        Method declare(MemberType owner, string name, IMistType returns, long value)
        {
            return new Method(name, returns, [new Parameter("r", Ring(value))], modifiers) { DeclaringType = owner, Scope = owner.Scope, DeclarationNode = new BodyTypeTypeDeclarationNode() };
        }
    }

    [Fact]
    public void OverloadsADerivedStructAbsorbsFromItsBaseTakeTheirOwnNamesWhereTheirParametersCoincide()
    {
        var model = slots.Refinements.Built;
        var root = HandBuiltModel.Struct("Root");
        var leaf = HandBuiltModel.Struct("Leaf");
        leaf.BaseType = root;
        var (inherited, own) = (declare(root, "Name", 3), declare(leaf, "Name", 4));
        var (repeated, again) = (declare(root, "Same", 3), declare(leaf, "Same", 3));
        using var routes = SlotRoutes.Enter([capacity]);
        using var names = OverloadNames.Enter(OverloadNames.Families([root, leaf], []));

        Assert.Equal($"Name{Mark}Ring_l3_g", OverloadNames.Of(inherited));
        Assert.Equal($"Name{Mark}Ring_l4_g", OverloadNames.Of(own));
        Assert.Null(OverloadNames.Of(repeated));
        Assert.Null(OverloadNames.Of(again));

        Method declare(StructType owner, string name, long value)
        {
            var method = new Method(name, model.Type("Int32"), [new Parameter("r", Ring(value))], new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = owner, Scope = owner.Scope };
            owner.MethodsList.Add(method);
            return method;
        }
    }

    [Fact]
    public void OverloadsADerivedStructAbsorbsApartInTheirConstraintsTakeTheirDeclaringTypesNames()
    {
        var model = slots.Refinements.Built;
        var root = HandBuiltModel.Struct("Root");
        var leaf = HandBuiltModel.Struct("Leaf");
        leaf.BaseType = root;
        var (inherited, own) = (declare(root, "Name", "IFirst"), declare(leaf, "Name", "ISecond"));
        var (repeated, again) = (declare(root, "Same", "IFirst"), declare(leaf, "Same", "IFirst"));
        using var names = OverloadNames.Enter(OverloadNames.Families([root, leaf], []), [root, leaf]);

        Assert.Equal($"Name{Mark}T{Mark}Probe_dRoot", OverloadNames.Of(inherited));
        Assert.Equal($"Name{Mark}T{Mark}Probe_dLeaf", OverloadNames.Of(own));
        Assert.All([repeated, again], method => Assert.Null(OverloadNames.Of(method)));

        Method declare(StructType owner, string name, string bound)
        {
            var item = new TypeParameter("T", 0, owner.Scope, null);
            item.ConstraintsList.Add(new TypeConstraint(model.Type(bound)));
            var method = new Method(name, model.Type("Int32"), [new Parameter("t", item)], new MemberModifiers { Accessibility = Accessibility.Public })
            {
                DeclaringType = owner,
                Scope = owner.Scope,
                DeclarationNode = HandBuiltModel.Node(),
            };
            method.TypeParametersList.Add(item);
            owner.MethodsList.Add(method);
            return method;
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASlotCopiedPerClosingIsLeftToTheCopiesThatShareItsName(bool copied)
    {
        var copies = new InPlaceUnionCopies();
        var contract = new AbstractType("IRun", "Probe", new Scope(null), null, null);
        var runner = copies.Declare("Runner", null, Accessibility.Public);
        runner.BaseAbstractTypes.Add(contract);
        _ = copies.Run(contract, Accessibility.Public, copies.Api, isStatic: false);
        copies.Run(runner, Accessibility.Public, copies.Api, isStatic: false).ConstraintOverloadName = "Run\u02B90";
        var writer = new CSharpWriter();
        var anyEmitted = false;

        using var specialization = copied ? UnionSpecialization.Enter(copies.Built.Model, new DiagnosticBag()) : null;
        DistinctAnswerEmitter.Emit(runner, writer, new DiagnosticBag(), ref anyEmitted);

        Assert.Equal(!copied, writer.ToString().Contains("IRun.Run<T>(", StringComparison.Ordinal));
    }

    [Fact]
    public void OverloadsADerivedStructAbsorbsFromAGenericBaseTakeTheirOwnNamesWhereTheBaseClauseClosesThemAlike()
    {
        var model = slots.Refinements.Built;
        var (integer, text) = (model.Type("Int32"), model.Type("String"));
        var root = HandBuiltModel.Struct("Root<>");
        var element = new TypeParameter("T", 0, root.Scope, root);
        root.TypeParametersList.Add(element);
        var middle = HandBuiltModel.Struct("Middle<>");
        var passed = new TypeParameter("U", 0, middle.Scope, middle);
        middle.TypeParametersList.Add(passed);
        middle.BaseType = new ConstructedType(root, [passed]);
        var leaf = HandBuiltModel.Struct("Leaf");
        leaf.BaseType = new ConstructedType(middle, [integer]);
        var (inherited, own) = (declare(root, "Name", 3, element), declare(leaf, "Name", 4, integer));
        var (apart, other) = (declare(root, "Apart", 3, element), declare(leaf, "Apart", 4, text));
        var (repeated, again) = (declare(root, "Same", 3, element), declare(leaf, "Same", 3, integer));
        using var routes = SlotRoutes.Enter([capacity]);
        using var names = OverloadNames.Enter(OverloadNames.Families([root, middle, leaf], []), [root, middle, leaf]);

        Assert.Equal($"Name{Mark}Ring_l3_g{Mark}T", OverloadNames.Of(inherited));
        Assert.Equal($"Name{Mark}Ring_l4_g{Mark}int", OverloadNames.Of(own));
        Assert.All([apart, other, repeated, again], method => Assert.Null(OverloadNames.Of(method)));

        Method declare(StructType owner, string name, long value, IMistType second)
        {
            var method = new Method(name, integer, [new Parameter("r", Ring(value)), new Parameter("t", second)], new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = owner, Scope = owner.Scope };
            owner.MethodsList.Add(method);
            return method;
        }
    }

    [Fact]
    public void AnInheritedOverloadThatLeavesASlotOutTakesItsOwnNameBesideTheDerivedStructsOwn()
    {
        var (integer, text) = (slots.Refinements.Built.Type("Int32"), slots.Refinements.Built.Type("String"));
        var root = HandBuiltModel.Struct("Root");
        var leaf = HandBuiltModel.Struct("Leaf<>");
        leaf.BaseType = root;
        var element = new TypeParameter("U", 0, leaf.Scope, leaf);
        leaf.TypeParametersList.Add(element);
        var (inherited, own) = (DeclareOn(root, "Tick", slots.ArrayOf(slots.Literal(2)), text), DeclareOn(leaf, "Tick", slots.ArrayOf(slots.Literal(3)), element));
        var alone = DeclareOn(root, "Alone", slots.ArrayOf(slots.Literal(2)), text);
        var (narrow, wide) = (DeclareOn(root, "Kept", text), DeclareOn(leaf, "Kept", integer));
        using var routes = SlotRoutes.Enter([]);
        using var names = OverloadNames.Enter(OverloadNames.Families([root, leaf], []), [root, leaf]);

        Assert.Equal($"Tick{Mark}int_a2_z{Mark}string", OverloadNames.Of(inherited));
        Assert.Equal($"Tick{Mark}int_a3_z{Mark}U", OverloadNames.Of(own));
        Assert.All([alone, narrow, wide], method => Assert.Null(OverloadNames.Of(method)));
    }

    [Fact]
    public void OverloadsABaseAndADerivedStructSpellAlikeTakeTheNameOfTheTypeThatDeclaresThem()
    {
        var root = HandBuiltSlots.Generic(HandBuiltModel.Struct("Root<>"), "N", slots.Int);
        var leaf = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Leaf<>"), "N", slots.Int);
        leaf.BaseType = new ConstructedType(root, [slots.Literal(3)]);
        var inherited = DeclareOn((StructType)root, "Tick", slots.ArrayOf(root.TypeParametersList[0]));
        var own = DeclareOn(leaf, "Tick", slots.ArrayOf(leaf.TypeParametersList[0]));
        using var routes = SlotRoutes.Enter([]);
        using var names = OverloadNames.Enter(OverloadNames.Families([(StructType)root, leaf], []), [(StructType)root, leaf]);

        Assert.Equal($"Tick{Mark}int_aN_z{Mark}{OverloadNames.Encoded(root.FullyQualifiedName)}", OverloadNames.Of(inherited));
        Assert.Equal($"Tick{Mark}int_aN_z{Mark}{OverloadNames.Encoded(leaf.FullyQualifiedName)}", OverloadNames.Of(own));
    }

    [Fact]
    public void OverloadsThatLeaveASlotOutBesideAWiderParameterTakeTheirOwnNames()
    {
        var wide = Declare("Put", Object(), slots.ArrayOf(slots.Literal(3)));
        var narrow = Declare("Put", Text(), slots.ArrayOf(slots.Literal(4)));
        var plain = Declare("Put", Text());
        using var routes = SlotRoutes.Enter([]);
        using var names = OverloadNames.Enter([show.MethodsList]);
        var call = new InvocationExpression(
            HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), show), "Put", wide.ReturnType, []),
            [new LiteralExpression(HandBuiltModel.Node(), "x", Text()), new NewExpression(HandBuiltModel.Node(), slots.ArrayOf(slots.Literal(3)), [], null, [], null)],
            wide.ReturnType, wide, [Object(), slots.ArrayOf(slots.Literal(3))]);

        Assert.Equal($"Put{Mark}Object{Mark}int_a3_z", OverloadNames.Of(wide));
        Assert.Equal($"Put{Mark}Text{Mark}int_a4_z", OverloadNames.Of(narrow));
        Assert.Null(OverloadNames.Of(plain));
        Assert.Contains($".Put{Mark}Object{Mark}int_a3_z(", Emit(call), StringComparison.Ordinal);
    }

    [Fact]
    public void ConstraintOverloadsThatAlsoDifferInASlotTakeFourNames()
    {
        var structThree = DeclareConstrained(0, slots.ArrayOf(slots.Literal(3)));
        var classThree = DeclareConstrained(1, slots.ArrayOf(slots.Literal(3)));
        var structFour = DeclareConstrained(0, slots.ArrayOf(slots.Literal(4)));
        var classFour = DeclareConstrained(1, slots.ArrayOf(slots.Literal(4)));
        using var routes = SlotRoutes.Enter([]);
        using var names = OverloadNames.Enter([show.MethodsList]);

        Assert.Equal(
            [$"Put\u02B90{Mark}int_a3_z", $"Put\u02B91{Mark}int_a3_z", $"Put\u02B90{Mark}int_a4_z", $"Put\u02B91{Mark}int_a4_z"],
            new[] { structThree, classThree, structFour, classFour }.Select(OverloadNames.Of));
    }

    [Fact]
    public void AConstraintOverloadThatLeavesASlotOutBesideAWiderParameterTakesItsOwnName()
    {
        var wide = DeclareConstrained(0, Object(), slots.ArrayOf(slots.Literal(3)));
        var narrow = DeclareConstrained(0, Text(), slots.ArrayOf(slots.Literal(4)));
        using var routes = SlotRoutes.Enter([]);
        using var names = OverloadNames.Enter([show.MethodsList]);

        Assert.Equal($"Put\u02B90{Mark}Object{Mark}int_a3_z", OverloadNames.Of(wide));
        Assert.Equal($"Put\u02B90{Mark}Text{Mark}int_a4_z", OverloadNames.Of(narrow));
    }

    [Fact]
    public void ACopyOfASlotClosedForAMappingSpellsItsDeclarationsName()
    {
        var three = DeclareConstrained(0, slots.ArrayOf(slots.Literal(3)));
        var four = DeclareConstrained(0, slots.ArrayOf(slots.Literal(4)));
        var copy = new Method("Put", slots.Int, four.ParametersList, four.Modifiers)
        {
            DeclaringType = show,
            Scope = show.Scope,
            DeclarationNode = four.DeclarationNode,
            ConstraintOverloadName = four.ConstraintOverloadName,
        };
        using var routes = SlotRoutes.Enter([]);
        using var names = OverloadNames.Enter([show.MethodsList]);

        Assert.Equal(OverloadNames.Of(four), OverloadNames.Of(copy));
        Assert.NotEqual(OverloadNames.Of(three), OverloadNames.Of(copy));
    }

    [Fact]
    public void ConstraintOverloadsOfOneSlotKeepTheirConstraintNames()
    {
        var ofStruct = DeclareConstrained(0, slots.ArrayOf(slots.Literal(3)));
        var ofClass = DeclareConstrained(1, slots.ArrayOf(slots.Literal(3)));
        using var routes = SlotRoutes.Enter([]);
        using var names = OverloadNames.Enter([show.MethodsList]);

        Assert.Equal("Put\u02B90", OverloadNames.Of(ofStruct));
        Assert.Equal("Put\u02B91", OverloadNames.Of(ofClass));
    }

    [Fact]
    public void AGenericTypesOverloadsBesideItsTypeParameterTakeTheirOwnNames()
    {
        var generic = HandBuiltModel.Class("G<>");
        var t = new TypeParameter("T", 0, generic.Scope, generic);
        generic.TypeParametersList.Add(t);
        var open = DeclareIn(generic, "Put", t, slots.ArrayOf(slots.Literal(3)));
        var closed = DeclareIn(generic, "Put", slots.Int, slots.ArrayOf(slots.Literal(4)));
        using var routes = SlotRoutes.Enter([]);
        using var names = OverloadNames.Enter([generic.MethodsList]);

        Assert.Equal($"Put{Mark}T{Mark}int_a3_z", OverloadNames.Of(open));
        Assert.Equal($"Put{Mark}int{Mark}int_a4_z", OverloadNames.Of(closed));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnOverloadTakingItsOwnClosingIsRenamedOnlyWhereTheValueRouteErasesIt(bool routed)
    {
        var same = DeclareIn(ring, "Take", slots.Closed(ring, capacity));
        var any = DeclareIn(ring, "Take", Object());
        using var routes = SlotRoutes.Enter(routed ? [capacity] : []);
        using var names = OverloadNames.Enter([ring.MethodsList]);

        Assert.Equal(routed ? $"Take{Mark}Ring_lCapacity_g" : null, OverloadNames.Of(same));
        Assert.Null(OverloadNames.Of(any));
    }

    [Fact]
    public void AValueRoutedTypeParameterOfTheMemberAloneRenamesIt()
    {
        var n = new TypeParameter("N", 0, new Scope(null), null) { IsDependent = true, Domain = (MistType)slots.Int };
        var make = Declare("Make");
        make.TypeParametersList.Add(n);
        n.DeclaringMethod = make;
        var wide = Declare("Make", Long());
        using var routes = SlotRoutes.Enter([n]);
        using var names = OverloadNames.Enter([show.MethodsList]);

        Assert.Equal($"Make{Mark}", OverloadNames.Of(make));
        Assert.Null(OverloadNames.Of(wide));
    }

    [Fact]
    public void AMemberThatLeavesNoSlotOutOrHasNoRivalKeepsItsName()
    {
        var unsized = Declare("Put", slots.ArrayOf(slots.Refinements.Built.Interner.GetOrCreateUnknownValue(slots.Int)));
        var text = Declare("Put", Text());
        var alone = Declare("Alone", slots.ArrayOf(slots.Literal(3)));
        using var routes = SlotRoutes.Enter([]);
        using var names = OverloadNames.Enter([show.MethodsList]);

        Assert.Null(OverloadNames.Of(unsized));
        Assert.Null(OverloadNames.Of(text));
        Assert.Null(OverloadNames.Of(alone));
    }

    [Fact]
    public void AnIntrinsicMemberIsNeverRenamedForTheSlotItLeavesOut()
    {
        var intrinsic = new Method("Put", slots.Int, Parameters([slots.ArrayOf(slots.Literal(3))]), new MemberModifiers { IsStatic = true, IsIntrinsic = true })
        {
            DeclaringType = show,
            Scope = show.Scope,
            DeclarationNode = new BodyTypeTypeDeclarationNode(),
        };
        show.MethodsList.Add(intrinsic);
        _ = Declare("Put", Text());
        using var routes = SlotRoutes.Enter([]);
        using var names = OverloadNames.Enter([show.MethodsList]);

        Assert.Null(OverloadNames.Of(intrinsic));
    }

    [Fact]
    public void OperatorsOfOneKindAcrossTypesAreOneFamilyAndAnEqualityKeepsItsPartner()
    {
        var modifiers = new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Public };
        var other = new ClassType("A", "Probe", new Scope(null), null, new BodyTypeTypeDeclarationNode()) { Modifiers = new MemberModifiers { Accessibility = Accessibility.Public } };
        var inOther = new Operator(OperatorKind.Plus, slots.Int, [new Parameter("a", other), new Parameter("r", Ring(3))], modifiers) { DeclaringType = other, DeclarationNode = new BodyTypeTypeDeclarationNode() };
        var inRing = new Operator(OperatorKind.Plus, slots.Int, [new Parameter("o", Object()), new Parameter("r", slots.Closed(ring, capacity))], modifiers) { DeclaringType = ring, DeclarationNode = new BodyTypeTypeDeclarationNode() };
        var minus = new Operator(OperatorKind.Minus, slots.Int, [new Parameter("a", other), new Parameter("r", Ring(3))], modifiers) { DeclaringType = other, DeclarationNode = new BodyTypeTypeDeclarationNode() };
        var equal = new Operator(OperatorKind.EqualEqual, slots.Int, [new Parameter("a", other), new Parameter("r", Ring(3))], modifiers) { DeclaringType = other, DeclarationNode = new BodyTypeTypeDeclarationNode() };
        var equalAny = new Operator(OperatorKind.EqualEqual, slots.Int, [new Parameter("a", other), new Parameter("o", Object())], modifiers) { DeclaringType = other, DeclarationNode = new BodyTypeTypeDeclarationNode() };
        var unequal = new Operator(OperatorKind.NotEqual, slots.Int, [new Parameter("a", other), new Parameter("r", Ring(3))], modifiers) { DeclaringType = other, DeclarationNode = new BodyTypeTypeDeclarationNode() };
        other.OperatorsList.AddRange([inOther, minus, equal, equalAny, unequal]);
        ring.OperatorsList.Add(inRing);
        using var routes = SlotRoutes.Enter([capacity]);
        using var names = OverloadNames.Enter(OverloadNames.Families([other, ring], []));

        Assert.NotNull(OverloadNames.Of(inOther));
        Assert.NotNull(OverloadNames.Of(inRing));
        Assert.True(OperatorMethods.Applies(inOther));
        Assert.True(OperatorMethods.Applies(inRing));
        Assert.Null(OverloadNames.Of(minus));
        Assert.NotNull(OverloadNames.Of(equal));
        Assert.NotNull(OverloadNames.Of(unequal));
        Assert.Null(OverloadNames.Of(equalAny));
    }

    [Fact]
    public void ConstructorsAndIndexersThatLeaveASlotOutBesideARivalTakeAMarker()
    {
        var wide = Constructor(Object(), slots.ArrayOf(slots.Literal(3)));
        var narrow = Constructor(Text(), slots.ArrayOf(slots.Literal(4)));
        var plain = Constructor(slots.Int);
        var sized = Indexer(slots.ArrayOf(slots.Literal(3)));
        var any = Indexer(Object());
        using var routes = SlotRoutes.Enter([]);
        using var names = OverloadNames.Enter([], [show]);

        Assert.NotNull(OverloadNames.Marker(wide));
        Assert.NotNull(OverloadNames.Marker(narrow));
        Assert.NotEqual(OverloadNames.Marker(wide), OverloadNames.Marker(narrow));
        Assert.Null(OverloadNames.Marker(plain));
        Assert.NotNull(OverloadNames.Marker(sized));
        Assert.Null(OverloadNames.Marker(any));
    }

    [Fact]
    public void AStructNestedInAMemberTheNominalBaseForwardsKeepsItsSingleRepresentation()
    {
        var tag = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Tag<>"), "N", slots.Int);
        var holder = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Rr<>"), "N", slots.Int);
        var element = slots.Closed(tag, holder.TypeParametersList[0]);
        using var routes = SlotRoutes.Enter([tag.TypeParametersList[0]]);

        Assert.True(SlotRoutes.IsAnchored(tag.TypeParametersList[0]));

        SlotRoutes.Unanchor([element], parameter => ReferenceEquals(parameter.DeclaringType, holder));
        Assert.True(SlotRoutes.IsAnchored(tag.TypeParametersList[0]));

        SlotRoutes.Unanchor([slots.Closed(ListOf(), element)], parameter => ReferenceEquals(parameter.DeclaringType, holder));
        Assert.False(SlotRoutes.IsAnchored(tag.TypeParametersList[0]));
    }

    private ConstructedType Ring(long value)
    {
        return slots.Closed(ring, slots.Literal(value));
    }

    private Method Declare(string name, params IMistType[] parameters)
    {
        return DeclareIn(show, name, parameters);
    }

    private Method DeclareConstrained(int place, params IMistType[] parameters)
    {
        var method = Declare("Put", parameters);
        method.ConstraintOverloadName = $"Put\u02B9{place}";
        return method;
    }

    private Method DeclareIn(MemberType owner, string name, params IMistType[] parameters)
    {
        var method = new Method(name, slots.Int, Parameters(parameters), new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Public })
        {
            DeclaringType = owner,
            Scope = owner.Scope,
            DeclarationNode = new BodyTypeTypeDeclarationNode(),
        };
        owner.MethodsList.Add(method);
        return method;
    }

    private static List<Parameter> Parameters(IMistType[] types)
    {
        return [.. types.Select((type, ordinal) => new Parameter(ordinal == 0 ? "r" : $"r{ordinal}", type))];
    }

    private static ClassType Object()
    {
        return HandBuiltModel.Class("Object");
    }

    private static ClassType Text()
    {
        return HandBuiltModel.Class("Text");
    }

    private static ClassType Long()
    {
        return HandBuiltModel.Class("Long");
    }

    private Method DeclareOn(StructType owner, string name, params IMistType[] parameters)
    {
        var method = new Method(name, slots.Int, Parameters(parameters), new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = owner,
            Scope = owner.Scope,
            DeclarationNode = new BodyTypeTypeDeclarationNode(),
        };
        owner.MethodsList.Add(method);
        return method;
    }

    private Constructor Constructor(params IMistType[] parameters)
    {
        var constructor = new Constructor("Show", show, Parameters(parameters), new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = show,
            DeclarationNode = new BodyTypeTypeDeclarationNode(),
            Body = HandBuiltModel.Block(),
        };
        show.ConstructorsList.Add(constructor);
        return constructor;
    }

    private Indexer Indexer(IMistType parameter)
    {
        var indexer = new Indexer(slots.Int, [new Parameter("r", parameter)], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = show,
            DeclarationNode = new BodyTypeTypeDeclarationNode(),
        };
        show.IndexersList.Add(indexer);
        return indexer;
    }

    private static ClassType ListOf()
    {
        var list = HandBuiltModel.Class("List<>");
        list.TypeParametersList.Add(new TypeParameter("T", 0, list.Scope, list));
        return list;
    }

    private static List<string> Lines(CSharpWriter writer)
    {
        return [.. writer.ToString().Split('\n').Select(line => line.Trim())];
    }

    private static string Emit(Expression expression)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitExpression(expression, writer, diagnostics);
        Assert.False(diagnostics.HasErrors, string.Join(" | ", diagnostics.ToImmutableArray().Select(diagnostic => diagnostic.Message)));
        return writer.ToString();
    }
}