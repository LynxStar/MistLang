using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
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
/// What the closing witness emits (runtime-dependent-values design, <em>Identity by value: a closing as a type
/// argument</em>).
/// </summary>
[Trait("Tier", "2")]
public sealed class ClosingWitnessEmissionTests
{
    private const string Ring5 = "new MistClosing<Probe.Ring>([(int)(5)], static (__v, __s) => (__v is Probe.Ring __w1 && __w1.__Capacity == (int)__s[0]), null)";

    private readonly HandBuiltSlots slots = new();
    private readonly ClassType ring;
    private readonly TypeParameter capacity;
    private readonly ClassType tester;
    private readonly TypeParameter t;

    public ClosingWitnessEmissionTests()
    {
        ring = Ring(slots, out capacity);
        tester = Generic("Tester<>");
        t = tester.TypeParametersList[0];
        tester.MethodsList.Add(new Method("Is", slots.Refinements.Bool, [new Parameter("x", UnknownType.Instance)], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = tester,
            Scope = tester.Scope,
            Body = HandBuiltModel.Block(new ReturnStatement(TestOf(t), slots.Refinements.Bool)),
        });
    }

    [Fact]
    public void AMethodTakesTheWitnessOfAWitnessedParameterAsAHiddenLeadingParameter()
    {
        var (method, u) = Owned("Same");
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([u]);

        Assert.Equal("bool Same<U>(MistClosing<U> __closing_U, object x)", MethodEmitter.EmitSignature(method, new DiagnosticBag()));
    }

    [Fact]
    public void ATypeKeepsTheWitnessInAFieldEveryConstructorSetsAndAStaticMemberTakesIt()
    {
        tester.MethodsList.Add(new Method("Check", slots.Refinements.Bool, [new Parameter("x", UnknownType.Instance)], new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true })
        {
            DeclaringType = tester,
            Scope = tester.Scope,
            Body = HandBuiltModel.Block(new ReturnStatement(TestOf(t), slots.Refinements.Bool)),
        });
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t]);

        var lines = TypeBody(tester);

        Assert.Contains("public readonly MistClosing<T> __closing_T;", lines);
        Assert.Contains("public Tester(MistClosing<T> __closing_T)", lines);
        Assert.Contains("this.__closing_T = __closing_T;", lines);
        Assert.Contains("public static Tester<T> __CreateDefault(MistClosing<T> __closing_T)", lines);
        Assert.Contains("public static bool Check(MistClosing<T> __closing_T, object x)", lines);
    }

    [Fact]
    public void AWriterBuildsTheWitnessFromALiteralACaptureOrADependentParameterAndAPlainTypeTakesTheSharedOne()
    {
        var capture = slots.Capture(new LocalVariable("n", slots.Int));
        var k = slots.Dependent("K");
        using var routes = SlotRoutes.Enter([capacity, k]);
        using var witnesses = ClosingWitnesses.Enter([t]);
        using var kept = Kept((capture, 11, 29));

        Assert.Equal($"new Probe.Tester<Probe.Ring>({Ring5})", Emit(New(slots.Closed(tester, slots.Closed(ring, slots.Literal(5))))));
        Assert.Equal(
            "new Probe.Tester<Probe.Ring>(new MistClosing<Probe.Ring>([(int)(n)], static (__v, __s) => (__v is Probe.Ring __w1 && __w1.__Capacity >= 11 && __w1.__Capacity <= 29), null))",
            Emit(New(slots.Closed(tester, slots.Closed(ring, capture.Value)), capture)));
        Assert.Equal(
            "new Probe.Tester<Probe.Ring>(new MistClosing<Probe.Ring>([(int)(__K)], static (__v, __s) => (__v is Probe.Ring __w1 && __w1.__Capacity == (int)__s[0]), null))",
            Emit(New(slots.Closed(tester, slots.Closed(ring, k)))));
        Assert.Equal("new Probe.Tester<int>(MistClosing<int>.Plain)", Emit(New(slots.Closed(tester, slots.Int))));
    }

    [Theory]
    [InlineData(false, "Probe.Ring", "__Capacity")]
    [InlineData(true, "Probe.Cellǀ", "__N")]
    public void AWitnessOfARefinementHoldsWhatItAdmitsAndTestsItsPredicate(bool isStruct, string tested, string slot)
    {
        MemberType type = isStruct ? Cell(slots, out var size) : Ring(slots, out size);
        var range = new RefinementArgument(slots.Int, slots.Refinements.Between(slots.Int, 11L, 29L, "Range"), null);
        using var routes = SlotRoutes.Enter([size]);
        using var witnesses = ClosingWitnesses.Enter([t]);
        using var kept = Kept();

        var built = Emit(New(slots.Closed(tester, slots.Closed(type, range))));

        Assert.EndsWith($"([\"11..29\"], static (__v, __s) => (__v is {tested} __w1 && __w1.{slot} >= 11 && __w1.{slot} <= 29), null))", built, StringComparison.Ordinal);
    }

    [Fact]
    public void ACaptureThatRunsCodeIsEvaluatedOnceWhenTheWitnessIsBuilt()
    {
        var capture = Capture(slots, Count(slots));
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t]);
        using var kept = Kept((capture, 15, 15));

        var built = Emit(New(slots.Closed(tester, slots.Closed(ring, capture.Value)), capture));

        Assert.Equal(1, built.Split("p.Count").Length - 1);
        Assert.Contains("[(int)(p.Count)]", built, StringComparison.Ordinal);
        Assert.Contains("__w1.__Capacity == 15)", built, StringComparison.Ordinal);
    }

    [Fact]
    public void AWitnessComparesABoolSlotWithTheOneValueItsCaptureWasKeptAs()
    {
        var flag = Valued("Flag<>", slots.Refinements.Bool);
        var capture = slots.Capture(new LocalVariable("b", slots.Refinements.Bool));
        using var routes = SlotRoutes.Enter([flag.TypeParametersList[0]]);
        using var witnesses = ClosingWitnesses.Enter([t]);
        var created = New(slots.Closed(tester, slots.Closed(flag, capture.Value)), capture);

        using(Kept((capture, 1, 1)))
        {
            Assert.Contains("(__v is Probe.Flag __w1 && __w1.__V == true)", Emit(created), StringComparison.Ordinal);
        }

        using(Kept((capture, 0, 0)))
        {
            Assert.Contains("(__v is Probe.Flag __w1 && __w1.__V == false)", Emit(created), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AnUnboundTestAsksTheWitnessAboutTheOriginalValue()
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t]);

        Assert.Equal("(x is var __e1 && __closing_T.Is(__e1))", Emit(TestOf(t)));
        var bound = Is(slots, HandBuiltRefinements.Local(UnknownType.Instance, "x"), Tested(t, "match"));
        Assert.Equal("(x is T match && __closing_T.Is(match))", Emit(bound));
        Assert.Equal("x is T", Emit(Is(slots, HandBuiltRefinements.Local(t, "x"), Tested(t, null))));
    }

    [Theory]
    [InlineData(false, "[]", "__w2 is int")]
    [InlineData(true, "[(int)(n)]", "(__w2 is Probe.Ring __w3 && object.Equals(__w3.__Capacity, __s[0]))")]
    public void AUnionWitnessTestsEachPayloadAlternative(bool dependent, string values, string firstTest)
    {
        var capture = slots.Capture(new LocalVariable("n", slots.Int));
        var first = dependent ? slots.Closed(ring, capture.Value) : slots.Int;
        var union = new UnionType([first, slots.Refinements.Built.Type("String")]);
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t]);
        using var kept = Kept((capture, 0, 10));
        var carrier = TypeNameEmitter.Emit(union);

        Assert.Equal($"new Probe.Tester<{carrier}>(new MistClosing<{carrier}>({values}, static (__v, __s) => "
            + $"((__v is {carrier} __w1 ? __w1.Payload : __v) is var __w2 && ({firstTest} || __w2 is string)), null))",
            Emit(New(slots.Closed(tester, union), dependent ? [capture] : [])));
    }

    [Theory]
    [InlineData(false, "[]", "__w2 is int[] { Length: 5 }")]
    [InlineData(true, "[(int)(n)]", "(__w2 is int[] __w3 && __w3.Length == (int)__s[0])")]
    public void AUnionWitnessTestsTheSizedArrayLength(bool captured, string values, string lengthTest)
    {
        var capture = slots.Capture(new LocalVariable("n", slots.Int));
        var array = slots.ArrayOf(captured ? capture.Value : slots.Literal(5));
        var union = new UnionType([array, slots.Refinements.Built.Type("String")]);
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = ClosingWitnesses.Enter([t]);
        using var kept = Kept((capture, 0, 10));
        var carrier = TypeNameEmitter.Emit(union);

        Assert.Equal($"new Probe.Tester<{carrier}>(new MistClosing<{carrier}>({values}, static (__v, __s) => "
            + $"((__v is {carrier} __w1 ? __w1.Payload : __v) is var __w2 && ({lengthTest} || __w2 is string)), null))",
            Emit(New(slots.Closed(tester, union), captured ? [capture] : [])));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AUnionWitnessTestsADependentTupleElementInTheRestOfTheTuple(bool named)
    {
        var capture = slots.Capture(new LocalVariable("n", slots.Int));
        var tuple = new TupleType([.. Enumerable.Repeat(slots.Int, 7), slots.Closed(ring, capture.Value)]);
        var element = named ? (IMistType)new NamedTupleType(tuple, [null, null, null, null, null, null, null, "Tail"]) : tuple;
        var union = new UnionType([element, slots.Refinements.Built.Type("String")]);
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t]);
        using var kept = Kept((capture, 0, 10));

        var expression = Emit(New(slots.Closed(tester, union), capture));

        Assert.Contains("__w2 is System.ValueTuple<int, int, int, int, int, int, int, System.ValueTuple<Probe.Ring>> __w3", expression, StringComparison.Ordinal);
        Assert.Contains("(__w3.Rest.Item1 is Probe.Ring __w4 && object.Equals(__w4.__Capacity, __s[0]))", expression, StringComparison.Ordinal);
    }

    [Fact]
    public void AUnionWitnessAsksADependentInterfaceForExactlyOneClosingWithTheStoredValue()
    {
        var sized = HandBuiltSlots.Generic(new AbstractType("ISized<>", "Probe", new Scope(null), null, null), "N", slots.Int);
        var capture = slots.Capture(new LocalVariable("n", slots.Int));
        var union = new UnionType([slots.Closed(sized, capture.Value), slots.Refinements.Built.Type("String")]);
        using var routes = SlotRoutes.Enter([sized.TypeParametersList[0]]);
        using var witnesses = ClosingWitnesses.Enter([t]);
        using var kept = Kept((capture, 0, 10));
        var carrier = TypeNameEmitter.Emit(union);

        Assert.Equal($"new Probe.Tester<{carrier}>(new MistClosing<{carrier}>([(int)(n)], static (__v, __s) => "
            + $"((__v is {carrier} __w1 ? __w1.Payload : __v) is var __w2 && ((__w2 is Probe.ISized __w3 && __w3.__Fits(__vN => __vN == (int)__s[0]) == 1) || __w2 is string)), null))",
            Emit(New(slots.Closed(tester, union), capture)));
    }

    [Fact]
    public void ACreationOfTheParametersStorageCopiesTheWitnesssStamp()
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t]);

        Assert.Equal(
            "MistArray.Stamp(new T[2], __closing_T.Stamp())",
            Emit(new ArrayCreationExpression(HandBuiltModel.Node(), t, slots.Refinements.Literal(2L), slots.Closed(slots.Array, t, slots.Literal(2)))));
    }

    [Fact]
    public void AStaticOfAWitnessedTypeIsHeldPerWitnessAndFoundThroughTheClosingsWitness()
    {
        var counter = Generic("Counter<>");
        var k = counter.TypeParametersList[0];
        var hits = new Field("hits", slots.Int, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true }) { DeclaringType = counter };
        counter.FieldsList.Add(hits);
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([k]);
        var closing = slots.Closed(counter, slots.Closed(ring, slots.Literal(5)));
        var access = new MemberAccessExpression(
            HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), closing), "hits", slots.Int, member: new FieldResult(hits, closing, []));

        var lines = TypeBody(counter);

        Assert.Contains("public readonly MistClosing<T> __closing_T;", lines);
        Assert.Contains("private static readonly MistStatics.Table<MistClosing<T>, __Statics> __statics = new MistStatics.Table<MistClosing<T>, __Statics>(static key => new __Statics(key));", lines);
        Assert.Contains("public static __Statics __StaticsOf(MistClosing<T> __closing_T)", lines);
        Assert.Contains("return __statics.Of(__closing_T);", lines);
        Assert.Equal($"Probe.Counter<Probe.Ring>.__StaticsOf({Ring5}).hits", Emit(access));
    }

    [Fact]
    public void ABodyPassesItsWitnessOnToASecondGenericAndToATypeItCreates()
    {
        var (inner, i) = Owned("Inner");
        var (outer, o) = Owned("Outer");
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t, i, o]);

        Assert.Equal("Inner<U>(__closing_U, x)", Emit(Call(inner, [o], [HandBuiltRefinements.Local(UnknownType.Instance, "x")], [UnknownType.Instance])));
        Assert.Equal("new Probe.Tester<U>(__closing_U)", Emit(New(slots.Closed(tester, o))));
        Assert.Equal($"Outer<Probe.Ring>({Ring5}, x)", Emit(Call(outer, [slots.Closed(ring, slots.Literal(5))], [HandBuiltRefinements.Local(UnknownType.Instance, "x")], [UnknownType.Instance])));
    }

    [Fact]
    public void ATestNestingTheParameterInAMistGenericComparesThatGenericsWitnessByValue()
    {
        var pair = Generic("Pair<>");
        var a = pair.TypeParametersList[0];
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t, a]);

        Assert.Equal("(x is Probe.Pair<T> __e1 && __e1.__closing_T.Equals(__closing_T))", Emit(TestOf(slots.Closed(pair, t))));
    }

    [Fact]
    public void AStructHoldingTheParameterByValueStartsFromAStampCarryingTheWitness()
    {
        var holder = GenericStruct("Holder<>");
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t]);
        var element = slots.Closed(holder, t);

        Assert.Equal(
            "MistArray.Stamp(new Probe.Holder<T>[2], Probe.Holder<T>.__FromParts(__closing_T.Stamp(), default(Mist.Emission.CSharp.__StructInit)))",
            Emit(new ArrayCreationExpression(HandBuiltModel.Node(), element, slots.Refinements.Literal(2L), slots.Closed(slots.Array, element, slots.Literal(2)))));
    }

    [Fact]
    public void AStampThatReadsTheWitnessOfTheCallingBodyIsNotAStaticLambda()
    {
        var (inner, i) = Owned("Inner");
        var holder = GenericStruct("Holder<>");
        var cell = HandBuiltSlots.Generic(HandBuiltModel.Struct("Cell<>"), "N", slots.Int);
        holder.FieldsList.Add(new Field("cell", slots.Closed(cell, slots.Literal(4)), OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = holder });
        using var routes = SlotRoutes.Enter([capacity, cell.TypeParametersList[0]]);
        using var witnesses = ClosingWitnesses.Enter([t, i]);

        string stamped(IMistType argument)
        {
            return Emit(Call(inner, [slots.Closed(holder, argument)], [HandBuiltRefinements.Local(UnknownType.Instance, "x")], [UnknownType.Instance]));
        }

        Assert.Contains(", __s => Probe.Holder<T>.__FromParts(__closing_T.Stamp(), ", stamped(t), StringComparison.Ordinal);
        Assert.Contains(", static __s => Probe.Holder<Probe.Ring>.__CreateDefault(", stamped(slots.Closed(ring, slots.Literal(5))), StringComparison.Ordinal);
    }

    [Fact]
    public void AnOperatorReadsTheWitnessThroughTheOperandThatCarriesIt()
    {
        var less = new Operator(OperatorKind.LessThan, slots.Refinements.Bool, [new Parameter("left", slots.Closed(tester, t)), new Parameter("other", UnknownType.Instance)], new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true })
        {
            DeclaringType = tester,
            Scope = tester.Scope,
            Body = HandBuiltModel.Block(new ReturnStatement(TestOf(t, "other"), slots.Refinements.Bool)),
        };
        tester.OperatorsList.Add(less);
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t]);

        Assert.Contains(TypeBody(tester), line => line.Contains("left.__closing_T.Is(", StringComparison.Ordinal));
    }

    [Fact]
    public void AGenericNoClosingOfAValueRoutedTypeFillsKeepsItsCSharp()
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([]);

        var lines = TypeBody(tester);

        Assert.Contains("public Tester()", lines);
        Assert.Contains("return x is T;", lines);
        Assert.DoesNotContain(lines, line => line.Contains("__closing", StringComparison.Ordinal));
        Assert.Equal("new Probe.Tester<Probe.Ring>()", Emit(New(slots.Closed(tester, slots.Closed(ring, slots.Literal(5))))));
    }

    [Fact]
    public void TheRuntimeComparesTwoWitnessesByTheirValuesAndIsWrittenOnlyWhenAWitnessIs()
    {
        ClosingWitnesses.Reset();
        Assert.False(ClosingWitnesses.Used());

        using(SlotRoutes.Enter([capacity]))
        using(ClosingWitnesses.Enter([t]))
        {
            _ = TypeBody(tester);
        }

        var writer = new CSharpWriter();
        ClosingWitnesses.Emit(writer);
        var lines = writer.ToString().Split('\n').Select(line => line.Trim()).ToList();

        Assert.True(ClosingWitnesses.Used());
        Assert.Contains("public sealed class MistClosing<T> : System.IEquatable<MistClosing<T>>", lines);
        Assert.Contains("public static readonly MistClosing<T> Plain = new MistClosing<T>(System.Array.Empty<object>(), static (value, values) => value is T, null);", lines);
        Assert.Contains("return test(value, Values);", lines);
        Assert.Contains("return stamp == null ? default(T) : stamp(Values);", lines);
        Assert.Contains("if (!object.Equals(Values[i], values[i]))", lines);
        Assert.Contains("return other != null && Same(other.Values);", lines);
        Assert.Contains("hash.Add(value);", lines);
        ClosingWitnesses.Reset();
    }

    [Theory]
    [InlineData("a view", "Probe.Box<object>")]
    [InlineData("a tuple holding a view", "(Probe.Box<object>, int)")]
    [InlineData("unknown", "object")]
    [InlineData("a number", "int")]
    public void ADerivedClassHandsItsBaseTheWitnessOfTheClosingItsBaseClauseSpells(string closing, string spelled)
    {
        var view = slots.Closed(Generic("Box<>"), UnknownType.Instance);
        var derived = Deriving(closing switch
        {
            "a view" => view,
            "a tuple holding a view" => new TupleType([view, slots.Int]),
            "unknown" => UnknownType.Instance,
            _ => slots.Int,
        });
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t]);

        Assert.Equal($"H : Probe.Tester<{spelled}>", $"H{TypeBaseList.Emit(derived, "H", [], [])}");
        Assert.Contains($"public H() : base(MistClosing<{spelled}>.Plain)", TypeBody(derived));
    }

    [Theory]
    [InlineData("the derived class", "MistClosing<Probe.Box<object>>.Plain", "Probe.Tester<Probe.Box<object>>")]
    [InlineData("the closing", "MistClosing<dynamic>.Plain", "Probe.Tester<dynamic>")]
    public void AStaticTakesTheWitnessOfTheClosingItsReceiverSpellsAndReadsThatClosingsStorage(string through, string witness, string holder)
    {
        var view = slots.Closed(Generic("Box<>"), UnknownType.Instance);
        var derived = Deriving(view);
        var hits = new Field("hits", slots.Int, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true }) { DeclaringType = tester };
        tester.FieldsList.Add(hits);
        var check = new Method("Check", slots.Refinements.Bool, [], new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true }) { DeclaringType = tester, Scope = tester.Scope };
        IMistType named = through == "the closing" ? slots.Closed(tester, view) : derived;
        var receiver = new TypeReferenceExpression(HandBuiltModel.Node(), named);
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t]);

        Assert.EndsWith($".Check({witness})", Emit(Through(receiver, check, [], [], [])), StringComparison.Ordinal);
        Assert.Equal($"{holder}.__StaticsOf({witness}).hits", Emit(new MemberAccessExpression(HandBuiltModel.Node(), receiver, "hits", slots.Int, member: new FieldResult(hits, named, []))));
    }

    [Theory]
    [InlineData(false, "a class of its parameter", "unknown", "Probe.Box<object>")]
    [InlineData(false, "a class of its parameter", "a view", "Probe.Box<object>")]
    [InlineData(false, "a class of its parameter", "a function giving a view", "Probe.Box<System.Func<object>>")]
    [InlineData(false, "a class of its parameter", "an optional view", "Probe.Box<object?>")]
    [InlineData(false, "its parameter", "a view", "object")]
    [InlineData(false, "a pair of its parameter and a view", "a view", "(object, Probe.Box<object>)")]
    [InlineData(true, "a class of its parameter", "unknown", "Probe.Box<object>")]
    [InlineData(true, "its parameter", "a view", "object")]
    [InlineData(true, "a pair of its parameter and a view", "a view", "(object, object)")]
    public void AStaticReachedThroughAGenericTakesTheWitnessOfTheClosingItsBaseClauseGivesIt(bool isStruct, string clause, string argument, string spelled)
    {
        var box = Generic("Box<>");
        var view = slots.Closed(box, UnknownType.Instance);
        MemberType owner = isStruct ? GenericStruct("Base<>") : Generic("Base<>");
        ConcreteType through = isStruct ? GenericStruct("G<>") : Generic("G<>");
        var u = through.TypeParametersList[0];
        through.BaseType = slots.Closed(owner, clause switch
        {
            "its parameter" => u,
            "a class of its parameter" => slots.Closed(box, u),
            _ => new TupleType([u, view]),
        });
        var check = new Method("Check", slots.Refinements.Bool, [], new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true }) { DeclaringType = owner, Scope = owner.Scope };
        var receiver = new TypeReferenceExpression(HandBuiltModel.Node(), slots.Closed(through, argument switch
        {
            "unknown" => UnknownType.Instance,
            "a function giving a view" => new FunctionType([], view),
            "an optional view" => new UnionType([view, slots.Refinements.Built.Type("Void")]),
            _ => view,
        }));
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([owner.TypeParametersList[0]]);

        Assert.EndsWith($".Check(MistClosing<{spelled}>.Plain)", Emit(Through(receiver, check, [], [], [])), StringComparison.Ordinal);
    }

    [Fact]
    public void AnImplementedAbstractAnswersWithTheWitnessOfTheClosingItIsSpelledWith()
    {
        var sight = new AbstractType("ISight<>", "Probe", new Scope(null), null, null);
        var seen = new TypeParameter("T", 0, sight.Scope, sight);
        sight.TypeParametersList.Add(seen);
        var implementing = HandBuiltModel.Class("H");
        implementing.BaseAbstractTypes.Add(slots.Closed(sight, slots.Closed(Generic("Box<>"), UnknownType.Instance)));
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([seen]);

        Assert.Contains("MistClosing<Probe.Box<object>> Probe.ISight<Probe.Box<object>>.__closing_T => MistClosing<Probe.Box<object>>.Plain;", TypeBody(implementing));
    }

    private ClassType Deriving(IMistType closing)
    {
        var derived = HandBuiltModel.Class("H");
        derived.BaseType = slots.Closed(tester, closing);
        return derived;
    }

    private (Method Method, TypeParameter Parameter) Owned(string name)
    {
        var owner = HandBuiltModel.Class("Api");
        var u = new TypeParameter("U", 0, new Scope(null), null);
        var method = new Method(name, slots.Refinements.Bool, [new Parameter("x", UnknownType.Instance)], new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true })
        {
            DeclaringType = owner,
            Scope = owner.Scope,
        };
        method.TypeParametersList.Add(u);
        u.DeclaringMethod = method;
        owner.MethodsList.Add(method);
        return (method, u);
    }

    private IsPatternExpression TestOf(IMistType type, string scrutinee = "x")
    {
        return Is(slots, HandBuiltRefinements.Local(UnknownType.Instance, scrutinee), Tested(type, null));
    }

    private static NewExpression New(IMistType type, params SlotCapture[] captures)
    {
        return new NewExpression(HandBuiltModel.Node(), type, [], null, [], null) { Captures = captures };
    }

    private List<string> TypeBody(MemberType type)
    {
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();
        TypeEmitter.EmitTypeBody(type, ConstraintClosureMap.Build(slots.Refinements.Built.Model, diagnostics), slots.Refinements.Built.Model.VariadicUses, writer, diagnostics);
        Assert.False(diagnostics.HasErrors, string.Join("\n", diagnostics.ToImmutableArray().Select(diagnostic => diagnostic.Message)));
        return [.. writer.ToString().Split('\n').Select(line => line.Trim())];
    }
}