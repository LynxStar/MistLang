using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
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
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class CopiedNestedTypeTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType ring;
    private readonly TypeParameter capacity;
    private readonly StructType cell;
    private readonly StructType sibling;
    private readonly ClassType tester;
    private readonly TypeParameter t;
    private readonly TypeParameter passed = new("X", 0, new Scope(null), null);

    public CopiedNestedTypeTests()
    {
        ring = Ring(slots, out capacity);
        cell = Nested("Cell");
        sibling = Nested("Sibling");
        tester = Generic("Tester<>");
        t = tester.TypeParametersList[0];
    }

    [Theory]
    [InlineData("bare")]
    [InlineData("tuple")]
    [InlineData("tuple beside the body's own")]
    public void ACopyStampsTheNestedTypeItsBodyNamesAndNotTheOnePassedToIt(string written)
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t]);
        using var copy = TypeEmitter.Specializing(Declared("Fresh", passed), [cell]);
        var element = Written(written);

        Assert.Null(StructStamp.Of(element, new DiagnosticBag()));
        Assert.False(StructStamp.Stamps(element));
        Assert.False(StructStamp.HoldsByValue(element));
        Assert.Contains("__Capacity", StructStamp.Of(cell, new DiagnosticBag()), StringComparison.Ordinal);
        Assert.True(StructStamp.Stamps(cell));
        Assert.True(StructStamp.HoldsByValue(cell));
    }

    [Theory]
    [InlineData("bare")]
    [InlineData("tuple")]
    public void AWitnessOfTheTypePassedToACopyReadsNoSlotOfTheCopy(string written)
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t]);
        using var within = BodyEmitter.Within(ring);
        using var copy = TypeEmitter.Specializing(Declared("Fresh", passed), [cell]);

        Assert.EndsWith(".Plain", BodyEmitter.Witness(Written(written), null), StringComparison.Ordinal);
        Assert.Contains("(int)(__Capacity)", BodyEmitter.Witness(cell, null), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AWitnessOfAUnionHoldingThePassedTypeReadsNoSlotOfTheCopy(bool declaredInTheGeneric)
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t]);
        var method = declaredInTheGeneric ? Declared("Fresh", passed) : Undeclared("Fresh", passed);
        using var copy = TypeEmitter.Specializing(method, [cell]);
        var union = slots.Refinements.Built.Interner.GetOrCreateUnionType([passed, slots.Int]);
        var diagnostics = new DiagnosticBag();

        using var emission = EmissionDiagnostics.Enter(diagnostics);

        Assert.DoesNotContain("__Capacity", BodyEmitter.Witness(union, diagnostics), StringComparison.Ordinal);
        Assert.False(diagnostics.HasErrors);
    }

    [Fact]
    public void AGenericClosedWithThePassedTypeIsHandedAPlainWitness()
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t]);
        using var within = BodyEmitter.Within(ring);
        using var copy = TypeEmitter.Specializing(Declared("Fresh", passed), [cell]);
        var closing = slots.Closed(tester, passed);

        Assert.DoesNotContain("__Capacity", Emit(new NewExpression(HandBuiltModel.Node(), closing, [], null, [], null)), StringComparison.Ordinal);
        Assert.EndsWith(".Plain", Assert.Single(BodyEmitter.StaticOwnerValues(
            tester, new TypeReferenceExpression(HandBuiltModel.Node(), closing), null)), StringComparison.Ordinal);
    }

    [Fact]
    public void ACopyOfAnAnswerLeavesTheTypePassedToTheAnswersOwnParameterUnstamped()
    {
        var answering = new TypeParameter("Y", 0, new Scope(null), null);
        using var routes = SlotRoutes.Enter([capacity]);
        using var copy = TypeEmitter.Copying(Declared("Fresh", passed), Declared("Fresh", answering), [cell]);

        Assert.False(StructStamp.Stamps(answering));
        Assert.True(StructStamp.Stamps(cell));
    }

    [Theory]
    [InlineData("bare", true)]
    [InlineData("bare", false)]
    [InlineData("tuple", true)]
    [InlineData("tuple", false)]
    [InlineData("tuple beside a sibling", true)]
    public void ACopyAndTheBodyOfTheGenericNameOneClosingByTheSameValues(string written, bool declaredInTheGeneric)
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t], passedToCopies: [cell]);
        using var within = BodyEmitter.Within(ring);
        var method = declaredInTheGeneric ? Declared("Add", passed) : Undeclared("Add", passed);

        string inCopy;
        using(TypeEmitter.Specializing(method, [cell]))
        {
            inCopy = BodyEmitter.Witness(Written(written), null);
        }

        var inBody = BodyEmitter.Witness(Written(written, cell), null);

        Assert.Equal(Values(inCopy), Values(inBody));
        Assert.Contains(".Keyed(", inBody, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("bare", true)]
    [InlineData("bare", false)]
    [InlineData("tuple", true)]
    [InlineData("tuple", false)]
    [InlineData("tuple beside a sibling", false)]
    public void ACopyHandedAWitnessReadsTheSlotOfThePassedTypeFromIt(string written, bool declaredInTheGeneric)
    {
        const string handed = "((int)__closing_X.Values[0])";
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t, passed]);
        using var within = BodyEmitter.Within(ring);
        var method = declaredInTheGeneric ? Declared("Add", passed) : Undeclared("Add", passed);
        using var copy = TypeEmitter.Specializing(method, [cell]);

        var witness = BodyEmitter.Witness(Written(written), null);

        Assert.Contains($"[(int)({handed})", witness, StringComparison.Ordinal);
        Assert.DoesNotContain(".Keyed(", witness, StringComparison.Ordinal);
        Assert.Contains(handed, StructStamp.Of(passed, new DiagnosticBag()), StringComparison.Ordinal);
    }

    [Fact]
    public void ACopyHandedAWitnessReadsItInsideACopiedTypeThatIsHandedNoValueForTheSlot()
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t, passed]);
        using var within = BodyEmitter.Within(ring);
        using var host = SlotReach.OfSpecialized(slots.Closed(Generic("Far<>"), cell)).Reach;
        Assert.True(SlotReach.IsOutOfReach(cell));

        using var copy = TypeEmitter.Specializing(Undeclared("Add", passed), [cell]);

        Assert.Contains("[(int)(((int)__closing_X.Values[0]))", BodyEmitter.Witness(passed, null), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACopyDeclaresTheWitnessOfTheTypePassedToItWhereItNamesAGenericThatStoresByIt(bool stores)
    {
        var model = slots.Refinements.Built.Model;
        var far = HandBuiltModel.Class("Far");
        var tally = new ClassType("Tally<>", "Probe", new Scope(null), null, new BodyTypeTypeDeclarationNode());
        tally.TypeParametersList.Add(new TypeParameter("T", 0, tally.Scope, tally));
        var union = slots.Refinements.Built.Interner.GetOrCreateUnionType([passed, slots.Refinements.String]);
        var add = new Method("Add", slots.Int, [new Parameter("value", union)], new MemberModifiers { IsStatic = true })
        {
            Scope = new Scope(null),
            DeclaringType = far,
            Body = Naming(slots.Closed(tally, passed)),
        };
        add.TypeParametersList.Add(passed);
        passed.DeclaringMethod = add;
        far.MethodsList.Add(add);
        _ = model.RegisterType(far);
        _ = model.RegisterType(tally);
        model.AddSelfAssembly("Probe").CompilationUnits.Add(new CompilationUnit { SourcePath = "Probe.mist", Types = { ring, tally, far } });
        model.GenericCalls.Record(add, [cell]);
        if(stores)
        {
            tally.FieldsList.Add(new Field("Hits", slots.Int, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = tally });
        }

        using var routes = SlotRoutes.Enter([capacity]);
        using var specialization = UnionSpecialization.Enter(model, new DiagnosticBag());
        using var witnesses = ClosingWitnesses.Enter(model, new DiagnosticBag());
        using var copy = TypeEmitter.Specializing(add, [cell]);

        Assert.True(UnionSpecialization.Specializes(add));
        Assert.Equal(stores ? ["MistClosing<Cell> __closing_X"] : [], MethodEmitter.HiddenParameters(add));
        Assert.False(ClosingWitnesses.IsPassedToCopy(cell));
    }

    [Theory]
    [InlineData("nothing", true)]
    [InlineData("the passed type", true)]
    [InlineData("its own nested type", true)]
    [InlineData("one type over both", false)]
    public void AMethodIsHandedAWitnessUnlessItsBodyWritesOneTypeOverBothSlots(string body, bool handed)
    {
        using var routes = SlotRoutes.Enter([capacity]);
        passed.DeclaringMethod = Declared("Add", passed, body switch
        {
            "the passed type" => new TupleType([passed, slots.Int]),
            "its own nested type" => cell,
            "one type over both" => new TupleType([passed, cell]),
            _ => null,
        });

        Assert.Equal(handed, ClosingWitnesses.Handed([(passed, [cell])], [], new HashSet<Method>()).Contains(passed));
    }

    [Fact]
    public void AMethodDeclaredElsewhereMayWriteOneTypeOverBothSlots()
    {
        using var routes = SlotRoutes.Enter([capacity]);
        passed.DeclaringMethod = new Method("Add", slots.Int, [], new MemberModifiers { IsStatic = true }) { Body = Naming(new TupleType([passed, cell])) };

        Assert.Contains(passed, ClosingWitnesses.Handed([(passed, [cell])], [], new HashSet<Method>()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASlotAndItsAnswerAreHandedAWitnessTogetherOrNotAtAll(bool confused)
    {
        var answering = new TypeParameter("Y", 0, new Scope(null), null);
        using var routes = SlotRoutes.Enter([capacity]);
        var slot = Undeclared("Add", passed);
        var answer = Declared("Add", answering, confused ? new TupleType([answering, cell]) : null);
        passed.DeclaringMethod = slot;
        answering.DeclaringMethod = answer;

        var handed = ClosingWitnesses.Handed([(passed, [cell]), (answering, [cell])], [(slot, answer)], new HashSet<Method>());

        Assert.Equal(confused ? 0 : 2, handed.Count);
    }

    [Theory]
    [InlineData("two types of its own", false)]
    [InlineData("its own and a passed one", true)]
    [InlineData("one type over both", true)]
    [InlineData("two passed together", false)]
    [InlineData("two passed together by a divided call", true)]
    public void ACallDividesASlotThatTwoOfItsArgumentsReadFromDifferentPlaces(string call, bool divides)
    {
        var second = new TypeParameter("Y", 1, new Scope(null), null);
        var caller = Undeclared("Outer", passed);
        caller.TypeParametersList.Add(second);
        passed.DeclaringMethod = caller;
        second.DeclaringMethod = caller;
        var called = Undeclared("Pair", new TypeParameter("A", 0, new Scope(null), null));
        IReadOnlyList<IMistType> written = call switch
        {
            "two types of its own" => [cell, sibling],
            "its own and a passed one" => [cell, passed],
            "one type over both" => [new TupleType([cell, passed])],
            _ => [passed, second],
        };
        var other = new TypeParameter("Z", 0, new Scope(null), null);
        using var routes = SlotRoutes.Enter([capacity]);

        var divided = DividedSlots.Of(
            [(called, written), (caller, [cell, call.EndsWith("divided call", StringComparison.Ordinal) ? other : cell])],
            [(passed, cell), (second, cell), (other, cell)], []);

        Assert.Equal(divides, divided.Contains(called));
    }

    [Fact]
    public void ADividedSlotDividesTheMethodThatAnswersItAndNeitherIsHandedAWitness()
    {
        var answering = new TypeParameter("Y", 0, new Scope(null), null);
        using var routes = SlotRoutes.Enter([capacity]);
        var slot = Undeclared("Add", passed);
        var answer = Undeclared("Add", answering);
        passed.DeclaringMethod = slot;
        answering.DeclaringMethod = answer;
        var brought = new TypeParameter("Z", 0, new Scope(null), null);

        var divided = DividedSlots.Of([(slot, [new TupleType([cell, brought])])], [(brought, cell)], [(slot, answer)]);

        Assert.Equal(2, divided.Count);
        Assert.Empty(ClosingWitnesses.Handed([(passed, [cell]), (answering, [cell])], [], divided));
    }

    [Theory]
    [InlineData("a copied type", true)]
    [InlineData("a type nested in a copied type", true)]
    [InlineData("an abstract a copied type answers", true)]
    [InlineData("an abstract closed with a copied type's parameter", true)]
    [InlineData("a struct closed with a copied type's parameter", true)]
    [InlineData("a class closed with a copied type's parameter", false)]
    [InlineData("a struct closed with the nested type", false)]
    [InlineData("a type copied for another type", false)]
    public void ATypeWhoseArgumentsBringTheSlotDividesItForTheMethodsItsCopyEmits(string host, bool divides)
    {
        var far = Generic("Far<>");
        var brought = far.TypeParametersList[0];
        MemberType declaring = host switch
        {
            "a type nested in a copied type" => new ClassType("In", "Probe", new Scope(far.Scope), far, new BodyTypeTypeDeclarationNode()),
            "an abstract a copied type answers" => new AbstractType("Abs", "Probe", new Scope(null), null, new BodyTypeTypeDeclarationNode()),
            "an abstract closed with a copied type's parameter" => new AbstractType("Abs<>", "Probe", new Scope(null), null, new BodyTypeTypeDeclarationNode()),
            "a struct closed with a copied type's parameter" or "a struct closed with the nested type" => new StructType("Low<>", "Probe", new Scope(null), null, new BodyTypeTypeDeclarationNode()),
            "a class closed with a copied type's parameter" => Generic("Low<>"),
            _ => far,
        };
        var closes = declaring.Name.EndsWith("<>", StringComparison.Ordinal) && !ReferenceEquals(declaring, far);
        if(closes && declaring.TypeParametersList.Count == 0)
        {
            declaring.TypeParametersList.Add(new TypeParameter("B", 0, declaring.Scope, declaring));
        }

        var method = new Method("Only", slots.Int, [], new MemberModifiers()) { Scope = new Scope(null), DeclaringType = declaring };
        var answer = new Method("Only", slots.Int, [], new MemberModifiers()) { Scope = new Scope(null), DeclaringType = far };
        using var routes = SlotRoutes.Enter([capacity]);

        var divided = DividedSlots.Of(
            [(method, [cell]), .. closes ? [(declaring, [host.EndsWith("the nested type", StringComparison.Ordinal) ? cell : brought])] : Array.Empty<(IHasTypeParameters, IReadOnlyList<IMistType>)>()],
            [(brought, host == "a type copied for another type" ? slots.Int : cell)],
            host == "an abstract a copied type answers" ? [(method, answer)] : []);

        Assert.Equal(divides, divided.Contains(method));
    }

    [Fact]
    public void ACopiedTypeIsHandedNoWitnessForItsOwnParameter()
    {
        using var routes = SlotRoutes.Enter([capacity]);

        Assert.Empty(ClosingWitnesses.Handed([(t, [cell])], [], new HashSet<Method>()));
    }

    [Fact]
    public void AWitnessOfATypePassedToACopyTestsAndStampsWithTheSlotAndKeysStorageWithoutIt()
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t], passedToCopies: [cell]);
        using var within = BodyEmitter.Within(ring);

        var parts = BodyEmitter.Witness(cell, null).Split(".Keyed(");

        Assert.Contains("__w1.__Capacity == __Capacity", parts[0], StringComparison.Ordinal);
        Assert.Contains("__s => ", parts[0], StringComparison.Ordinal);
        Assert.DoesNotContain("__Capacity", parts[1], StringComparison.Ordinal);
        Assert.EndsWith(", null)", parts[1], StringComparison.Ordinal);
        Assert.Equal("__closing_T?.Key", StaticHolders.Key([t]));
    }

    [Fact]
    public void AWitnessBuiltFromAnotherIsKeyedByThatOnesKey()
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t], passedToCopies: [cell]);
        using var within = BodyEmitter.Within(tester);

        var parts = BodyEmitter.Witness(new TupleType([t, slots.Int]), null).Split(".Keyed(");

        Assert.Contains("__closing_T.Is(", parts[0], StringComparison.Ordinal);
        Assert.Contains("__closing_T.Key.Is(", parts[1], StringComparison.Ordinal);
    }

    [Fact]
    public void ANestedTypeNoCopyIsHandedIsNamedByItsSlotValue()
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t], passedToCopies: [cell]);
        using var within = BodyEmitter.Within(ring);

        Assert.StartsWith("new MistClosing<Sibling>([(int)(__Capacity)], ", BodyEmitter.Witness(sibling, null), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyABodyThatReadsTheSlotRegistersTheDefaultOfATypePassedToACopy(bool inside)
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t], passedToCopies: [cell]);
        var body = new TypeReferenceExpression(HandBuiltModel.Node(), cell);

        Assert.False(StampVisibility.Registrable(cell));
        Assert.True(StampVisibility.Registrable(sibling));
        Assert.True(StampVisibility.Nameable(cell));
        Assert.Equal(inside, StampVisibility.Registers(body, [cell], inside ? ring : tester, cell));
    }

    [Theory]
    [InlineData("method", "__Capacity")]
    [InlineData("accessor", "__Capacity")]
    [InlineData("suspending method", "@this.Value.__Capacity")]
    [InlineData("suspending accessor", "@this.__Capacity")]
    public void AWitnessWrittenInsideTheStructCopiesTheSlotOutOfTheReceiverItsLambdasCannotRead(string body, string read)
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t], passedToCopies: [cell]);
        using var inside = Inside(body);
        using var enclosing = body.EndsWith("method", StringComparison.Ordinal) ? BodyEmitter.Within(cell) : null;

        var witness = BodyEmitter.Witness(cell, null);

        Assert.StartsWith($"({read} switch {{ var __Capacityǀheld => new MistClosing<Cell>([], ", witness, StringComparison.Ordinal);
        Assert.Contains("__w1.__Capacity == __Capacityǀheld", witness, StringComparison.Ordinal);
        Assert.Contains("__s => Cell.__CreateDefault(__Capacityǀheld)", witness, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("method", Accessibility.Public, "__Capacity")]
    [InlineData("accessor", Accessibility.Public, "__Capacity")]
    [InlineData("suspending method", Accessibility.Public, "@this.Value.__Capacity")]
    [InlineData("method", Accessibility.Private, "__Capacity")]
    public void ADefaultRegisteredInsideTheStructCopiesTheSlotOutOfTheReceiver(string body, Accessibility accessibility, string read)
    {
        cell.Modifiers = new MemberModifiers { Accessibility = accessibility };
        var model = new ProgramModelClass();
        passed.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        var blank = Undeclared("Blank", passed);
        model.GenericCalls.Record(blank, [cell]);
        var mention = new MethodReferenceExpression(HandBuiltModel.Node(), blank, [cell]);
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t], passedToCopies: [cell]);
        using var stamping = StorageStamping.Enter(model);
        using var inside = Inside(body);

        var registration = Assert.Single(StorageStamping.Registrations(mention, body == "accessor" ? null : cell));

        Assert.Equal($"MistDefault<Cell>.Ensure({read} switch {{ var __Capacityǀheld => () => Cell.__CreateDefault(__Capacityǀheld) }});", registration);
    }

    [Fact]
    public void ADefaultRegisteredInTheClassReadsTheSlotWhereItStands()
    {
        var model = new ProgramModelClass();
        passed.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        var blank = Undeclared("Blank", passed);
        model.GenericCalls.Record(blank, [cell]);
        var mention = new MethodReferenceExpression(HandBuiltModel.Node(), blank, [cell]);
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t], passedToCopies: [cell]);
        using var stamping = StorageStamping.Enter(model);

        Assert.Equal(["MistDefault<Cell>.Ensure(() => Cell.__CreateDefault(__Capacity));"], StorageStamping.Registrations(mention, ring));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADefaultThatReadsACapturedValueIsRegisteredOnlyInTheBodyThatCapturesIt(bool captures)
    {
        var model = new ProgramModelClass();
        var owner = HandBuiltModel.Class("Owner");
        var hidden = new StructType("Hidden<>", "Probe", new Scope(owner.Scope), owner, null) { Modifiers = new MemberModifiers { Accessibility = Accessibility.Private } };
        _ = HandBuiltSlots.Generic(hidden, "N", slots.Int);
        _ = GenericDefaultShapes.Slot(hidden, "size", slots.Int, HandBuiltModel.Literal(slots.Int, 5L));
        var capture = slots.Capture(new LocalVariable("n", slots.Int));
        var closed = slots.Closed(hidden, capture.Value);
        passed.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        var blank = Undeclared("Blank", passed);
        model.GenericCalls.Record(blank, [closed]);
        var mention = new MethodReferenceExpression(HandBuiltModel.Node(), blank, [closed]);
        var body = HandBuiltModel.Block(HandBuiltSlots.Declare(new LocalVariable("made", slots.Int), mention, captures ? [capture] : []));
        using var routes = SlotRoutes.Enter([hidden.TypeParametersList[0]]);
        using var witnesses = ClosingWitnesses.Enter([]);
        using var stamping = StorageStamping.Enter(model);

        Assert.Equal(captures ? 1 : 0, StorageStamping.Registrations(body, owner).Count());
    }

    [Theory]
    [InlineData("method", "__Capacity")]
    [InlineData("suspending method", "@this.Value.__Capacity")]
    [InlineData("suspending accessor", "@this.__Capacity")]
    public void ADefaultHandedOnInsideTheStructCopiesTheSlotOutOfTheReceiver(string body, string read)
    {
        var bag = Bag();
        var bagged = GenericDefaultShapes.Construct(bag, cell);
        passed.ConstraintsList.Add(new ConstructorConstraint([]));
        using var routes = SlotRoutes.Enter([capacity]);
        using var inside = Inside(body);

        var supplied = $"{read} switch {{ var __Capacityǀheld => () => Cell.__CreateDefault(__Capacityǀheld) }}";
        Assert.Equal([supplied], DefaultWitnesses.Arguments(bag, bagged));
        Assert.Equal([supplied], DefaultConstraintWitness.Arguments(bag.TypeParametersList, [cell]));
        Assert.Equal([$"(System.Func<Cell>)({supplied})"], DefaultConstraintWitness.Arguments(bag.TypeParametersList, [cell], typed: true));
        Assert.Equal([$"{read} switch {{ var __Capacityǀheld => () => new Probe.Bag<Cell>(() => Cell.__CreateDefault(__Capacityǀheld)) }}"],
            ConstructorWitnesses.Arguments([passed], [bagged]));
    }

    [Fact]
    public void ADefaultHandedOnInTheClassReadsTheSlotWhereItStands()
    {
        var bag = Bag();
        var bagged = GenericDefaultShapes.Construct(bag, cell);
        passed.ConstraintsList.Add(new ConstructorConstraint([]));
        using var routes = SlotRoutes.Enter([capacity]);
        using var inside = FieldReceiver.Holding(ring, "Ring", []);

        Assert.Equal(["() => Cell.__CreateDefault(__Capacity)"], DefaultWitnesses.Arguments(bag, bagged));
        Assert.Equal(["() => new Probe.Bag<Cell>(() => Cell.__CreateDefault(__Capacity))"], ConstructorWitnesses.Arguments([passed], [bagged]));
    }

    [Fact]
    public void ADefaultThatReadsNoSlotIsHandedOnAsItStands()
    {
        var bag = Bag();
        using var routes = SlotRoutes.Enter([capacity]);
        using var inside = Inside("method");

        Assert.Equal(["() => int.__CreateDefault()"], DefaultWitnesses.Arguments(bag, GenericDefaultShapes.Construct(bag, slots.Int)));
    }

    [Fact]
    public void ASlotTheCarriedReceiverDoesNotHoldKeepsItsOwnName()
    {
        var method = Undeclared("Go", passed);
        var own = HandBuiltSlots.Generic(HandBuiltModel.Class("Other<>"), "Width", slots.Int).TypeParametersList[0];
        own.DeclaringMethod = method;
        using var routes = SlotRoutes.Enter([capacity, own]);
        using var carried = ReceiverSpelling.Enter(cell, qualifiesEveryMember: true, hasCell: true);

        Assert.Equal("@this.Value.__Capacity", SlotReach.Read(capacity));
        Assert.Equal("__Width", SlotReach.Read(own));
    }

    private static Block Naming(IMistType type)
    {
        return HandBuiltModel.Block(new ExpressionStatement(new TypeReferenceExpression(HandBuiltModel.Node(), type)));
    }

    private static ClassType Bag()
    {
        var bag = Generic("Bag<>");
        bag.TypeParametersList[0].ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Default));
        return bag;
    }

    private CompositeScope Inside(string body)
    {
        return new CompositeScope(
            FieldReceiver.Holding(cell, "Cell", []),
            body.StartsWith("suspending", StringComparison.Ordinal)
                ? ReceiverSpelling.Enter(cell, qualifiesEveryMember: true, hasCell: body == "suspending method") : null);
    }

    private sealed class CompositeScope(IDisposable outer, IDisposable? inner) : IDisposable
    {
        public void Dispose()
        {
            inner?.Dispose();
            outer.Dispose();
        }
    }

    private static string Values(string witness)
    {
        return witness.EndsWith(".Plain", StringComparison.Ordinal) ? "" : witness.Split("([")[1].Split("], ")[0];
    }

    private IMistType Written(string written, IMistType? argument = null)
    {
        return written switch
        {
            "tuple" => new TupleType([argument ?? passed, slots.Int]),
            "tuple beside the body's own" => new TupleType([argument ?? passed, cell]),
            "tuple beside a sibling" => new TupleType([argument ?? passed, sibling]),
            _ => argument ?? passed,
        };
    }

    private StructType Nested(string name)
    {
        var nested = new StructType(name, "Probe", new Scope(ring.Scope), ring, new BodyTypeTypeDeclarationNode())
        {
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Public },
        };
        ring.NestedTypes.Add(nested);
        return nested;
    }

    private Method Declared(string name, TypeParameter parameter, IMistType? written = null)
    {
        var method = new Method(name, slots.Int, [], new MemberModifiers { IsStatic = true }) { Scope = new Scope(null), DeclaringType = ring, Body = written is null ? null : Naming(written) };
        method.TypeParametersList.Add(parameter);
        return method;
    }

    private Method Undeclared(string name, TypeParameter parameter)
    {
        var method = Static(name, slots.Int);
        method.TypeParametersList.Add(parameter);
        return method;
    }
}