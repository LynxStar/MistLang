using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Steps;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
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
using Conversion = Mist.Backends.CSharpTranspiler.Staged.Data.Convert;

namespace Mist.Tests.Backend.Staged.Steps;

[Trait("Tier", "2")]
public sealed class OptionalAndUnionLoweringTests
{
    private readonly HandBuiltModel built = new();
    private readonly ClassType number;
    private readonly ClassType text;
    private readonly ClassType truth;
    private readonly ClassType nothing;
    private readonly ClassType animal = HandBuiltModel.Class("Animal");
    private readonly ClassType dog;
    private readonly StructType gauge = HandBuiltModel.Struct("Gauge");
    private readonly IMistType optionalNumber;
    private readonly IMistType numberOrText;

    public OptionalAndUnionLoweringTests()
    {
        number = built.Type("Int32");
        text = built.Type("String");
        truth = built.Type("Boolean");
        nothing = built.Type("Void");
        dog = HandBuiltModel.Class("Dog", animal);
        optionalNumber = Optional(number);
        numberOrText = built.Interner.GetOrCreateUnionType([number, text]);
    }

    [Fact]
    public void TheAbsentValueIsAConstantOfTheOptional()
    {
        var lowered = Lower(optionalNumber, [], new ReturnStatement(Absent(optionalNumber), optionalNumber));

        Assert.Equal("return absent", LoweredSteps.Of(lowered));
    }

    [Fact]
    public void AValueEntersAnOptionalByAStepOfItsOwn()
    {
        var lowered = Lower(optionalNumber, [], new ReturnStatement(HandBuiltModel.Literal(number, 5), optionalNumber));

        Assert.Equal(
            """
            declare t1: Int32 | Void = Present(5) as Int32 | Void
            return t1
            """,
            LoweredSteps.Of(lowered));
    }

    [Fact]
    public void AValueEntersAUnionAsTheConstituentItIs()
    {
        var lowered = Lower(numberOrText, [], new ReturnStatement(HandBuiltModel.Literal(number, 5), numberOrText));

        Assert.Equal(
            """
            declare t1: Int32 | String = Enter(5) as Int32 | String
            return t1
            """,
            LoweredSteps.Of(lowered));
    }

    [Fact]
    public void AValueEntersAUnionThroughTheOnlyConstituentItConvertsTo()
    {
        var animalOrText = built.Interner.GetOrCreateUnionType([animal, text]);
        var pet = new Parameter("pet", dog);

        var lowered = Lower(animalOrText, [pet], new ReturnStatement(Read(pet), animalOrText));

        Assert.Equal(
            """
            declare t1: Animal = Upcast(pet) as Animal
            declare t2: Animal | String = Enter(t1) as Animal | String
            return t2
            """,
            LoweredSteps.Of(lowered));
    }

    [Fact]
    public void ATypeTestOverAnOptionalAsksWhetherItHoldsAValueAndOpensIt()
    {
        var held = new Parameter("held", optionalNumber);
        var value = new LocalVariable("value", number);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Read(held), new TypeTestPattern(HandBuiltModel.Node(), number, value), truth);

        var lowered = Lower(number, [held],
            new IfStatement(test, HandBuiltModel.Block(new ReturnStatement(Read(value), number)), null, conditionBinds: true),
            new ReturnStatement(HandBuiltModel.Literal(number, 0), number));

        Assert.Equal(
            """
            declare value: Int32
            declare t1: Int32 | Void = held
            declare t2: Boolean = IsPresent(t1)
            branch t2
              declare t3: Int32 = Unwrap(t1) as Int32
              store value = t3
            branch t2
              return value
            return 0
            """,
            LoweredSteps.Of(lowered));
    }

    [Fact]
    public void ATestForAbsenceAsksOnlyThat()
    {
        var held = new Parameter("held", optionalNumber);
        var test = new IsPatternExpression(
            HandBuiltModel.Node(), Read(held), new TypeTestPattern(HandBuiltModel.Node(), nothing, null) { TestsAbsence = true }, truth);

        var lowered = Lower(truth, [held], new ReturnStatement(test, truth));

        Assert.Equal(
            """
            declare t1: Int32 | Void = held
            declare t2: Boolean = IsAbsent(t1)
            return t2
            """,
            LoweredSteps.Of(lowered));
    }

    [Fact]
    public void ATypeTestOverAUnionAsksWhatItHoldsAndTakesThat()
    {
        var either = new Parameter("either", numberOrText);
        var word = new LocalVariable("word", text);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Read(either),
            new TypeTestPattern(HandBuiltModel.Node(), text, word, constituent: text) { UnionInput = (UnionType)numberOrText }, truth);

        var lowered = Lower(text, [either],
            new IfStatement(test, HandBuiltModel.Block(new ReturnStatement(Read(word), text)), null, conditionBinds: true),
            new ReturnStatement(HandBuiltModel.Literal(text, "none"), text));

        Assert.Equal(
            """
            declare word: String
            declare t1: Int32 | String = either
            declare t2: Boolean = Holds(t1, String)
            branch t2
              declare t3: String = Take(t1) as String
              store word = t3
            branch t2
              return word
            return "none"
            """,
            LoweredSteps.Of(lowered));
    }

    [Fact]
    public void ATypeTestBelowAConstituentAsksTheUnionFirstAndTheValueSecond()
    {
        var animalOrText = (UnionType)built.Interner.GetOrCreateUnionType([animal, text]);
        var either = new Parameter("either", animalOrText);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Read(either),
            new TypeTestPattern(HandBuiltModel.Node(), dog, null, constituent: animal) { UnionInput = animalOrText }, truth);

        var lowered = Lower(truth, [either], new ReturnStatement(test, truth));

        Assert.Equal(
            """
            declare t1: Animal | String = either
            declare t2: Boolean = Holds(t1, Animal)
            declare t3: Boolean
            branch t2
              declare t4: Animal = Take(t1) as Animal
              declare t5: Boolean = IsType(t4, Dog)
              store t3 = t5
            otherwise
              store t3 = False
            return t3
            """,
            LoweredSteps.Of(lowered));
    }

    [Fact]
    public void CoalescingEvaluatesTheRightSideOnlyWhenTheLeftIsAbsent()
    {
        var held = new Parameter("held", optionalNumber);
        var fallback = new Method("Fallback", number, [], new MemberModifiers { IsStatic = true }) { DeclaringType = animal };
        var target = new MethodReferenceExpression(HandBuiltModel.Node(), fallback);
        var call = new InvocationExpression(HandBuiltModel.Node(), target, [], number, fallback, []);
        var coalesce = new CoalesceExpression(HandBuiltModel.Node(), Read(held), call, number);

        var lowered = Lower(number, [held], new ReturnStatement(coalesce, number));

        Assert.Equal(
            """
            declare t1: Int32
            declare t2: Boolean = IsPresent(held)
            branch t2
              declare t3: Int32 = Unwrap(held) as Int32
              store t1 = t3
            otherwise
              declare t4: Int32 = call Fallback()
              store t1 = t4
            return t1
            """,
            LoweredSteps.Of(lowered));
    }

    [Fact]
    public void ACoalescingAssignmentStoresOnlyWhenTheTargetIsAbsent()
    {
        var slot = new LocalVariable("slot", optionalNumber);
        var assign = new AssignmentExpression(
            HandBuiltModel.Node(), Read(slot), HandBuiltModel.Literal(number, 7), number, isCoalescing: true);

        var lowered = Lower(nothing, [],
            new LocalDeclarationStatement(slot, Absent(optionalNumber)),
            new ExpressionStatement(assign));

        Assert.Equal(
            """
            declare slot: Int32 | Void = absent
            declare t1: Int32 | Void = read slot
            declare t2: Boolean = IsAbsent(t1)
            branch t2
              declare t3: Int32 | Void = Present(7) as Int32 | Void
              store slot = t3
            """,
            LoweredSteps.Of(lowered));
    }

    [Fact]
    public void AConditionalReadOfAClassMemberOpensTheReceiverInATemporary()
    {
        var age = new Field("Age", number, OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = animal };
        animal.FieldsList.Add(age);
        var optionalAnimal = Optional(animal);
        var pet = new Parameter("pet", optionalAnimal);
        var read = new MemberAccessExpression(
            HandBuiltModel.Node(), Read(pet), "Age", optionalNumber, isConditional: true, member: new FieldResult(age, animal, []))
        { PresentType = number };

        var lowered = Lower(optionalNumber, [pet], new ReturnStatement(read, optionalNumber));

        Assert.Equal(
            """
            declare t1: Int32 | Void
            declare t2: Boolean = IsPresent(pet)
            branch t2
              declare t3: Animal = Unwrap(pet) as Animal
              declare t4: Int32 = read t3.Age
              declare t5: Int32 | Void = Present(t4) as Int32 | Void
              store t1 = t5
            otherwise
              store t1 = absent
            return t1
            """,
            LoweredSteps.Of(lowered));
    }

    [Fact]
    public void AConditionalExtensionReadsThePayloadBeforePassingItByValue()
    {
        var extension = new ExtensionBlock("self", "Probe", new(null), null)
        {
            Assembly = new MistAssembly("Probe", MistAssemblyKind.Self),
            CarrierName = "Extensions",
            Receiver = new LocalVariable("self", gauge),
            ResolvedReceiverType = gauge,
        };
        var member = new Method("Inspect", number, [], default) { DeclaringBlock = extension };
        var optionalGauge = Optional(gauge);
        var slot = new LocalVariable("slot", optionalGauge);
        var receiver = new MemberAccessExpression(HandBuiltModel.Node(), Read(slot), "Inspect", optionalNumber, isConditional: true);
        var call = new InvocationExpression(HandBuiltModel.Node(), receiver, [], optionalNumber, member, []);

        var lowered = Lower(optionalNumber, [],
            new LocalDeclarationStatement(slot, Absent(optionalGauge)),
            new ReturnStatement(call, optionalNumber));

        var branch = Assert.Single(lowered.Block.Statements.OfType<Branch>());
        var steps = branch.Then.Statements.OfType<Declare>().ToArray();
        Assert.True(steps is [{ Initial: Read { Place: PayloadPlace }, Local: var saved },
        { Initial: Call { Arguments: [{ Value: LocalValue input }] } }, ..] && saved == input.Local);
    }

    [Fact]
    public void AConditionalCallOnAStructRunsOnWhatTheOptionalHoldsInPlace()
    {
        var bump = new Method("Bump", number, [], new MemberModifiers()) { DeclaringType = gauge };
        gauge.MethodsList.Add(bump);
        var optionalGauge = Optional(gauge);
        var slot = new LocalVariable("slot", optionalGauge);
        var receiver = new MemberAccessExpression(
            HandBuiltModel.Node(), Read(slot), "Bump", optionalNumber, isConditional: true);
        var call = new InvocationExpression(HandBuiltModel.Node(), receiver, [], optionalNumber, bump, []);

        var lowered = Lower(optionalNumber, [],
            new LocalDeclarationStatement(slot, Absent(optionalGauge)),
            new ReturnStatement(call, optionalNumber));

        Assert.Equal(
            """
            declare slot: Gauge | Void = absent
            declare t1: Gauge | Void = read slot
            declare t2: Int32 | Void
            declare t3: Boolean = IsPresent(t1)
            branch t3
              declare t4: Int32 = call payload(slot).Bump()
              declare t5: Int32 | Void = Present(t4) as Int32 | Void
              store t2 = t5
            otherwise
              store t2 = absent
            return t2
            """,
            LoweredSteps.Of(lowered));
    }

    [Fact]
    public void ANarrowedReadOpensTheOptionalWithoutAsking()
    {
        var slot = new LocalVariable("slot", optionalNumber);

        var lowered = Lower(number, [],
            new LocalDeclarationStatement(slot, HandBuiltModel.Literal(number, 5)),
            new ReturnStatement(new LocalReferenceExpression(HandBuiltModel.Node(), slot, number), number));

        Assert.Equal(
            """
            declare slot: Int32 | Void = Present(5) as Int32 | Void
            declare t1: Int32 = Unwrap(slot) as Int32
            return t1
            """,
            LoweredSteps.Of(lowered));
    }

    [Fact]
    public void ASwitchOverAUnionAsksForEachConstituentInTheOrderWritten()
    {
        var either = new Parameter("either", numberOrText);
        var count = new LocalVariable("count", number);
        var selection = new SwitchExpression(HandBuiltModel.Node(), Read(either),
        [
            new SwitchArm(HandBuiltModel.Node(), Held(number, count), null, Read(count)),
            new SwitchArm(HandBuiltModel.Node(), Held(text, null), null, HandBuiltModel.Literal(number, 0)),
        ], number);

        var lowered = Lower(number, [either], new ReturnStatement(selection, number));

        Assert.Equal(
            """
            declare count: Int32
            declare t1: Int32 | String = either
            declare t2: Int32
            declare t3: Boolean = Holds(t1, Int32)
            branch t3
              declare t4: Int32 = Take(t1) as Int32
              store count = t4
            branch t3
              store t2 = count
            otherwise
              declare t5: Boolean = Holds(t1, String)
              branch t5
                store t2 = 0
              otherwise
                Unreachable
            return t2
            """,
            LoweredSteps.Of(lowered));
    }

    [Fact]
    public void AnAbsentOwnedOptionalCarriesNoPayload()
    {
        var owned = Optional(HandBuiltModel.OwnedClass("Handle"));

        var lowered = Lower(owned, [], new ReturnStatement(Absent(owned), owned));

        Assert.Equal("return absent", LoweredSteps.Of(lowered));
    }

    [Fact]
    public void PropagationReadsOneResultAndReturnsTheBoundFailureBeforeUsingSuccess()
    {
        var type = new ConstructedType(built.Type("Result<,>"), [number, text]);
        var parameter = new Parameter("result", type);
        var error = new ElementReadExpression(HandBuiltModel.Node(), text);
        var failure = new ReturnStatement(new ResultConstructionExpression(HandBuiltModel.Node(), error, type, ResultCase.Failure), type);
        var read = new ResultPropagationExpression(HandBuiltModel.Node(), Read(parameter), new ResultTypes(type, number, text), error, failure);
        var success = new ResultConstructionExpression(HandBuiltModel.Node(), read, type, ResultCase.Success);

        var lowered = Lower(type, [parameter], new ReturnStatement(success, type));

        Assert.True(lowered.Block.Statements is
        [
            Declare saved,
            Declare { Initial: Conversion { Kind: ConvertKind.ResultTag } },
            Branch { Otherwise: { } failurePath },
            Declare { Initial: Conversion { Kind: ConvertKind.ResultValue, Value: LocalValue passed } },
            Declare { Initial: Conversion { Kind: ConvertKind.Success } },
            Return,
        ] && saved.Local == passed.Local && failurePath.Statements is
        [
            Declare { Initial: Conversion { Kind: ConvertKind.ResultValue, Value: LocalValue failed } } payload,
            Declare { Initial: Conversion { Kind: ConvertKind.Failure, Value: LocalValue forwarded } },
            Return returned,
        ] && saved.Local == failed.Local && payload.Local == forwarded.Local && returned.Origin == failure);
    }

    private TypeTestPattern Held(IMistType constituent, LocalVariable? binding)
    {
        return new TypeTestPattern(HandBuiltModel.Node(), constituent, binding, constituent) { UnionInput = (UnionType)numberOrText };
    }

    private IMistType Optional(IMistType inner)
    {
        return built.Interner.GetOrCreateUnionType([inner, nothing]);
    }

    private static VoidLiteralExpression Absent(IMistType optional)
    {
        return new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, optional);
    }

    private static LocalReferenceExpression Read(Parameter parameter)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(parameter.Name, parameter.Type) { Parameter = parameter });
    }

    private static LocalReferenceExpression Read(LocalVariable local)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), local);
    }

    private LoweredBody Lower(IMistType result, List<Parameter> parameters, params Statement[] statements)
    {
        var method = new Method("Probe", result, parameters, new MemberModifiers { IsStatic = true }) { DeclaringType = HandBuiltModel.Class("Probes") };
        return BodyLowering.Lower(TestRequests.Create(method, HandBuiltModel.Block(statements), TypeSubstitution.Empty,
            LifetimePlan.Empty, new CloneDerivation([animal, dog, gauge]), truth, number, unit: nothing));
    }
}