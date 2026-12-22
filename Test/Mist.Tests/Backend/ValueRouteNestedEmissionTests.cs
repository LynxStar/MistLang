using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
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
/// A type nested in a value-routed type over hand-built declarations (runtime-dependent-values design, <em>Identity by
/// value: conversions and nested types</em>): the enclosing slot carried as the nested type's own hidden field, set
/// from a hidden constructor parameter that every creation fills, from the enclosing instance's field or from the
/// closing written, at one and at two levels; a test against a nested closing; the enclosing type's static storage
/// reached through the carried value; and, on the carrier route, the nested type spelled through the enclosing C#
/// type parameter.
/// </summary>
[Trait("Tier", "2")]
public sealed class ValueRouteNestedEmissionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType ring;
    private readonly TypeParameter capacity;
    private readonly ClassType node;

    public ValueRouteNestedEmissionTests()
    {
        ring = Ring(slots, out capacity);
        node = Nested(ring, "Node");
        node.MethodsList.Add(new Method("Limit", slots.Int, [], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = node,
            Scope = node.Scope,
            Body = HandBuiltModel.Block(new ReturnStatement(new TypeReferenceExpression(HandBuiltModel.Node(), capacity), slots.Int)),
        });
    }

    [Fact]
    public void ANestedTypeCarriesTheEnclosingSlotInAHiddenFieldItsConstructorSetsAndReadsIt()
    {
        using var routes = SlotRoutes.Enter([capacity]);

        var lines = TypeBody(node);

        Assert.Equal([capacity], SlotRoutes.ValueRouted(node));
        Assert.Contains("public class Node", lines);
        Assert.Contains("public readonly int __Capacity;", lines);
        Assert.Contains("public Node(int __Capacity)", lines);
        Assert.Contains("this.__Capacity = __Capacity;", lines);
        Assert.Contains("return __Capacity;", lines);
        Assert.Equal("Probe.Ring.Node", TypeNameEmitter.Emit(Named()));
        Assert.Equal(["__Capacity"], BodyEmitter.SlotValues(node, diagnostics: null));
    }

    [Fact]
    public void ACreationInsideTheEnclosingTypeFillsTheParameterFromItsFieldOrItsHiddenParameter()
    {
        ring.MethodsList.Add(Making("Make", isStatic: false));
        ring.MethodsList.Add(Making("MakeStatic", isStatic: true));
        using var routes = SlotRoutes.Enter([capacity]);

        var lines = TypeBody(ring);

        Assert.Contains("public Probe.Ring.Node Make()", lines);
        Assert.Contains("public static Probe.Ring.Node MakeStatic(int __Capacity)", lines);
        Assert.Equal(2, lines.Count(line => line == "return new Probe.Ring.Node(__Capacity);"));
    }

    [Fact]
    public void ACreationPassesTheEnclosingSlotAndSemanticDefaultTogether()
    {
        var item = new TypeParameter("T", 1, ring.Scope, ring);
        ring.TypeParametersList.Add(item);
        node.FieldsList.Add(new Field("Held", item, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = node });
        ring.MethodsList.Add(Making("Make", isStatic: false));
        using var routes = SlotRoutes.Enter([capacity]);

        var lines = TypeBody(ring);

        Assert.Contains("private readonly System.Func<T> __default_T;", lines);
        Assert.Contains("this.__default_T = __default_T;", lines);
        Assert.Contains("return new Probe.Ring<T>.Node(__Capacity, __default_T);", lines);
        Assert.Contains("public Node(int __Capacity, System.Func<T> __default_T) : this(__Capacity, default(Mist.Emission.CSharp.__DefaultInit), __default_T)", TypeBody(node));
    }

    [Fact]
    public void ACreationPassesTheSemanticDefaultRequiredByTheNestedTypesBase()
    {
        var parent = HandBuiltModel.Class("Parent");
        var leaf = Nested(parent, "Leaf");
        _ = GenericDefaultShapes.Slot(leaf, "Held", GenericDefaultShapes.Parameter(parent, "U"));

        var pair = HandBuiltModel.Class("Pair");
        var item = GenericDefaultShapes.Parameter(pair);
        var nested = Nested(pair, "Node");
        nested.BaseType = new ConstructedType(parent, [item]);
        var nestedType = new ConstructedType(nested, []);
        pair.MethodsList.Add(new Method("Make", nestedType, [], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = pair,
            Body = HandBuiltModel.Block(new ReturnStatement(Create(nestedType), nestedType)),
        });

        var lines = TypeBody(pair);

        Assert.Contains("private readonly System.Func<T> __default_T;", lines);
        Assert.Contains("this.__default_T = __default_T;", lines);
        Assert.Contains("return new Probe.Pair<T>.Node(__default_T);", lines);
    }

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void AStructClosureCapturesTheNestedTypesSemanticDefault(bool throughFactory, bool withLocalFunction, bool inAbstractDefault)
    {
        var pair = HandBuiltModel.Struct("Pair");
        var item = GenericDefaultShapes.Parameter(pair);
        var nested = Nested(pair, "Node");
        _ = GenericDefaultShapes.Slot(nested, "Held", item);
        var nestedType = new ConstructedType(nested, []);
        var maker = HandBuiltModel.Class("Maker");
        var factory = new Method("Create", nestedType, [], new MemberModifiers { IsStatic = true }) { DeclaringType = maker };
        var product = new TypeParameter("U", 0, maker.Scope, null) { DeclaringMethod = factory };
        product.ConstraintsList.Add(new ConstructorConstraint([]));
        factory.TypeParametersList.Add(product);
        Expression creation = throughFactory
            ? ValueRouteProbes.Through(new TypeReferenceExpression(HandBuiltModel.Node(), maker), factory, [nestedType], [], [])
            : Create(nestedType);
        var local = new Method("Local", nestedType, [], new MemberModifiers { IsStatic = true })
        {
            Body = HandBuiltModel.Block(new ReturnStatement(creation, nestedType)),
        };
        var method = new Method("Make", nestedType, [], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = pair,
            Body = withLocalFunction
                ? HandBuiltModel.Block(new LocalFunctionStatement(local, []), new ReturnStatement(Call(local, [], [], []), nestedType))
                : HandBuiltModel.Block(new ReturnStatement(creation, nestedType)),
        };
        pair.MethodsList.Add(method);

        using var receiver = inAbstractDefault ? ReceiverSpelling.EnterAbstractDefault("Probe.Factory<T>") : null;
        var lines = TypeBody(pair);

        var copy = lines.IndexOf("var ǀ__default_T = this.__default_T;");
        var allocation = lines.FindIndex(line => line.Contains("new Probe.Pair<T>.Node(ǀ__default_T)", StringComparison.Ordinal));
        Assert.True(copy >= 0 && allocation > copy, string.Join("\n", lines));
        if(withLocalFunction)
        {
            Assert.InRange(lines.IndexOf("Probe.Pair<T>.Node Local()"), copy + 1, allocation - 1);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MutatingAsyncStructConstructionReadsTheDefaultFromTheCarriedReceiver(bool withLocalFunction)
    {
        var pair = HandBuiltModel.Struct("Pair");
        var item = GenericDefaultShapes.Parameter(pair);
        var nested = Nested(pair, "Node");
        _ = GenericDefaultShapes.Slot(nested, "Held", item);
        var count = new Field("Count", slots.Int, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = pair,
        };
        pair.FieldsList.Add(count);
        var nestedType = new ConstructedType(nested, []);
        var creation = Create(nestedType);
        var mutation = LifetimeFragments.Run(LifetimeFragments.Store(count, HandBuiltModel.Literal(slots.Int, 42L)));
        var local = new Method("Local", nestedType, [], new MemberModifiers { IsStatic = true })
        {
            Body = HandBuiltModel.Block(new ReturnStatement(creation, nestedType)),
        };
        var method = new Method("Make", nestedType, [], new MemberModifiers { IsAsync = true, Accessibility = Accessibility.Public })
        {
            DeclaringType = pair,
            Body = withLocalFunction
                ? HandBuiltModel.Block(mutation, new LocalFunctionStatement(local, []), new ReturnStatement(Call(local, [], [], []), nestedType))
                : HandBuiltModel.Block(mutation, new ReturnStatement(creation, nestedType)),
        };
        pair.MethodsList.Add(method);

        using var signatures = AsyncReceiverSignatures.Enter(new Dictionary<(object, StructType), bool> { [(method, pair)] = true });
        var lines = TypeBody(pair);

        Assert.Contains(lines, line => line.Contains("StrongBox<Probe.Pair<T>> @this", StringComparison.Ordinal));
        Assert.Contains("@this.Value.Count = 42;", lines);
        if(withLocalFunction)
        {
            var capture = lines.IndexOf("var ǀ__default_T = @this.Value.__default_T;");
            var localBody = lines.IndexOf("Probe.Pair<T>.Node Local()");
            Assert.InRange(capture, 0, localBody - 1);
            Assert.Contains("return new Probe.Pair<T>.Node(ǀ__default_T);", lines);
        }
        else
        {
            Assert.Contains("return new Probe.Pair<T>.Node(@this.Value.__default_T);", lines);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStructCallableCapturesTheDefaultPassedToAStaticCall(bool methodGroup)
    {
        var pair = HandBuiltModel.Struct("Pair");
        var item = GenericDefaultShapes.Parameter(pair);
        _ = GenericDefaultShapes.Slot(Nested(pair, "Node"), "Held", item);
        var marker = new Method("Marker", slots.Int, [], new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Public })
        {
            DeclaringType = pair,
            Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(slots.Int, 42L), slots.Int)),
        };
        var closed = new TypeReferenceExpression(HandBuiltModel.Node(), new ConstructedType(pair, [item]));
        var function = new FunctionType([], slots.Int);
        var local = new Method("Local", slots.Int, [], new MemberModifiers { IsStatic = true })
        {
            Body = HandBuiltModel.Block(new ReturnStatement(ValueRouteProbes.Through(closed, marker, [], [], []), slots.Int)),
        };
        var result = methodGroup ? function : slots.Int;
        var method = new Method("Read", result, [], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = pair,
            Body = methodGroup
                ? HandBuiltModel.Block(new ReturnStatement(new FunctionReferenceExpression(HandBuiltModel.Node(), closed, marker, function), result))
                : HandBuiltModel.Block(new LocalFunctionStatement(local, []), new ReturnStatement(Call(local, [], [], []), result)),
        };
        pair.MethodsList.AddRange([marker, method]);

        var lines = TypeBody(pair);

        var copy = lines.IndexOf("var ǀ__default_T = this.__default_T;");
        var forwarded = lines.FindIndex(line => line.Contains("Probe.Pair<T>.Marker(ǀ__default_T)", StringComparison.Ordinal));
        Assert.True(copy >= 0 && forwarded > copy, string.Join("\n", lines));
    }

    [Fact]
    public void AnInitializerCallingAStaticFactoryRunsAfterTheDefaultWitnessIsStored()
    {
        var pair = HandBuiltModel.Class("Pair");
        var item = GenericDefaultShapes.Parameter(pair);
        var nested = Nested(pair, "Node");
        _ = GenericDefaultShapes.Slot(nested, "Held", item);
        var result = new ConstructedType(nested, []);
        var factory = new Method("Make", result, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = pair,
            Body = HandBuiltModel.Block(new ReturnStatement(Create(result), result)),
        };
        pair.MethodsList.Add(factory);
        var closed = new TypeReferenceExpression(HandBuiltModel.Node(), new ConstructedType(pair, [item]));
        pair.FieldsList.Add(new Field("Item", result, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = pair,
            Initializer = ValueRouteProbes.Through(closed, factory, [], [], []),
        });

        var lines = TypeBody(pair);

        var stored = lines.IndexOf("this.__default_T = __default_T;");
        var assigned = lines.IndexOf("this.Item = Probe.Pair<T>.Make(__default_T);");
        Assert.True(stored >= 0 && assigned > stored, string.Join("\n", lines));
    }

    [Fact]
    public void ACreationOutsideFillsTheParameterFromTheClosingWrittenAtOneAndAtTwoLevels()
    {
        var leaf = Nested(node, "Leaf");
        var k = slots.Dependent("K");
        var n = slots.Capture(new LocalVariable("n", slots.Int));
        using var routes = SlotRoutes.Enter([capacity, k]);

        Assert.Equal("new Probe.Ring.Node(5)", Emit(Create(Through(slots.Literal(5)))));
        Assert.Equal("new Probe.Ring.Node(n)", Emit(Create(Through(n.Value), n)));
        Assert.Equal("new Probe.Ring.Node(__K)", Emit(Create(Through(k))));
        Assert.Equal("new Probe.Ring.Node.Leaf(n)", Emit(Create(new ConstructedType(leaf, [], Through(n.Value)), n)));
        Assert.Equal([capacity], SlotRoutes.ValueRouted(leaf));
    }

    [Fact]
    public void ATestAgainstANestedClosingChecksTheCarriedValueAgainstTheKeptRefinement()
    {
        var n = slots.Capture(new LocalVariable("n", slots.Int));
        var value = HandBuiltRefinements.Local(UnknownType.Instance, "x");
        using var routes = SlotRoutes.Enter([capacity]);
        using var kept = Kept((n, 15, 15));

        Assert.Equal("(x is Probe.Ring.Node t && t.__Capacity == 15)", Emit(Is(slots, value, Tested(Through(n.Value), "t"))));
        Assert.Equal(
            "(x is var __e1 && !((__e1 is Probe.Ring.Node __e2 && __e2.__Capacity == 15)))",
            EmitFresh(Is(slots, value, new NegatedPattern(HandBuiltModel.Node(), UnknownType.Instance, Tested(Through(n.Value), null)))));
    }

    [Fact]
    public void ANestedTypeReachesTheEnclosingTypesStaticStorageThroughItsCarriedValue()
    {
        var hits = new Field("hits", slots.Int, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true }) { DeclaringType = ring };
        ring.FieldsList.Add(hits);
        node.MethodsList.Add(new Method("Hits", slots.Int, [], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = node,
            Scope = node.Scope,
            Body = HandBuiltModel.Block(new ReturnStatement(new FieldReferenceExpression(HandBuiltModel.Node(), hits, slots.Int), slots.Int)),
        });
        using var routes = SlotRoutes.Enter([capacity]);

        Assert.Contains("return Probe.Ring.__StaticsOf(__Capacity).hits;", TypeBody(node));
    }

    [Fact]
    public void ANestedAbstractDeclaresTheCarriedGetterAndANestedTypeImplementingItAnswersWithItsOwnValue()
    {
        var sized = new AbstractType("ISized", "Probe", new Scope(ring.Scope), ring, new BodyTypeTypeDeclarationNode())
        {
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Public },
        };
        node.BaseAbstractTypes.Add(sized);
        using var routes = SlotRoutes.Enter([capacity]);

        Assert.Contains("int __Capacity { get; }", TypeBody(sized));
        Assert.Contains("int Probe.Ring.ISized.__Capacity => __Capacity;", TypeBody(node));
    }

    [Fact]
    public void OnTheCarrierRouteTheNestedTypeIsSpelledThroughTheEnclosingCSharpParameterAndCarriesNothing()
    {
        ring.MethodsList.Add(Making("Make", isStatic: false));
        using var routes = SlotRoutes.Enter([]);

        var lines = TypeBody(ring);

        Assert.Contains("public Probe.Ring<TCapacity>.Node Make()", lines);
        Assert.Contains("return new Probe.Ring<TCapacity>.Node();", lines);
        Assert.Contains("return ((int)TCapacity.Value);", lines);
        Assert.DoesNotContain(lines, line => line.Contains("__Capacity", StringComparison.Ordinal));
        Assert.Empty(SlotRoutes.ValueRouted(node));
    }

    private static ClassType Nested(MemberType enclosing, string name)
    {
        var nested = new ClassType(name, "Probe", new Scope(enclosing.Scope), enclosing, new BodyTypeTypeDeclarationNode())
        {
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Public },
        };
        enclosing.NestedTypes.Add(nested);
        return nested;
    }

    private Method Making(string name, bool isStatic)
    {
        return new Method(name, Named(), [], new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = isStatic })
        {
            DeclaringType = ring,
            Scope = ring.Scope,
            Body = HandBuiltModel.Block(new ReturnStatement(new NewExpression(HandBuiltModel.Node(), Named(), [], null, [], null), Named())),
        };
    }

    private ConstructedType Named()
    {
        return new ConstructedType(node, []);
    }

    private ConstructedType Through(IMistType argument)
    {
        return new ConstructedType(node, [], slots.Closed(ring, argument));
    }

    private static NewExpression Create(IMistType type, params SlotCapture[] captures)
    {
        return new NewExpression(HandBuiltModel.Node(), type, [], null, [], null) { Captures = captures };
    }

    private static string EmitFresh(Expression expression)
    {
        BodyEmitter.ResetTemporaries();
        return Emit(expression);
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