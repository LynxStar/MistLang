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
/// A witnessed type built where C# would build it without its witness (runtime-dependent-values design, <em>Identity by
/// value: a closing as a type argument</em>), over hand-built declarations: an instance initializer that reads the
/// witness runs in the constructor after the witness is set, a <c>new()</c> parameter filled with a witnessed type
/// builds through a factory that supplies the witness once, built where the type is written, and declares no C#
/// constructor constraint, a static holder over such a parameter takes the factory from where it is found, and so does a static constructor that
/// builds one, and a capture only the factory reads, kept for a later reader, is assigned before the factory reads it.
/// </summary>
[Trait("Tier", "2")]
public sealed class ClosingWitnessConstructionTests
{
    private const string Ring5 = "new MistClosing<Probe.Ring>([(int)(5)], static (__v, __s) => (__v is Probe.Ring __w1 && __w1.__Capacity == (int)__s[0]), null)";

    private readonly HandBuiltSlots slots = new();
    private readonly ClassType ring;
    private readonly TypeParameter capacity;
    private readonly ClassType tester;
    private readonly TypeParameter t;
    private readonly ClassType creator;
    private readonly TypeParameter c;

    public ClosingWitnessConstructionTests()
    {
        ring = Ring(slots, out capacity);
        tester = Generic("Tester<>");
        t = tester.TypeParametersList[0];
        creator = Generic("Creator<>");
        c = creator.TypeParametersList[0];
        c.ConstraintsList.Add(new ConstructorConstraint([]));
        creator.MethodsList.Add(new Method("Create", c, [], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = creator,
            Scope = creator.Scope,
            Body = HandBuiltModel.Block(new ReturnStatement(New(c), c)),
        });
    }

    [Fact]
    public void AnInstanceInitializerOfAWitnessedTypeRunsInTheConstructorAfterTheWitnessIsSet()
    {
        var wrap = Generic("Wrap<>");
        var w = wrap.TypeParametersList[0];
        var inner = slots.Closed(tester, w);
        wrap.FieldsList.Add(new Field("inner", inner, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = wrap,
            Initializer = New(inner),
        });
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t, w]);

        var lines = TypeBody(wrap);

        Assert.Contains("public Probe.Tester<T> inner;", lines);
        Assert.DoesNotContain(lines, line => line.StartsWith("public Probe.Tester<T> inner =", StringComparison.Ordinal));
        var set = lines.IndexOf("this.__closing_T = __closing_T;");
        var initialized = lines.IndexOf("this.inner = new Probe.Tester<T>(__closing_T);");
        Assert.True(set >= 0 && initialized > set, string.Join("\n", lines));
    }

    [Fact]
    public void ANewConstrainedParameterAWitnessedTypeFillsDeclaresNoCSharpConstraintAndBuildsOnlyThroughItsFactory()
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t], [c]);

        var lines = TypeBody(creator);

        Assert.DoesNotContain(lines, line => line.StartsWith("where T", StringComparison.Ordinal));
        Assert.Contains("return __construct_T_0();", lines);
        Assert.Contains(lines, line => line.Contains("() => throw new System.InvalidOperationException(\"T is built only with its closing witness\")", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.Contains("new T()", StringComparison.Ordinal));
    }

    [Fact]
    public void ATypeWitnessedOnlyForLengthsKeepsAConstructorClrCodeCanCallAndOneWitnessedForAValueDoesNot()
    {
        const string unwitnessed = "public Tester() : this(MistClosing<T>.Plain)";
        using var routes = SlotRoutes.Enter([]);

        using(ClosingWitnesses.Enter([t], sizedParameters: [t], plainParameters: [t]))
        {
            var lines = TypeBody(tester);

            Assert.Equal("[System.Runtime.CompilerServices.OverloadResolutionPriority(-1)]", lines[lines.IndexOf(unwitnessed) - 1]);
            Assert.Contains("internal Tester(MistClosing<T> __closing_T)", lines);
        }

        using(ClosingWitnesses.Enter([t], sizedParameters: [t]))
        {
            var lines = TypeBody(tester);

            Assert.DoesNotContain(unwitnessed, lines);
            Assert.Contains("public Tester(MistClosing<T> __closing_T)", lines);
        }
    }

    [Theory]
    [InlineData(Accessibility.Public, "public", "internal")]
    [InlineData(Accessibility.Protected, "protected", "private protected")]
    [InlineData(Accessibility.Private, "private", "private")]
    public void ADeclaredConstructorKeepsItsParametersAccessAndAttributesWithoutTheWitness(Accessibility accessibility, string declared, string hidden)
    {
        var constructor = new Constructor("Tester", tester, [new Parameter("size", slots.Int, new ParameterModifier())], new MemberModifiers { Accessibility = accessibility })
        {
            DeclaringType = tester,
            Scope = tester.Scope,
            Body = HandBuiltModel.Block(),
        };
        constructor.DeclaredAttributesList.Add(new DeclaredAttribute(HandBuiltModel.Node(), new ClassType("JsonConstructorAttribute", "Probe", null, null, null), [], []));
        constructor.DeclaredAttributesList.Add(new DeclaredAttribute(HandBuiltModel.Node(), new ClassType("ObsoleteAttribute", "System", null, null, null), [], []));
        tester.ConstructorsList.Add(constructor);
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = ClosingWitnesses.Enter([t], sizedParameters: [t], plainParameters: [t]);

        var lines = TypeBody(tester);
        var twin = lines.IndexOf($"{declared} Tester(int size) : this(MistClosing<T>.Plain, size)");
        var witnessed = lines.IndexOf($"{hidden} Tester(MistClosing<T> __closing_T, int size)");

        Assert.True(twin >= 3 && witnessed > twin, string.Join("\n", lines));
        Assert.Equal(["[JsonConstructorAttribute]", "[ObsoleteAttribute]"], lines[(twin - 3)..(twin - 1)]);
        Assert.Equal("[ObsoleteAttribute]", lines[witnessed - 1]);
        Assert.Single(lines, "[JsonConstructorAttribute]");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStructsClosureReadsACopyOfTheWitnessItTakesOnlyForLengths(bool methodGroup)
    {
        var structure = MakerStruct();
        var parameter = structure.TypeParametersList[0];
        var number = new Method("Number", slots.Int, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = structure,
            Scope = structure.Scope,
            Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(slots.Int, 17L), slots.Int)),
        };
        structure.MethodsList.Add(number);
        var node = HandBuiltModel.Node();
        Expression read = methodGroup
            ? new FunctionReferenceExpression(node, null, number, new FunctionType([], slots.Int))
            : new LambdaExpression(node, [], Call(number, [], [], []), null, isStatic: false, new FunctionType([], slots.Int));
        AddFactoryGetter(structure, read);
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = ClosingWitnesses.Enter([parameter], sizedParameters: [parameter], plainParameters: [parameter]);

        var lines = TypeBody(structure);
        var copy = lines.IndexOf("var __closing_Tǀcaptured = this.__closing_T;");

        Assert.True(copy >= 0, string.Join("\n", lines));
        Assert.Contains(lines[copy..], line => line.Contains("Number(__closing_Tǀcaptured", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStructAbsorbingAStaticOfAStructSplitByLengthDeclaresAndCallsItAtTheClosingItAbsorbs(bool closure)
    {
        var structure = MakerStruct();
        var parameter = structure.TypeParametersList[0];
        parameter.ConstraintsList.Clear();
        var number = new Method("Number", slots.Int, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = structure,
            Scope = structure.Scope,
            Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(slots.Int, 17L), slots.Int)),
        };
        structure.MethodsList.Add(number);
        var call = Call(number, [], [], []);
        AddFactoryGetter(structure, closure ? new LambdaExpression(HandBuiltModel.Node(), [], call, null, isStatic: false, new FunctionType([], slots.Int)) : call);
        var absorbing = HandBuiltModel.Struct("Lone");
        absorbing.BaseType = slots.Closed(structure, slots.Int);
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = ClosingWitnesses.Enter([parameter], sizedParameters: [parameter], plainParameters: [parameter]);

        var lines = TypeBody(absorbing);

        Assert.Contains("internal readonly MistClosing<int> __closing_T => MistClosing<int>.Plain;", lines);
        Assert.True(lines.Exists(line => line.EndsWith("static int Number(MistClosing<int> __closing_T)", StringComparison.Ordinal)), string.Join("\n", lines));
        Assert.Contains(lines, line => line.Contains(closure ? "Number(__closing_Tǀcaptured)" : "Number(__closing_T)", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.Contains("MistClosing<T>", StringComparison.Ordinal));
    }

    [Fact]
    public void AConversionToAStructSplitByLengthBuildsItsWitnessFromTheConvertedValue()
    {
        var ancestor = Unconstrained(HandBuiltModel.Struct("Box<>"));
        var derived = Unconstrained(HandBuiltModel.Struct("Wide<>"));
        var parameters = new[] { ancestor.TypeParametersList[0], derived.TypeParametersList[0] };
        derived.BaseType = slots.Closed(ancestor, slots.Closed(slots.Array, parameters[1], slots.Literal(2)));
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = ClosingWitnesses.Enter(parameters, sizedParameters: parameters, plainParameters: parameters);

        var conversion = Assert.Single(TypeBody(derived), line => line.StartsWith("return Probe.Box<T[]>.__FromParts(", StringComparison.Ordinal));

        Assert.Contains("[..value.__closing_T.Lengths, (int)(2)]", conversion, StringComparison.Ordinal);
        Assert.DoesNotContain("..__closing_T", conversion, StringComparison.Ordinal);
    }

    [Fact]
    public void AnObjectMadeWithoutAConstructorReadsTheSharedWitnessAndNoSerializerFindsIt()
    {
        using var routes = SlotRoutes.Enter([]);

        using(ClosingWitnesses.Enter([t], sizedParameters: [t], plainParameters: [t]))
        {
            var lines = TypeBody(tester);
            var stored = lines.IndexOf("private readonly MistClosing<T> __closing_Tǀ;");

            Assert.True(stored > 0, string.Join("\n", lines));
            Assert.Equal("[System.NonSerialized]", lines[stored - 1]);
            Assert.Contains("internal MistClosing<T> __closing_T => __closing_Tǀ ?? MistClosing<T>.Plain;", lines);
            Assert.Contains("this.__closing_Tǀ = MistClosing<T>.Plain.Equals(__closing_T) ? null : __closing_T;", lines);
        }

        using(ClosingWitnesses.Enter([t], sizedParameters: [t]))
        {
            Assert.Contains("public readonly MistClosing<T> __closing_T;", TypeBody(tester));
        }
    }

    [Fact]
    public void AParameterFactoredOnlyForLengthsIsBuiltThroughItsOwnConstructorWhereNoFactoryIsPassed()
    {
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = ClosingWitnesses.Enter([t], [c], [t], [t], [c]);

        Assert.Contains(TypeBody(creator), line => line.Contains("() => (T)System.Activator.CreateInstance(typeof(T), [])!", StringComparison.Ordinal));
    }

    [Fact]
    public void AnUnfactoredNewConstrainedParameterKeepsItsCSharpConstraint()
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t]);

        var lines = TypeBody(creator);

        Assert.Contains("where T : new()", lines);
        Assert.Contains(lines, line => line.Contains("() => new T()", StringComparison.Ordinal));
    }

    [Fact]
    public void TheFactoryForAWitnessedTypeBuildsTheWitnessOnceWhereTheTypeIsWritten()
    {
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t], [c]);

        Assert.Equal(
            $"new Probe.Creator<Probe.Tester<Probe.Ring>>((({Ring5}) switch {{ var __closing0_0 => () => new Probe.Tester<Probe.Ring>(__closing0_0) }}))",
            Emit(New(slots.Closed(creator, slots.Closed(tester, slots.Closed(ring, slots.Literal(5)))))));
        Assert.Equal(
            "new Probe.Creator<Probe.Tester<int>>(() => new Probe.Tester<int>(MistClosing<int>.Plain))",
            Emit(New(slots.Closed(creator, slots.Closed(tester, slots.Int)))));
    }

    [Fact]
    public void ACaptureTheFactorysWitnessReadsIsEvaluatedOnceAndNotAgainAsADiscardedRead()
    {
        var capture = Capture(slots, Count(slots));
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t], [c]);
        using var kept = Kept((capture, 11, 29));

        var built = Emit(New(slots.Closed(creator, slots.Closed(tester, slots.Closed(ring, capture.Value))), capture));

        Assert.Equal(1, built.Split("p.Count").Length - 1);
        Assert.Contains("switch { var __closing0_0 => () => new Probe.Tester<Probe.Ring>(__closing0_0) }", built, StringComparison.Ordinal);
    }

    [Fact]
    public void AStaticHolderOverAFactoredParameterTakesTheFactoryFromWhereItIsFound()
    {
        var kept = Generic("Kept<>");
        var k = kept.TypeParametersList[0];
        k.ConstraintsList.Add(new ConstructorConstraint([]));
        var made = new Field("made", k, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true })
        {
            DeclaringType = kept,
            Initializer = New(k),
        };
        kept.FieldsList.Add(made);
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t, k], [k]);
        var closing = slots.Closed(kept, slots.Closed(tester, slots.Closed(ring, slots.Literal(5))));
        var access = new MemberAccessExpression(
            HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), closing), "made", k, member: new FieldResult(made, closing, []));

        var lines = TypeBody(kept);

        Assert.Contains("private readonly System.Func<T> __construct_T_0;", lines);
        Assert.Contains("this.made = __construct_T_0();", lines);
        Assert.Contains("public static __Statics __StaticsOf(MistClosing<T> __closing_T, System.Func<T> __construct_T_0)", lines);
        Assert.Contains("return __statics.Of(__closing_T, key => new __Statics(key, __construct_T_0));", lines);
        Assert.StartsWith("Probe.Kept<Probe.Tester<Probe.Ring>>.__StaticsOf(new MistClosing<Probe.Tester<Probe.Ring>>(", Emit(access), StringComparison.Ordinal);
        Assert.Contains($"(({Ring5}) switch {{ var __closing0_0 => () => new Probe.Tester<Probe.Ring>(__closing0_0) }})).made", Emit(access), StringComparison.Ordinal);
    }

    [Fact]
    public void AStaticConstructorBuildingAFactoredParameterRunsOncePerClosingInTheHolderThroughItsFactory()
    {
        var made = Generic("Made<>");
        var m = made.TypeParametersList[0];
        m.ConstraintsList.Add(new ConstructorConstraint([]));
        made.ConstructorsList.Add(new Constructor("Made", made, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = made,
            Body = HandBuiltModel.Block(new LocalDeclarationStatement(new LocalVariable("fresh", m), New(m))),
        });
        using var routes = SlotRoutes.Enter([capacity]);
        var closings = new List<(IHasTypeParameters Definition, IReadOnlyList<IMistType> Arguments)>
        {
            (tester, [slots.Closed(ring, slots.Literal(5))]), (made, [slots.Closed(tester, slots.Closed(ring, slots.Literal(5)))]),
        };
        var found = ClosingWitnesses.Decide(SlotSensitivity.Discover([], [made], closings), closings, []);
        using var witnesses = ClosingWitnesses.Enter(found.Append(t), ClosingWitnesses.Factored(closings, [], found.Append(t).ToHashSet()));

        var lines = TypeBody(made);

        Assert.DoesNotContain(lines, line => line.StartsWith("static Made(", StringComparison.Ordinal));
        Assert.Contains("this.__construct_T_0 = __construct_T_0;", lines);
        Assert.Contains("T fresh = __construct_T_0();", lines);
        Assert.Contains("public static __Statics __StaticsOf(MistClosing<T> __closing_T, System.Func<T> __construct_T_0)", lines);
    }

    [Fact]
    public void AKeptCaptureOnlyTheFactoryReadsIsAssignedAheadOfItsOwnerAndReadAfter()
    {
        var capture = slots.Capture(new LocalVariable("n", slots.Int));
        var product = slots.Closed(creator, slots.Closed(tester, slots.Closed(ring, capture.Value)));
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([t], [c]);
        using var kept = Kept((capture, 11, 29));

        var lines = Statements(
            new LocalDeclarationStatement(new LocalVariable("made", product), New(product, capture)),
            new LocalDeclarationStatement(new LocalVariable("again", slots.Closed(ring, capture.Value)), New(slots.Closed(ring, capture.Value))));

        Assert.Equal("int __c1;", lines[0]);
        Assert.Equal("__c1 = n;", lines[1]);
        Assert.Contains("new MistClosing<Probe.Ring>([(int)(__c1)]", lines[2], StringComparison.Ordinal);
        Assert.Equal("Probe.Ring again = new Probe.Ring(__c1);", lines[3]);
    }

    [Fact]
    public void TheTypeParameterStoresAFactoryThatBindsTheLiteralSlot()
    {
        using var routes = SlotRoutes.Enter([capacity]);
        var product = slots.Closed(ring, slots.Literal(5));
        var found = ClosingWitnesses.Factored([(creator, [product])], [], new HashSet<TypeParameter>());
        using var witnesses = ClosingWitnesses.Enter([], found);

        var lines = TypeBody(creator);

        Assert.Contains("private readonly System.Func<T> __construct_T_0;", lines);
        Assert.Contains("this.__construct_T_0 = __construct_T_0;", lines);
        Assert.Contains("return __construct_T_0();", lines);
        Assert.DoesNotContain("where T : new()", lines);
        Assert.Equal("new Probe.Creator<Probe.Ring>((((int)(5)) switch { var __slot0_0 => () => new Probe.Ring(__slot0_0) }))",
            Emit(New(slots.Closed(creator, product))));
    }

    [Theory]
    [InlineData(false, "__construct_T_0()")]
    [InlineData(true, "__construct_T_1(7)")]
    public void AStaticLambdaCapturesTheSelectedConstructorFactory(bool withArgument, string call)
    {
        var creation = ConstrainedCreation(withArgument);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], creation, null, isStatic: true, new FunctionType([], c));
        using var witnesses = ClosingWitnesses.Enter([], [c]);

        Assert.Equal($"() => {call}", Emit(lambda));
    }

    [Theory]
    [InlineData(false, "__construct_T_0()")]
    [InlineData(true, "__construct_T_1(7)")]
    public void AStaticLocalFunctionCapturesTheSelectedConstructorFactory(bool withArgument, string call)
    {
        var function = LocalFactory(ConstrainedCreation(withArgument));
        using var witnesses = ClosingWitnesses.Enter([], [c]);

        var lines = Statements(new LocalFunctionStatement(function, []));

        Assert.Contains("T Construct()", lines);
        Assert.Contains($"return {call};", lines);
    }

    [Fact]
    public void AStaticLambdaCanCallALocalFunctionThatCapturesTheFactory()
    {
        var function = LocalFactory(New(c));
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], Call(function, [], [], []), null, isStatic: true, new FunctionType([], c));
        using var witnesses = ClosingWitnesses.Enter([], [c]);

        var lines = Statements(new LocalFunctionStatement(function, []),
            new LocalDeclarationStatement(new LocalVariable("make", lambda.Type), lambda));

        Assert.Contains("T Construct()", lines);
        Assert.Contains("System.Func<T> make = () => Construct();", lines);
    }

    [Fact]
    public void AStaticLambdaCanForwardTheConstructorFactory()
    {
        var p = new TypeParameter("P", 0, creator.Scope, null);
        p.ConstraintsList.Add(new ConstructorConstraint([]));
        var method = Inferring("Inner", slots.Int, p);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], Call(method, [c], [], []), null, isStatic: true, new FunctionType([], slots.Int));
        using var witnesses = ClosingWitnesses.Enter([], [c, p]);

        var emitted = Emit(lambda);

        Assert.StartsWith("() => ", emitted, StringComparison.Ordinal);
        Assert.Contains("Inner<T>(__construct_T_0)", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AStaticLambdaCapturesTheFactoryForwardedToAnOwnerMethod(bool isStruct, bool methodGroup)
    {
        var owner = isStruct ? MakerStruct() : (ConcreteType)creator;
        var product = owner.TypeParametersList[0];
        var number = new Method("Number", slots.Int, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = owner,
            Scope = owner.Scope,
            Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(slots.Int, 17L), slots.Int)),
        };
        owner.MethodsList.Add(number);
        var node = HandBuiltModel.Node();
        Expression use = methodGroup
            ? new FunctionReferenceExpression(node, null, number, new FunctionType([], slots.Int))
            : Call(number, [], [], []);
        var lambda = new LambdaExpression(node, [], use, null, isStatic: true, new FunctionType([], use.Type));
        AddFactoryGetter(owner, lambda);
        using var witnesses = ClosingWitnesses.Enter([], [product]);

        var lines = TypeBody(owner);
        var factory = isStruct ? "ǀ__construct_T_0" : "__construct_T_0";
        var call = methodGroup ? $"Probe.Maker<T>.Number({factory})" : $"Number({factory})";
        var forwarded = lines.FindIndex(line => line.Contains(call, StringComparison.Ordinal));

        Assert.True(forwarded >= 0, string.Join("\n", lines));
        Assert.Contains("() => ", lines[forwarded], StringComparison.Ordinal);
        Assert.DoesNotContain("static () => ", lines[forwarded], StringComparison.Ordinal);
        if(isStruct)
        {
            var copy = lines.IndexOf("var ǀ__construct_T_0 = this.__construct_T_0;");
            Assert.True(copy >= 0 && copy < forwarded, string.Join("\n", lines));
        }
    }

    [Fact]
    public void AStructsStaticLambdaForwardsItsFactoryWhenDefaultingAnotherType()
    {
        var structure = MakerStruct();
        var product = structure.TypeParametersList[0];
        var type = slots.Closed(creator, product);
        var node = HandBuiltModel.Node();
        var lambda = new LambdaExpression(node, [], new DefaultExpression(node, type), null, isStatic: true, new FunctionType([], type));
        AddFactoryGetter(structure, lambda);
        using var witnesses = ClosingWitnesses.Enter([], [product, c]);

        var lines = TypeBody(structure);
        var copy = lines.IndexOf("var ǀ__construct_T_0 = this.__construct_T_0;");
        var use = lines.IndexOf("return () => Probe.Creator<T>.__CreateDefault(ǀ__construct_T_0);");
        Assert.True(copy >= 0 && copy < use, string.Join("\n", lines));
    }

    [Fact]
    public void AStructsStaticLambdaCapturesTheFactoryThroughRepeatedGenericClosings()
    {
        var owner = MakerStruct();
        var parameter = owner.TypeParametersList[0];
        var type = slots.Closed(creator, slots.Closed(creator, slots.Closed(creator, parameter)));
        var node = HandBuiltModel.Node();
        var lambda = new LambdaExpression(node, [], new DefaultExpression(node, type), null, isStatic: true, new FunctionType([], type));
        AddFactoryGetter(owner, lambda);
        using var witnesses = ClosingWitnesses.Enter([], [parameter, c]);

        var lines = TypeBody(owner);
        var copy = lines.IndexOf("var ǀ__construct_T_0 = this.__construct_T_0;");
        var use = lines.FindIndex(line => line.Contains("(ǀ__construct_T_0)) switch", StringComparison.Ordinal));
        Assert.True(copy >= 0 && copy < use, string.Join("\n", lines));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnArrayStampTakesTheSameFactoryAsAnExplicitDefault(bool factored)
    {
        var box = MakerStruct();
        var element = slots.Closed(box, c);
        var allocation = ArrayOf(element);
        using var witnesses = ClosingWitnesses.Enter([], factored ? [c, box.TypeParametersList[0]] : []);

        var stamp = Emit(new DefaultExpression(allocation.Node, element));

        Assert.Equal(factored ? $"MistArray.Stamp(new Probe.Maker<T>[2], {stamp})" : "new Probe.Maker<T>[2]", Emit(allocation));
        Assert.Equal("Probe.Maker<T>.__CreateDefault(__construct_T_0)", stamp);
    }

    [Fact]
    public void AStructsStaticLambdaCapturesTheFactoryForAnArrayStamp()
    {
        var owner = MakerStruct();
        var parameter = owner.TypeParametersList[0];
        var box = MakerStruct("Box<>");
        var allocation = ArrayOf(slots.Closed(box, parameter));
        var lambda = new LambdaExpression(allocation.Node, [], allocation, null, isStatic: true, new FunctionType([], allocation.Type));
        AddFactoryGetter(owner, lambda);
        using var witnesses = ClosingWitnesses.Enter([], [parameter, box.TypeParametersList[0]]);

        var lines = TypeBody(owner);
        var copy = lines.IndexOf("var ǀ__construct_T_0 = this.__construct_T_0;");
        var use = lines.IndexOf("return () => MistArray.Stamp(new Probe.Box<T>[2], Probe.Box<T>.__CreateDefault(ǀ__construct_T_0));");
        Assert.True(copy >= 0 && copy < use, string.Join("\n", lines));
    }

    [Fact]
    public void ADefaultFieldInitializerRunsAfterItsFactoryIsAssigned()
    {
        var box = MakerStruct("Box<>");
        var type = slots.Closed(box, c);
        creator.FieldsList.Add(new Field("Product", type, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = creator,
            Initializer = new DefaultExpression(HandBuiltModel.Node(), type),
        });
        using var witnesses = ClosingWitnesses.Enter([], [c, box.TypeParametersList[0]]);

        var lines = TypeBody(creator);
        Assert.Contains("public Probe.Box<T> Product;", lines);
        var assigned = lines.IndexOf("this.__construct_T_0 = __construct_T_0;");
        var initialized = lines.IndexOf("this.Product = Probe.Box<T>.__CreateDefault(__construct_T_0);");
        Assert.True(assigned >= 0 && assigned < initialized, string.Join("\n", lines));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStructsNestedCallableCapturesTheFactoryWithoutCapturingItsReceiver(bool fromProperty)
    {
        var structure = MakerStruct();
        var product = structure.TypeParametersList[0];
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], New(product), null, isStatic: true, new FunctionType([], product));
        var modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        if(fromProperty)
        {
            AddFactoryGetter(structure, lambda);
        }
        else
        {
            structure.MethodsList.Add(new Method("Factory", lambda.Type, [new Parameter("__construct_T_0", slots.Int)], modifiers)
            {
                DeclaringType = structure,
                Scope = structure.Scope,
                Body = HandBuiltModel.Block(new ReturnStatement(lambda, lambda.Type)),
            });
        }

        using var witnesses = ClosingWitnesses.Enter([], [product]);

        var lines = TypeBody(structure);

        var copy = lines.IndexOf("var ǀ__construct_T_0 = this.__construct_T_0;");
        Assert.True(copy >= 0 && lines.IndexOf("return () => ǀ__construct_T_0();") > copy, string.Join("\n", lines));
    }

    [Theory]
    [InlineData(false, "p.Count")]
    [InlineData(true, "__Capacity")]
    public void TheMethodFactoryBindsTheSlotBeforeTakingItsConstructorArgument(bool dependent, string read)
    {
        var capture = Capture(slots, Count(slots));
        var p = new TypeParameter("P", 0, creator.Scope, null);
        p.ConstraintsList.Add(new ConstructorConstraint([slots.Int]));
        var method = Inferring("Make", p, p, new Parameter("arg", slots.Int));
        var product = slots.Closed(ring, dependent ? capacity : capture.Value);
        var constructor = new Constructor("Ring", ring, [new Parameter("arg", slots.Int)], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = ring,
        };
        ring.ConstructorsList.Add(constructor);
        using var routes = SlotRoutes.Enter([capacity]);
        var found = ClosingWitnesses.Factored([(method, [product])], [], new HashSet<TypeParameter>());
        using var witnesses = ClosingWitnesses.Enter([], found);
        using var kept = Kept((capture, 11, 29));

        var tag = HandBuiltModel.Literal(slots.Int, 7L);
        var emitted = Emit(Call(method, [product], [tag], [slots.Int], dependent ? [] : [capture]));

        Assert.Empty(ConstraintEmitter.Parts(p, liftSlots: false));
        Assert.Equal("__construct_P_0(7)", Emit(new NewExpression(HandBuiltModel.Node(), p, [tag], null, [], [slots.Int])));
        Assert.Contains($"((int)({read})) switch {{ var __slot0_0 => (__arg0_0) => new Probe.Ring(__slot0_0, __arg0_0) }}", emitted, StringComparison.Ordinal);
        Assert.Equal(1, emitted.Split(read, StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public void TheForwardedParameterPassesTheFactoryForTheSameSignature()
    {
        var p = new TypeParameter("P", 0, creator.Scope, null);
        p.ConstraintsList.Add(new ConstructorConstraint([slots.Int]));
        var method = Inferring("Make", p, p, new Parameter("arg", slots.Int));
        c.ConstraintsList.Add(new ConstructorConstraint([slots.Int]));
        var product = slots.Closed(ring, slots.Literal(5));
        using var routes = SlotRoutes.Enter([capacity]);
        var found = ClosingWitnesses.Factored([(method, [c]), (creator, [product])], [], new HashSet<TypeParameter>());
        using var witnesses = ClosingWitnesses.Enter([], found);

        Assert.Empty(ConstraintEmitter.Parts(p, liftSlots: false));
        Assert.Equal(["__construct_T_1"], ConstructorWitnesses.Arguments([p], [c]));
    }

    [Fact]
    public void AFactoryBindsNestedFactoriesBeforeConstructingTheirOwner()
    {
        var capture = Capture(slots, Count(slots));
        var product = slots.Closed(ring, capture.Value);
        var holder = slots.Closed(creator, product);
        var outer = Generic("Outer<>");
        var o = outer.TypeParametersList[0];
        o.ConstraintsList.Add(new ConstructorConstraint([]));
        using var routes = SlotRoutes.Enter([capacity]);
        var found = ClosingWitnesses.Factored([(outer, [holder]), (creator, [product])], [], new HashSet<TypeParameter>());
        using var witnesses = ClosingWitnesses.Enter([], found);
        using var kept = Kept((capture, 11, 29));

        var emitted = Emit(New(slots.Closed(outer, holder), capture));

        Assert.Contains(o, found);
        Assert.Contains("((int)(p.Count)) switch { var __slot1_0 => () => new Probe.Ring(__slot1_0) }", emitted, StringComparison.Ordinal);
        Assert.Contains("switch { var __factory1_0 => () => new Probe.Creator<Probe.Ring>(__factory1_0) }", emitted, StringComparison.Ordinal);
        Assert.Equal(1, emitted.Split("p.Count", StringSplitOptions.None).Length - 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFactoryPassesTheSelectedConstructorMarkerBeforeTheNestedFactory(bool sizedArray)
    {
        var capture = Capture(slots, Count(slots));
        var ringClosing = slots.Closed(ring, capture.Value);
        var holder = slots.Closed(creator, ringClosing);
        var selectedType = sizedArray ? slots.ArrayOf(slots.Literal(3)) : slots.Closed(ring, slots.Literal(3));
        var otherType = sizedArray ? slots.ArrayOf(slots.Literal(4)) : slots.Closed(ring, slots.Literal(4));
        var modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        var other = new Constructor("Creator", creator, [new Parameter("value", otherType)], modifiers)
        {
            DeclaringType = creator,
            DeclarationNode = HandBuiltModel.Node(),
        };
        var selected = new Constructor("Creator", creator, [new Parameter("value", selectedType)], modifiers)
        {
            DeclaringType = creator,
            DeclarationNode = HandBuiltModel.Node(),
        };
        creator.ConstructorsList.AddRange([other, selected]);
        var outer = Generic("Outer<>");
        var o = outer.TypeParametersList[0];
        o.ConstraintsList.Add(new ConstructorConstraint([selectedType]));
        using var routes = SlotRoutes.Enter([capacity]);
        using var names = OverloadNames.Enter([], [creator]);
        using var witnesses = ClosingWitnesses.Enter([], [c, o]);
        using var kept = Kept((capture, 11, 29));
        var marker = Assert.IsType<string>(OverloadNames.Marker(selected));
        Assert.NotEqual(marker, OverloadNames.Marker(other));

        var factory = Assert.Single(ConstructorWitnesses.Arguments([o], [holder]));

        Assert.Contains("((int)(p.Count)) switch { var __slot1_0 => () => new Probe.Ring(__slot1_0) }", factory, StringComparison.Ordinal);
        Assert.Contains($"switch {{ var __factory1_0 => (__arg0_0) => new Probe.Creator<Probe.Ring>(default({marker}), __factory1_0, __arg0_0) }}", factory, StringComparison.Ordinal);
    }

    [Fact]
    public void AFactoryReadsAnInferredSlotAfterTheArgumentThatCapturesIt()
    {
        var capture = Capture(slots, Count(slots));
        var product = slots.Closed(ring, capture.Value);
        var p = new TypeParameter("P", 0, creator.Scope, null);
        p.ConstraintsList.Add(new ConstructorConstraint([]));
        var copy = Inferring("Copy", p, p, new Parameter("source", p));
        var allocation = New(product, capture);
        var call = Call(copy, [product], [allocation], [product]);
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter([], [p]);
        using var kept = Kept((capture, 11, 29));

        var lines = Statements(new LocalDeclarationStatement(new LocalVariable("made", product), call));

        Assert.Equal("int __c1;", lines[0]);
        var emitted = string.Join("\n", lines);
        var evaluated = emitted.IndexOf("__c1 = p.Count", StringComparison.Ordinal);
        var supplied = emitted.IndexOf("((int)(__c1)) switch", StringComparison.Ordinal);
        Assert.True(evaluated >= 0 && supplied > evaluated, emitted);
        Assert.Equal(1, emitted.Split("p.Count", StringSplitOptions.None).Length - 1);
    }

    private static NewExpression New(IMistType type, params SlotCapture[] captures)
    {
        return new NewExpression(HandBuiltModel.Node(), type, [], null, [], null) { Captures = captures };
    }

    private static StructType Unconstrained(StructType structure)
    {
        structure.TypeParametersList.Add(new TypeParameter("T", 0, structure.Scope, structure));
        return structure;
    }

    private static StructType MakerStruct(string name = "Maker<>")
    {
        var structure = HandBuiltModel.Struct(name);
        var product = new TypeParameter("T", 0, structure.Scope, structure);
        product.ConstraintsList.Add(new ConstructorConstraint([]));
        structure.TypeParametersList.Add(product);
        return structure;
    }

    private ArrayCreationExpression ArrayOf(IMistType element)
    {
        return new ArrayCreationExpression(HandBuiltModel.Node(), element, HandBuiltModel.Literal(slots.Int, 2L),
            slots.Closed(slots.Array, element, slots.Literal(2)));
    }

    private static void AddFactoryGetter(ConcreteType owner, Expression lambda)
    {
        owner.PropertiesList.Add(new Property("Factory", lambda.Type, new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { ExpressionBody = lambda },
        });
    }

    private NewExpression ConstrainedCreation(bool withArgument)
    {
        c.ConstraintsList.Add(new ConstructorConstraint([slots.Int]));
        return withArgument ? new NewExpression(HandBuiltModel.Node(), c, [HandBuiltModel.Literal(slots.Int, 7L)], null, [], [slots.Int]) : New(c);
    }

    private Method LocalFactory(NewExpression creation)
    {
        return new Method("Construct", c, [], new MemberModifiers { IsStatic = true })
        {
            Body = HandBuiltModel.Block(new ReturnStatement(creation, c)),
        };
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