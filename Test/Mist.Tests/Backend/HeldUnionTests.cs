using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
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
/// One C# generic serves every closing of T, so a value tested through T may arrive as a union's carrier and its
/// test has to ask the object the union holds (type-unions 8.5). Only a parameter some closing fills that way pays.
/// </summary>
public sealed class HeldUnionTests
{
    private readonly HandBuiltModel model = new();
    private readonly TypeParameter open = new("T", 0, new Scope(null), null);

    [Fact]
    public void AUnionClosingAViewHidesFillsTheParameterItIsPassedTo()
    {
        var built = new HandBuiltModel();
        var box = HandBuiltModel.Class("Box<>");
        var stored = new TypeParameter("V", 0, box.Scope, box);
        box.TypeParametersList.Add(stored);
        _ = built.Interner.GetOrCreateConstructedType(box, [new UnionType([built.Type("Int32"), built.Type("String")])]);
        var taken = new TypeParameter("T", 0, new Scope(null), null);

        using(HeldUnions.Enter(built.Model))
        {
            Assert.False(HeldUnions.IsFilled(taken));
        }

        using var witnesses = ClosingWitnesses.Enter([], viewed: [(taken, stored)]);
        using var held = HeldUnions.Enter(built.Model);

        Assert.True(HeldUnions.IsFilled(taken));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AUnionReachesTheParameterItIsForwardedTo()
    {
        var outer = Generic("Outer");
        var inner = Generic("Inner");
        var other = Generic("Other");

        var filled = HeldUnions.Filled(
            [(inner, [outer.TypeParametersList[0]]), (outer, [Union()]), (other, [model.Type("Int32")])], []);

        Assert.Equal([inner.TypeParametersList[0], outer.TypeParametersList[0]], filled.OrderBy(parameter => parameter.DeclaringType!.Name));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AUnionClosingASlot_ReachesTheMethodThatAnswersIt()
    {
        var slot = Generic("Slot");
        var answer = Generic("Answer");

        Assert.Contains(answer.TypeParametersList[0], HeldUnions.Filled([(slot, [Union()])], [(slot, answer)]));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOptionalHasNoCarrierUnlessItsPresentTypeIsAUnion(bool several)
    {
        var generic = Generic("Test");
        IMistType[] members = several ? [model.Type("Int32"), model.Type("String"), model.Type("Void")] : [model.Type("Int32"), model.Type("Void")];

        Assert.Equal(several, HeldUnions.Filled([(generic, [new UnionType(members)])], []).Count == 1);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Void", true)]
    [InlineData("Int32", false)]
    [InlineData(null, false)]
    public void AParameterAdmitsVoid_WhereAClosingForwardsVoidToItAndNotUnknown(string? closing, bool expected)
    {
        var outer = Generic("Outer");
        var inner = Generic("Inner");
        IMistType argument = closing is null ? UnknownType.Instance : model.Type(closing);

        var voidable = HeldUnions.Voidable([(inner, [outer.TypeParametersList[0]]), (outer, [argument])], []);

        Assert.Equal(expected, voidable.Contains(inner.TypeParametersList[0]));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnIsTestOfAFilledParameter_AsksTheHeldObject()
    {
        Assert.Equal("value is string s", Is(TypeTest("String", "s")));

        using var held = HeldUnions.Enter([open]);

        Assert.Equal("(value is var __e1 && (MistUnion.Held(__e1) is string s))", Is(TypeTest("String", "s")));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Int32", "Animal", true)]
    [InlineData("Int32", "Int32", false)]
    [InlineData("Dog", "Animal", false)]
    [InlineData("Animal", "Dog", false)]
    [InlineData("Dog", "Cat", true)]
    [InlineData("String", "IHold", true)]
    [InlineData("Dog", "IHold", false)]
    [InlineData("T", "Animal", false)]
    [InlineData("Number", "IGet<Int32>", true)]
    [InlineData("String", "IGet<Int32>", true)]
    [InlineData("Holder", "IGet<String>", true)]
    [InlineData("Holder", "IGet<Int32>", false)]
    [InlineData("Dog", "IGet<Int32>", false)]
    public void ATestAClosingMakesImpossible_AsksTheBoxedValue(string closing, string tested, bool boxed)
    {
        var animal = HandBuiltModel.Class("Animal");
        var slots = new HandBuiltSlots();
        var get = new DeclarationFragments().Abstract("IGet");
        get.TypeParametersList.Add(new TypeParameter("A", 0, get.Scope, get));
        var holder = HandBuiltModel.Struct("Holder");
        var ofInteger = slots.Closed(get, model.Type("Int32"));
        holder.BaseAbstractTypes.Add(ofInteger);
        var types = new Dictionary<string, IMistType>
        {
            ["Animal"] = animal,
            ["Dog"] = HandBuiltModel.Class("Dog", animal),
            ["Cat"] = HandBuiltModel.Class("Cat", animal),
            ["Int32"] = model.Type("Int32"),
            ["String"] = model.Type("String"),
            ["IHold"] = new DeclarationFragments().Abstract("IHold"),
            ["T"] = open,
            ["Holder"] = holder,
            ["Number"] = HandBuiltModel.Struct("Number"),
            ["IGet<Int32>"] = ofInteger,
            ["IGet<String>"] = slots.Closed(get, model.Type("String")),
        };
        using var closed = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([open], [types[closing]]));

        Assert.Equal(boxed, HeldUnions.Tests(new TypeTestPattern(HandBuiltModel.Node(), types[tested], null), open));
        Assert.Equal("(object)v", HeldUnions.Held(new TypeTestPattern(HandBuiltModel.Node(), types[tested], null), open, "v"));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ANegatedTestOfAFilledParameter_AsksTheHeldObject()
    {
        using var held = HeldUnions.Enter([open]);

        Assert.Contains("MistUnion.Held(", Is(new NegatedPattern(HandBuiltModel.Node(), open, TypeTest("String", null))));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ASwitchArmOverAFilledParameter_AsksTheHeldObject()
    {
        var node = HandBuiltModel.Node();
        var integer = model.Type("Int32");
        var choice = new SwitchExpression(node, Value(),
        [
            new SwitchArm(node, TypeTest("String", "s"), null, HandBuiltModel.Literal(integer, 1)),
            new SwitchArm(node, new CatchAllPattern(node, open, null), null, HandBuiltModel.Literal(integer, 0)),
        ], integer);

        using var held = HeldUnions.Enter([open]);

        Assert.Equal("value switch { var __e1 when (MistUnion.Held(__e1) is string s) => 1, var _ => 0 }", Emit(choice));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void ACombinedTestInACopyClosedWithAUnion_AsksTheHeldObject(bool closed)
    {
        using var held = HeldUnions.Enter([open]);
        using var copy = closed ? Copy(Union()) : null;

        Assert.Equal("(value is var __e1 && !((__e1 is var __e2 && (MistUnion.Held(__e2) is int))))", Is(Not(TypeTest("Int32", null))));
        Assert.Equal("(value is var __e1 && ((__e1 is var __e2 && (MistUnion.Held(__e2) is int)) || !((__e1 is var __e3 && (MistUnion.Held(__e3) is string)))))",
            Is(Or(TypeTest("Int32", null), Not(TypeTest("String", null)))));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACombinedSwitchArmInACopyClosedWithAUnion_AsksTheHeldObject()
    {
        var node = HandBuiltModel.Node();
        var integer = model.Type("Int32");
        var choice = new SwitchExpression(node, Value(),
        [
            new SwitchArm(node, Not(TypeTest("Int32", null)), null, HandBuiltModel.Literal(integer, 1)),
            new SwitchArm(node, new CatchAllPattern(node, open, null), null, HandBuiltModel.Literal(integer, 0)),
        ], integer);

        using var held = HeldUnions.Enter([open]);
        using var copy = Copy(Union());

        Assert.Equal("value switch { var __e1 when !((__e1 is var __e2 && (MistUnion.Held(__e2) is int))) => 1, var _ => 0 }", Emit(choice));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACombinationBesideATest_MeetsTheObjectThatTestHeld()
    {
        var integer = model.Type("Int32");
        var five = new ComparisonPattern(HandBuiltModel.Node(), integer, ComparisonKind.Equal, HandBuiltModel.Literal(integer, 5));

        using var held = HeldUnions.Enter([open]);
        using var copy = Copy(Union());

        Assert.Equal("(value is var __e1 && (MistUnion.Held(__e1) is int n and not 5))",
            Is(new ConjunctionPattern(HandBuiltModel.Node(), integer, [TypeTest("Int32", "n"), Not(five)])));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AVoidTestOverAUnionACopyCollapsesToAnOptional_TestsForNull()
    {
        var union = new UnionType([open, model.Type("String"), model.Type("Void")]);
        var absent = new TypeTestPattern(HandBuiltModel.Node(), model.Type("Void"), null, model.Type("Void")) { UnionInput = union };
        var test = new IsPatternExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", union)), absent, model.Type("Boolean"));

        using(Copy(model.Type("String")))
        {
            Assert.Equal("value is null", Emit(test));
        }

        using var copy = Copy(model.Type("Int32"));
        Assert.Equal("value.AsVoidOrNull is Void", Emit(test));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACopyClosedWithAnOptional_BoxesOnlyForATypeItCannotHold()
    {
        using var copy = Copy(new UnionType([model.Type("Int32"), model.Type("Void")]));

        Assert.Equal("value is not int", Is(Not(TypeTest("Int32", null))));
        Assert.Equal("(value is var __e1 && ((__e1 is int) || (__e1 is var __e2 && ((object)__e2 is string))))",
            Is(Or(TypeTest("Int32", null), TypeTest("String", null))));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void ATupleElementOfAFilledParameter_AsksTheHeldObject(bool closed)
    {
        using var held = HeldUnions.Enter([open]);
        using var copy = closed ? Copy(Union()) : null;

        Assert.Equal("(pair is (var __e1, var _) && (MistUnion.Held(__e1) is int))", IsPair(Pair(TypeTest("Int32", null))));
        Assert.Equal("(pair is (var __e1, var _) && !((__e1 is var __e2 && (MistUnion.Held(__e2) is int))))", IsPair(Pair(Not(TypeTest("Int32", null)))));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void ANegatedTupleOfAFilledParameter_AsksTheHeldObject(bool closed)
    {
        using var held = HeldUnions.Enter([open]);
        using var copy = closed ? Copy(Union()) : null;

        Assert.Equal("(pair is var __e1 && !((__e1 is (var __e2, var _) && (MistUnion.Held(__e2) is int))))",
            IsPair(new NegatedPattern(HandBuiltModel.Node(), PairType(), Pair(TypeTest("Int32", null)))));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACombinationThatAsksNoType_StandsAsWrittenInACopy()
    {
        using var held = HeldUnions.Enter([open]);
        using var copy = Copy(Union());
        var any = new CatchAllPattern(HandBuiltModel.Node(), open, null);

        Assert.Equal("value is (var _ or var _)", Is(Or(any, any)));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ATestOfTheParameterItself_StandsAsWritten()
    {
        var before = Is(new TypeTestPattern(HandBuiltModel.Node(), open, null));

        using var held = HeldUnions.Enter([open]);

        Assert.Equal(before, Is(new TypeTestPattern(HandBuiltModel.Node(), open, null)));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACarrierAnswersForItsPayloadOnlyWhereSomeParameterIsFilled()
    {
        Assert.DoesNotContain("ICarrier", Carrier());

        using var held = HeldUnions.Enter([open]);

        Assert.Contains("struct Union_Int32_String : MistUnion.ICarrier", Carrier());
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("T", true)]
    [InlineData("Int32", false)]
    [InlineData(null, false)]
    public void ATestSplitsAClosing_WhereItsConstituentIsAFilledParameter(string? constituent, bool splits)
    {
        IMistType? entry = constituent is null ? null : constituent == "T" ? open : model.Type(constituent);
        var test = new TypeTestPattern(HandBuiltModel.Node(), open, null, entry);

        Assert.Equal(splits, HeldUnions.Splits(test, [open]));
        Assert.False(HeldUnions.Splits(test, []));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACarrierHoldingTheClosingOfATestedParameter_AnswersTheClosingWhole()
    {
        var wide = new UnionType([model.Type("Boolean"), model.Type("Int32"), model.Type("String")]);
        const string accessor = "internal Union_Int32_String? AsChoice_Int32_StringOrNull\n        => _tag == 2 ? (Union_Int32_String)AsInt32"
            + " : _tag == 3 ? (Union_Int32_String)AsString : (Union_Int32_String?)null;";

        using(HeldUnions.Enter([open]))
        {
            Assert.DoesNotContain("AsChoice_", Carrier(wide, Union()));
        }

        using var held = HeldUnions.Enter([open], splitting: true);

        Assert.Contains(accessor, Carrier(wide, Union()).ReplaceLineEndings("\n"));
        Assert.DoesNotContain("Union_Boolean_Int32_String?", Carrier(Union(), wide));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AFilledParameterConvertedToUnknown_LeavesItsCarrierBehind()
    {
        Assert.Equal("value", CastLowering.Implicit(ToUnknown(open), "value"));

        using var held = HeldUnions.Enter([open]);

        Assert.Equal("MistUnion.Held(value)", CastLowering.Implicit(ToUnknown(open), "value"));
        Assert.Equal("MistUnion.Held(value)", CastLowering.Implicit(ToUnknown(new UnionType([open, model.Type("Void")])), "value"));
        Assert.Equal("(value).Payload", CastLowering.Implicit(ToUnknown(Union()), "value"));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AFilledParameterConvertedToAnOptionalOfUnknown_IsAbsentWhereItsCarrierHoldsVoid()
    {
        var optional = new UnionType([UnknownType.Instance, model.Type("Void")]);
        using var held = HeldUnions.Enter([open], [open]);
        BodyEmitter.ResetTemporaries();

        Assert.Equal("(MistUnion.Held(value) is var __e1 && __e1 is Standard.Void ? null : __e1)", UnknownUnions.Widening(open, optional, "value"));
        Assert.Equal([open], HeldUnions.Boxed(open, optional));
        Assert.Same(open, HeldUnions.Entered(new TypeTestPattern(HandBuiltModel.Node(), open, new LocalVariable("t", open)), optional));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Int32")]
    [InlineData("String")]
    public void AValueThatIsNotAFilledParameter_ConvertsToUnknownAsItStands(string name)
    {
        using var held = HeldUnions.Enter([open]);

        Assert.Equal("value", CastLowering.Implicit(ToUnknown(model.Type(name)), "value"));
        Assert.Equal("value", CastLowering.Implicit(ToUnknown(new TypeParameter("U", 1, new Scope(null), null)), "value"));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void OnlyAConversionToUnknownBoxesTheParameter()
    {
        var integer = model.Type("Int32");

        Assert.Equal([open], HeldUnions.Boxed(open, UnknownType.Instance));
        Assert.Equal([open], HeldUnions.Boxed(new TupleType([integer, open]), new TupleType([integer, UnknownType.Instance])));
        Assert.Empty(HeldUnions.Boxed(open, open));
        Assert.Empty(HeldUnions.Boxed(integer, UnknownType.Instance));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnUnknownBoundAsAFilledParameter_EntersTheUnionAgain()
    {
        var test = new TypeTestPattern(HandBuiltModel.Node(), open, new LocalVariable("t", open));
        var boxed = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("boxed", UnknownType.Instance));
        var expression = new IsPatternExpression(HandBuiltModel.Node(), boxed, test, model.Type("Boolean"));
        using var witnesses = ClosingWitnesses.Enter([open]);

        Assert.Equal("(boxed is T t && __closing_T.Is(t))", Emit(expression));

        using var held = HeldUnions.Enter([open], [open]);

        Assert.Equal("(boxed is var __e1 && __closing_T.Enter(__e1) is T t && __closing_T.Is(t))", Emit(expression));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("t", "boxed is T { } t && __closing_T.Is(t)", "boxed is var __e1 && __closing_T.Enter(__e1) is T { } t && __closing_T.Is(t)")]
    [InlineData(null, "boxed is T { } __e1 && __closing_T.Is(__e1)", "boxed is var __e1 && __closing_T.Enter(__e1) is T { } __e2 && __closing_T.Is(__e2)")]
    public void AnUnknownMatchedByAPropertyPatternOfAFilledParameter_EntersTheUnionAgain(string? binding, string plain, string entered)
    {
        var heading = new TypeTestPattern(HandBuiltModel.Node(), open, null);
        var test = new PropertyPattern(HandBuiltModel.Node(), open, [], binding is null ? null : new LocalVariable(binding, open), heading);
        var boxed = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("boxed", UnknownType.Instance));
        var expression = new IsPatternExpression(HandBuiltModel.Node(), boxed, test, model.Type("Boolean"));
        using var witnesses = ClosingWitnesses.Enter([open]);

        Assert.Equal($"({plain})", Emit(expression));

        using var held = HeldUnions.Enter([open], [open]);

        Assert.Equal($"({entered})", Emit(expression));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAbsentOptionalOfUnknown_IsVoidToAParameterWhoseClosingCanHoldIt(bool witnessed)
    {
        const string asked = "?? ((object)default(T) is null ? null : (object)Standard.Void.Instance)";
        var boxed = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("boxed", new UnionType([UnknownType.Instance, model.Type("Void")])));
        using var witnesses = ClosingWitnesses.Enter(witnessed ? [open] : []);
        using var held = HeldUnions.Enter([open], witnessed ? [open] : []);
        var bound = new TypeTestPattern(HandBuiltModel.Node(), open, new LocalVariable("t", open));
        var unbound = new TypeTestPattern(HandBuiltModel.Node(), open, null);

        Assert.Equal(witnessed ? $"(boxed is var __e1 && __closing_T.Enter(__e1 {asked}) is T t && __closing_T.Is(t))" : $"(boxed is var __e1 && (__e1 {asked}) is T t)", test(bound));
        Assert.Equal(witnessed ? $"(boxed is var __e1 && __closing_T.Is(__e1 {asked}))" : $"(boxed is var __e1 && (__e1 {asked}) is T)", test(unbound));
        Assert.Contains($"!((__e1 is var __e2 && {(witnessed ? "__closing_T.Is" : "")}(__e2 {asked})", test(Not(unbound)));

        using var neither = HeldUnions.Enter([]);
        Assert.DoesNotContain("??", test(bound));

        string test(Pattern pattern)
        {
            return Emit(new IsPatternExpression(HandBuiltModel.Node(), boxed, pattern, model.Type("Boolean")));
        }
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, "value is object t")]
    [InlineData(true, "(value is var __e1 && (__e1 ?? (object)Standard.Void.Instance) is object t)")]
    public void AnAbsentOptional_IsNoValueOfAParameterClosedAsUnknown(bool optional, string expected)
    {
        IMistType closing = optional ? new UnionType([UnknownType.Instance, model.Type("Void")]) : UnknownType.Instance;
        var value = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", new UnionType([open, model.Type("Void")])));
        using var held = HeldUnions.Enter([open]);
        using var copy = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([open], [closing]));

        Assert.Equal(expected, Emit(new IsPatternExpression(HandBuiltModel.Node(), value,
            new TypeTestPattern(HandBuiltModel.Node(), open, new LocalVariable("t", open)), model.Type("Boolean"))));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AUnionsWitnessEntersItsPayload_OnlyWhereSomeTestBindsTheParameter()
    {
        using var witnesses = ClosingWitnesses.Enter([open]);

        Assert.DoesNotContain("(object)", BodyEmitter.Witness(Union(), new DiagnosticBag()));

        using var held = HeldUnions.Enter([open], [open]);

        Assert.EndsWith(
            "static (__v, __s) => __v is Union_Int32_String ? __v : __v is int ? (object)((Union_Int32_String)((int)__v))"
            + " : __v is string ? (object)((Union_Int32_String)((string)__v)) : __v)",
            BodyEmitter.Witness(Union(), new DiagnosticBag()));
        Assert.Equal("MistClosing<int>.Plain", BodyEmitter.Witness(model.Type("Int32"), new DiagnosticBag()));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AWitnessCopiedForItsLengths_KeepsTheWayBackIntoItsUnion()
    {
        using var witnesses = ClosingWitnesses.Enter([open], sizedParameters: [open]);
        using var held = HeldUnions.Enter([open], [open]);
        var writer = new CSharpWriter();

        ClosingWitnesses.Emit(writer);

        Assert.Contains("(Values, test, stamp, enter) { Lengths = lengths };", writer.ToString());
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void AClosingWithUnknownIsAView_WhereAnotherClosingFillsItsParameterWithAUnion(bool unknown, bool filled, bool expected)
    {
        var box = Box();
        var closing = new ConstructedType(box, [unknown ? UnknownType.Instance : model.Type("Int32")]);

        Assert.Equal(expected, HeldUnions.Views(closing, filled ? [box.TypeParametersList[0]] : []));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void AValueReadThroughAView_EntersUnknownAsTheObjectItsUnionHolds(bool views)
    {
        using var held = HeldUnions.Enter([open], views: views);
        var writer = new CSharpWriter();

        BodyEmitter.EmitEntering(ReadThroughView(UnknownType.Instance), UnknownType.Instance, writer, new DiagnosticBag());

        Assert.Equal(views ? "MistUnion.Held((object)(view.V))" : "view.V", writer.ToString());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, false, "view.V ?? 5")]
    [InlineData(true, false, "(MistUnion.Held((object)(view.V)) is var __e1 && __e1 is Standard.Void ? null : __e1) ?? 5")]
    [InlineData(false, true, "if (view.V is { } __e2)")]
    [InlineData(true, true, "if ((MistUnion.Held((object)(view.V)) is var __e3 && __e3 is Standard.Void ? null : __e3) is { } __e2)")]
    public void AnOptionalReadThroughAView_IsAbsentWhereItsUnionHoldsVoid(bool views, bool lowered, string expected)
    {
        var read = ReadThroughView(new UnionType([UnknownType.Instance, model.Type("Void")]));
        var coalesce = new CoalesceExpression(HandBuiltModel.Node(), read, HandBuiltModel.Literal(model.Type("Int32"), 5), UnknownType.Instance);
        using var held = HeldUnions.Enter([open], views: views);
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();

        if(lowered)
        {
            _ = ConditionalLowering.Emit(coalesce, valued: true, writer, new DiagnosticBag(), location: false, readOnly: false, out _, out _);
        }

        Assert.Contains(expected, lowered ? writer.ToString() : Emit(coalesce), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AValueReadThroughAView_IsTestedAsTheObjectItsUnionHolds()
    {
        var node = HandBuiltModel.Node();
        var integer = model.Type("Int32");
        var read = ReadThroughView(UnknownType.Instance);
        var choice = new SwitchExpression(node, read, [new SwitchArm(node, new CatchAllPattern(node, UnknownType.Instance, null), null, HandBuiltModel.Literal(integer, 0))], integer);
        using var held = HeldUnions.Enter([open], views: true);

        Assert.Equal("MistUnion.Held((object)(view.V)) is int j", Emit(new IsPatternExpression(node, read, TypeTest("Int32", "j"), model.Type("Boolean"))));
        Assert.StartsWith("MistUnion.Held((object)(view.V)) switch", Emit(choice), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void ATupleReadThroughAView_IsRebuiltOnlyForAPatternThatReadsItsElements(bool positional)
    {
        var pair = new TupleType([UnknownType.Instance, model.Type("Int32")]);
        Pattern pattern = positional ? Positional(pair, TypeTest("Int32", null)) : new TypeTestPattern(HandBuiltModel.Node(), new TupleType([model.Type("Int32"), model.Type("Int32")]), null);
        using var held = HeldUnions.Enter([open], views: true);

        var test = Emit(new IsPatternExpression(HandBuiltModel.Node(), ReadThroughView(pair), pattern, model.Type("Boolean")));

        Assert.Equal(positional, test.StartsWith("((dynamic)MistUnknown.Enter<dynamic, (object, int)>((object)view.V, __part0 => (MistUnion.Held((object)(__part0.Item1)), (int)__part0.Item2)))", StringComparison.Ordinal));
        Assert.Equal(!positional, test.StartsWith("view.V is", StringComparison.Ordinal));
    }

    private static TuplePattern Positional(TupleType pair, Pattern first)
    {
        return new TuplePattern(HandBuiltModel.Node(), [first, new CatchAllPattern(HandBuiltModel.Node(), pair.ElementTypes[1], null)], pair, null, null);
    }

    private static ClassType Box()
    {
        var box = HandBuiltModel.Class("Box");
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
        return box;
    }

    private static MemberAccessExpression ReadThroughView(IMistType type)
    {
        var view = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("view", new ConstructedType(Box(), [UnknownType.Instance])));
        return new MemberAccessExpression(HandBuiltModel.Node(), view, "V", type);
    }

    private static ImplicitConversionExpression ToUnknown(IMistType from)
    {
        var node = HandBuiltModel.Node();
        return new ImplicitConversionExpression(node, new LocalReferenceExpression(node, new LocalVariable("value", from)), UnknownType.Instance, []);
    }

    private UnionType Union()
    {
        return new UnionType([model.Type("Int32"), model.Type("String")]);
    }

    private static Method Generic(string name)
    {
        var method = new Method(name, HandBuiltModel.Class("Result"), [], new MemberModifiers()) { DeclaringType = HandBuiltModel.Class(name) };
        method.TypeParametersList.Add(new TypeParameter("T", 0, new Scope(null), method.DeclaringType));
        return method;
    }

    private TypeTestPattern TypeTest(string name, string? binding)
    {
        return new TypeTestPattern(HandBuiltModel.Node(), model.Type(name), binding is null ? null : new LocalVariable(binding, model.Type(name)));
    }

    private IDisposable Copy(IMistType closing)
    {
        return TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([open], [closing]));
    }

    private NegatedPattern Not(Pattern operand)
    {
        return new NegatedPattern(HandBuiltModel.Node(), open, operand);
    }

    private DisjunctionPattern Or(params Pattern[] operands)
    {
        return new DisjunctionPattern(HandBuiltModel.Node(), open, operands);
    }

    private LocalReferenceExpression Value()
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", open));
    }

    private TupleType PairType()
    {
        return new TupleType([open, model.Type("Int32")]);
    }

    private TuplePattern Pair(Pattern first)
    {
        var node = HandBuiltModel.Node();
        return new TuplePattern(node, [first, new CatchAllPattern(node, model.Type("Int32"), null)], PairType(), testedType: null, binding: null);
    }

    private string IsPair(Pattern pattern)
    {
        var pair = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("pair", PairType()));
        return Emit(new IsPatternExpression(HandBuiltModel.Node(), pair, pattern, model.Type("Boolean")));
    }

    private string Is(Pattern pattern)
    {
        return Emit(new IsPatternExpression(HandBuiltModel.Node(), Value(), pattern, model.Type("Boolean")));
    }

    private static string Emit(Expression expression)
    {
        BodyEmitter.ResetTemporaries();
        var diagnostics = new DiagnosticBag();
        var emitted = BodyEmitter.Render(expression, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return emitted;
    }

    private string Carrier()
    {
        return Carrier(Union());
    }

    private static string Carrier(UnionType union, params UnionType[] beside)
    {
        var writer = new CSharpWriter();
        using var oblivious = TypeNameEmitter.Oblivious();
        UnionCarrierEmitter.Emit(UnionCarrierNames.CarrierName(union), union, beside.Append(union).ToDictionary(UnionCarrierNames.CarrierName), writer);
        return writer.ToString();
    }
}