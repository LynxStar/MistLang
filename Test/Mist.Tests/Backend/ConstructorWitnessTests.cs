using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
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
using static Mist.Tests.Helpers.GenericDefaultShapes;

namespace Mist.Tests.Backend;

public sealed class ConstructorWitnessTests
{
    private readonly GenericDefaultShapes shapes = new();

    [Fact]
    [Trait("Tier", "1")]
    public void ConstructorConstraints_HaveSeparateFactoriesInDeclarationOrder()
    {
        var parameter = Parameter(shapes.Type("Factory"));
        parameter.ConstraintsList.Add(new ConstructorConstraint([]));
        parameter.ConstraintsList.Add(new ConstructorConstraint([shapes.Integer]));

        var witnesses = ConstructorWitnesses.Of([parameter]);

        Assert.Equal(["__construct_T_0", "__construct_T_1"], ConstructorWitnesses.Names(witnesses));
        Assert.Equal(["System.Func<T> __construct_T_0", "System.Func<int, T> __construct_T_1"], ConstructorWitnesses.Parameters(witnesses));
        Assert.Equal(["() => new T()", "(__arg0_0) => T.__New(__arg0_0)"], ConstructorWitnesses.DefaultArguments(witnesses));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void SameArityConstraints_SelectByArgumentType()
    {
        var parameter = Parameter(shapes.Type("Factory"));
        var boolean = shapes.Type("Boolean", isIntrinsic: true);
        parameter.ConstraintsList.Add(new ConstructorConstraint([shapes.Integer]));
        parameter.ConstraintsList.Add(new ConstructorConstraint([boolean]));

        Assert.Equal("__construct_T_0", ConstructorWitnesses.Name(Assert.IsType<ConstructorFactoryWitness>(ConstructorWitnesses.For(parameter, [shapes.Integer]))));
        Assert.Equal("__construct_T_1", ConstructorWitnesses.Name(Assert.IsType<ConstructorFactoryWitness>(ConstructorWitnesses.For(parameter, [boolean]))));
        Assert.Null(ConstructorWitnesses.For(parameter, 1));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void InitializerWithoutASuppliedFactory_AssignsToTheResultOfTheConstraintsFactoryCall()
    {
        var node = HandBuiltModel.Node();
        var parameter = Constrained([shapes.Integer]);
        var creation = new NewExpression(node, parameter, [HandBuiltModel.Literal(shapes.Integer, 7L)], null,
            [new(node, "Width", HandBuiltModel.Literal(shapes.Integer, 3L), shapes.Integer)], null);
        var diagnostics = new DiagnosticBag();

        using var native = ConstructorWitnesses.NativeScope();

        Assert.Equal(
            "((System.Func<T, int, T>)((__constructed0, __initialized0) => { __constructed0.Width = __initialized0; return __constructed0; }))(T.__New(7), 3)",
            BodyEmitter.Render(creation, diagnostics));
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnArgumentCSharpHasNoCreationFor_IsBuiltByAFactoryItAccepts()
    {
        var parameter = Constrained([]);
        var pen = shapes.Type("Pen");
        var absent = new StructType("Void", "Standard", new Scope(null), null, null);

        Assert.Equal(["() => default((Pen, Pen))"], ConstructorWitnesses.Arguments([parameter], [new TupleType([pen, pen])]));
        Assert.Equal(["() => new Pen()"], ConstructorWitnesses.Arguments([parameter], [new UnionType([pen, absent])]));
    }

    [Theory]
    [InlineData(false, "__construct_T_0")]
    [InlineData(true, null)]
    [Trait("Tier", "1")]
    public void ACreationLeftToCSharp_SelectsNoFactory(bool isLeft, string? factory)
    {
        var parameter = Constrained([shapes.Integer]);
        var node = HandBuiltModel.Node();
        var creation = new NewExpression(node, parameter, [HandBuiltModel.Literal(shapes.Integer, 1)], null, [], null) { IsLeftToCSharp = isLeft };

        Assert.Equal(factory, ConstructorWitnesses.ForCreation(creation) is { } selected ? ConstructorWitnesses.Name(selected) : null);
    }

    [Theory]
    [InlineData(16, false)]
    [InlineData(17, true)]
    [Trait("Tier", "1")]
    public void WideFactorySignature_UsesATupleOnlyBeyondTheDelegateInputCeiling(int width, bool tuple)
    {
        var parameter = Constrained(Enumerable.Repeat<IMistType>(shapes.Integer, width).ToList());
        var witness = Assert.Single(ConstructorWitnesses.Of([parameter]));
        var fallback = Assert.Single(ConstructorWitnesses.DefaultArguments([witness]));

        Assert.Equal(tuple, ConstructorWitnesses.UsesTuple(witness));
        Assert.StartsWith(tuple ? "System.Func<(int, " : "System.Func<int, ", ConstructorWitnesses.Parameter(witness), StringComparison.Ordinal);
        Assert.StartsWith(tuple ? "(__arguments0) => T.__New(" : "(__arg0_0, __arg0_1, ", fallback, StringComparison.Ordinal);

        for(var index = 0; index < width; index++)
        {
            Assert.Contains(tuple ? $"__arguments0.Item{index + 1}" : $"__arg0_{index}", fallback, StringComparison.Ordinal);
        }
    }

    [Fact]
    [Trait("Tier", "2")]
    public void WideFactoryForADefaultConstrainedClass_UnpacksEveryArgumentAfterItsDefaultWitness()
    {
        var box = shapes.Type("Box");
        _ = Parameter(box, defaultConstrained: true);
        var signature = Enumerable.Repeat<IMistType>(shapes.Integer, 17).ToList();
        _ = Constructor(box, signature.ToArray());
        var parameter = Constrained(signature);

        var factory = Assert.Single(ConstructorWitnesses.Arguments([parameter], [Construct(box, shapes.Inner())]));

        Assert.StartsWith("(__arguments0) => new Probe.Box<Inner>(() => Inner.__CreateDefault(), __arguments0.Item1", factory, StringComparison.Ordinal);
        Assert.EndsWith("__arguments0.Item17)", factory, StringComparison.Ordinal);

        for(var index = 1; index <= 17; index++)
        {
            Assert.Contains($"__arguments0.Item{index}", factory, StringComparison.Ordinal);
        }
    }

    [Fact]
    [Trait("Tier", "1")]
    public void NestedDeclaration_StoresItsEnclosingConstructorFactories()
    {
        var outer = shapes.Type("Outer");
        var parameter = Parameter(outer);
        parameter.ConstraintsList.Add(new ConstructorConstraint([]));
        var fragment = new DeclarationFragments();
        var inner = fragment.Class("Inner", outer);
        var item = Parameter(inner, "U");
        item.ConstraintsList.Add(new ConstructorConstraint([shapes.Integer]));

        Assert.Equal(["__construct_T_0", "__construct_U_0"], ConstructorWitnesses.Names(ConstructorWitnesses.Stored(inner)));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ParameterlessFactoryForAConstructorlessGeneric_SuppliesItsSemanticDefaultWitness()
    {
        var product = Construct(shapes.Box(), shapes.Inner());
        var parameter = Constrained([]);

        var factory = Assert.Single(ConstructorWitnesses.Arguments([parameter], [product]));

        Assert.Equal("() => new Probe.Box<Inner>(() => Inner.__CreateDefault())", factory);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ParameterizedFactory_PreservesTheUserConstructorAndSuppliesTheClassDefaultWitness()
    {
        var box = shapes.Type("Box");
        _ = Parameter(box, defaultConstrained: true);
        _ = Constructor(box, shapes.Integer);
        var parameter = Constrained([shapes.Integer]);

        var factory = Assert.Single(ConstructorWitnesses.Arguments([parameter], [Construct(box, shapes.Inner())]));

        Assert.Equal("(__arg0_0) => new Probe.Box<Inner>(() => Inner.__CreateDefault(), __arg0_0)", factory);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ForwardedParameter_PassesItsExistingFactory()
    {
        var destination = Constrained([shapes.Integer]);
        var source = Parameter(shapes.Type("Source"), "U");
        source.ConstraintsList.Add(new ConstructorConstraint([shapes.Integer]));

        Assert.Equal(["__construct_U_0"], ConstructorWitnesses.Arguments([destination], [source]));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ASlotOfATypeParameter_IsBuiltThroughItsNativeConstraint()
    {
        var contract = new AbstractType("ISource", "Probe", new Scope(null), null, null);
        var slot = new TypeSlot("Item", 0, contract.Scope, contract);
        slot.ConstraintsList.Add(new ConstructorConstraint([]));
        contract.TypeSlotsList.Add(slot);
        var receiver = new TypeParameter("T", 0, new Scope(null), null);
        receiver.ConstraintsList.Add(new TypeConstraint(contract));
        var item = new AssociatedType(receiver, slot, contract, []);

        Assert.Null(ConstructorWitnesses.For(item, []));
        Assert.Equal(["() => new __associated_0_0()"], ConstructorWitnesses.Arguments([Constrained([])], [item]));
    }

    [Theory]
    [InlineData(false, "return new T();")]
    [InlineData(true, "return T.__New(7);")]
    [Trait("Tier", "2")]
    public void AbstractDefault_ConstructsItsTypeParameterThroughTheInterfaceConstraint(bool parameterized, string expected)
    {
        var owner = new AbstractType("Factory", "Probe", new Scope(null), null, new BodyTypeTypeDeclarationNode());
        var item = new TypeParameter("T", 0, owner.Scope, owner);
        item.ConstraintsList.Add(new TypeConstraint(shapes.Type("Base")));
        IReadOnlyList<IMistType> signature = parameterized ? [shapes.Integer] : [];
        item.ConstraintsList.Add(new ConstructorConstraint(signature));
        owner.TypeParametersList.Add(item);
        var args = parameterized ? new[] { HandBuiltModel.Literal(shapes.Integer, 7L) } : [];
        var creation = new NewExpression(HandBuiltModel.Node(), item, args, null, [], signature);
        var method = new Method("Make", item, [], new MemberModifiers())
        {
            DeclaringType = owner,
            Scope = owner.Scope,
            Body = HandBuiltModel.Block(new ReturnStatement(creation, item)),
        };

        var writer = new CSharpWriter();
        TypeEmitter.EmitInterfaceMethod(method, writer, new DiagnosticBag());

        Assert.Contains(expected, writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    [Trait("Tier", "2")]
    public void RestatedAbstractDefault_ConstructsTheClosedProductWithItsSemanticDefault(bool competing, bool structure, bool forwarded)
    {
        var owner = new AbstractType("Factory", "Probe", new Scope(null), null, new BodyTypeTypeDeclarationNode());
        var item = new TypeParameter("A", 0, owner.Scope, owner);
        item.ConstraintsList.Add(new ConstructorConstraint([]));
        owner.TypeParametersList.Add(item);
        var creation = forwarded ? ThroughFactory(item) : new NewExpression(HandBuiltModel.Node(), item, [], null, [], []);
        owner.MethodsList.Add(new Method("Make", shapes.String, [], new MemberModifiers())
        {
            DeclaringType = owner,
            Scope = owner.Scope,
            Body = HandBuiltModel.Block(new LocalDeclarationStatement(new LocalVariable("made", item), creation),
                new ReturnStatement(HandBuiltModel.Literal(shapes.String, "made"), shapes.String)),
        });
        var conformer = shapes.Type("Conformer", isStruct: structure);
        conformer.BaseAbstractTypes.Add(Construct(owner, Construct(shapes.Box(), shapes.String)));
        if(competing)
        {
            var other = new AbstractType("Other", "Probe", new Scope(null), null, new BodyTypeTypeDeclarationNode());
            other.MethodsList.Add(new Method("Make", shapes.String, [], new MemberModifiers())
            {
                DeclaringType = other,
                Scope = other.Scope,
                Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(shapes.String, "other"), shapes.String)),
            });
            conformer.BaseAbstractTypes.Add(other);
        }

        var writer = new CSharpWriter();
        TypeEmitter.EmitTypeBody(conformer, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, new DiagnosticBag());

        var text = writer.ToString();
        Assert.Contains(forwarded ? "Maker.Create<Probe.Box<string>>(() => new Probe.Box<string>(() => \"\"))"
            : "made = new Probe.Box<string>(() => \"\");", text, StringComparison.Ordinal);
        if(competing)
        {
            Assert.Contains("Probe.Factory<Probe.Box<string>>.Make()", text, StringComparison.Ordinal);
            Assert.DoesNotContain("public string Make()", text, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Tier", "2")]
    public void GenericConformer_SuppliesTheProductConstructorsNestedDefault(bool forwarded)
    {
        var owner = new AbstractType("Factory", "Probe", new Scope(null), null, new BodyTypeTypeDeclarationNode());
        var item = new TypeParameter("A", 0, owner.Scope, owner);
        item.ConstraintsList.Add(new ConstructorConstraint([]));
        owner.TypeParametersList.Add(item);
        var creation = forwarded ? ThroughFactory(item) : new NewExpression(HandBuiltModel.Node(), item, [], null, [], []);
        owner.MethodsList.Add(new Method("Make", item, [], new MemberModifiers())
        {
            DeclaringType = owner,
            Scope = owner.Scope,
            Body = HandBuiltModel.Block(new ReturnStatement(creation, item)),
        });
        var product = shapes.Type("Product");
        var productItem = Parameter(product, "T");
        var node = new DeclarationFragments().Class("Node", product);
        product.NestedTypes.Add(node);
        _ = Slot(node, "Held", productItem);
        _ = Constructor(product);
        var conformer = shapes.Type("Conformer");
        var received = Parameter(conformer, "U");
        conformer.BaseAbstractTypes.Add(Construct(owner, Construct(product, received)));
        var field = Slot(conformer, "Item", received);
        var nodeSyntax = HandBuiltModel.Node();
        var parameter = new Parameter("item", received);
        var argument = new LocalVariable(parameter.Name, received) { Parameter = parameter };
        conformer.ConstructorsList.Add(new Constructor(conformer.Name, conformer, [parameter], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = conformer,
            Body = HandBuiltModel.Block(new ExpressionStatement(new AssignmentExpression(nodeSyntax,
                new FieldReferenceExpression(nodeSyntax, field), new LocalReferenceExpression(nodeSyntax, argument), received))),
        });
        var writer = new CSharpWriter();

        TypeEmitter.EmitTypeBody(conformer, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, new DiagnosticBag());

        var text = writer.ToString();
        Assert.Contains("Conformer(System.Func<U> __default_U, U item)", text, StringComparison.Ordinal);
        Assert.DoesNotContain("this.Item = __default_U()", text, StringComparison.Ordinal);
        Assert.Contains("new Probe.Product<U>(__default_U)", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("direct", false)]
    [InlineData("factory", false)]
    [InlineData("direct", true)]
    [InlineData("factory", true)]
    [InlineData("sibling default", true)]
    [InlineData("sibling implementation", true)]
    [Trait("Tier", "2")]
    public void MultiplyClosedClass_RoutesItsDefaultWithTheClosedConstructorInputs(string construction, bool sealedProduct)
    {
        var owner = new AbstractType("Factory<,>", "Probe", new Scope(null), null, new BodyTypeTypeDeclarationNode());
        var item = new TypeParameter("A", 0, owner.Scope, owner);
        item.ConstraintsList.Add(new ConstructorConstraint([]));
        owner.TypeParametersList.Add(item);
        owner.TypeParametersList.Add(new TypeParameter("N", 1, owner.Scope, owner) { IsDependent = true, Domain = shapes.Integer });
        TypeParameterDomainResolver.ProjectValues(owner);
        var value = owner.TypeParametersList[1];
        var forwarded = construction == "factory";
        var throughSibling = construction is "sibling default" or "sibling implementation";
        var implemented = construction == "sibling implementation";
        var direct = new NewExpression(HandBuiltModel.Node(), item, [], null, [], []);
        var first = new LocalVariable("first", item);
        var creation = forwarded ? ThroughFactory(item) : direct;
        if(throughSibling)
        {
            var parameter = new Parameter("value", item);
            var construct = new Method("Construct", item, implemented ? [parameter] : [], new MemberModifiers())
            {
                DeclaringType = owner,
                Scope = owner.Scope,
                Body = HandBuiltModel.Block(new ReturnStatement(implemented ? LifetimeFragments.Ref(parameter) : creation, item)),
            };
            owner.MethodsList.Add(construct);
            creation = ValueRouteProbes.Call(construct, [], implemented ? [LifetimeFragments.Ref(first)] : [], implemented ? [item] : []);
        }

        var statements = new List<Statement>();
        if(implemented)
        {
            statements.Add(new LocalDeclarationStatement(first, direct));
        }

        statements.Add(new LocalDeclarationStatement(new LocalVariable("made", item), creation));
        statements.Add(new ReturnStatement(new TypeReferenceExpression(HandBuiltModel.Node(), value), shapes.Integer));
        var method = new Method("Make", shapes.Integer, [], new MemberModifiers())
        {
            DeclaringType = owner,
            Scope = owner.Scope,
            Body = HandBuiltModel.Block([.. statements]),
        };
        var bounded = new TypeParameter("T", 0, owner.Scope, null) { DeclaringMethod = method };
        bounded.ConstraintsList.Add(new TypeConstraint(item));
        method.TypeParametersList.Add(bounded);
        owner.MethodsList.Add(method);
        var conformer = shapes.Type("Conformer");
        var slots = new HandBuiltSlots();
        var box = shapes.Box();
        box.Modifiers = box.Modifiers with { IsSealed = sealedProduct };
        var product = Construct(box, shapes.String);
        conformer.BaseAbstractTypes.Add(slots.Closed(owner, product, slots.Literal(1)));
        conformer.BaseAbstractTypes.Add(slots.Closed(owner, product, slots.Literal(2)));
        if(implemented)
        {
            var parameter = new Parameter("value", product);
            conformer.MethodsList.Add(new Method("Construct", product, [parameter], new MemberModifiers { Accessibility = Accessibility.Public })
            {
                DeclaringType = conformer,
                Scope = conformer.Scope,
                Body = HandBuiltModel.Block(new ReturnStatement(LifetimeFragments.Ref(parameter), product)),
            });
        }

        using var routes = SlotRoutes.Enter([value]);
        using var store = SlotPredicates.Enter(new SlotRefinements());
        var text = Emit(conformer);

        Assert.Contains("int Probe.Factory<Probe.Box<string>>.Make<T>(int __N)", text, StringComparison.Ordinal);
        Assert.Contains("new Probe.Box<string>(() => \"\")", text, StringComparison.Ordinal);
        Assert.Contains("return __N;", text, StringComparison.Ordinal);
        if(sealedProduct)
        {
            Assert.Contains("System.Func<A> __construct_A_0", text, StringComparison.Ordinal);
            if(throughSibling)
            {
                Assert.Contains("private A ConstructǀDispatch", text, StringComparison.Ordinal);
                var arguments = implemented ? "__N, first" : "__N";
                Assert.Matches($@"made = ConstructǀDispatch[^(]+\(default\(A\)!, __construct_A_0, {arguments}\);", text);
                Assert.Contains(implemented ? "return (A)(object)(this.Construct((Probe.Box<string>)(object)(value!))!);" : "return __construct_A_0();",
                    text, StringComparison.Ordinal);
            }
            else
            {
                Assert.Contains(forwarded ? "Maker.Create<A>(__construct_A_0)" : "made = __construct_A_0();", text, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    [Trait("Tier", "2")]
    public void FactoryForAConstructorConstrainedGeneric_SuppliesItsNestedConstructorFactory()
    {
        var holder = shapes.Type("Holder");
        var held = Parameter(holder);
        held.ConstraintsList.Add(new ConstructorConstraint([]));
        var parameter = Constrained([]);

        var factory = Assert.Single(ConstructorWitnesses.Arguments([parameter], [Construct(holder, shapes.Inner())]));

        Assert.Equal("() => new Probe.Holder<Inner>(() => new Inner())", factory);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ConstructorlessTypeOverANativeBase_StoresItsWitnessWithoutGainingADefaultFactory()
    {
        var native = shapes.Type("Native");
        native.Assembly = MistAssembly.Ambient;
        _ = Constructor(native);
        var derived = shapes.Type("Derived", baseType: native);
        var item = Parameter(derived, defaultConstrained: true);
        _ = Slot(derived, "Value", item, new DefaultExpression(HandBuiltModel.Node(), item));

        var emitted = Emit(derived);

        Assert.Contains("public Derived(System.Func<T> __default_T)", emitted, StringComparison.Ordinal);
        Assert.Contains("this.__default_T = __default_T;", emitted, StringComparison.Ordinal);
        Assert.Contains("this.Value = __default_T();", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("__CreateDefault", emitted, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ConstructorFactoryInitializer_RunsOnceAfterTheWitnessIsStoredInTheUserConstructor()
    {
        var holder = shapes.Type("Holder");
        var item = Parameter(holder);
        item.ConstraintsList.Add(new ConstructorConstraint([]));
        var node = HandBuiltModel.Node();
        holder.FieldsList.Add(new Field("Held", item, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = holder,
            DeclarationNode = node,
            Initializer = new NewExpression(node, item, [], null, [], null),
        });
        _ = Constructor(holder, shapes.Integer);

        var emitted = Emit(holder);
        var assignment = "this.__construct_T_0 = __construct_T_0;";
        var initialization = "this.Held = __construct_T_0();";

        Assert.Contains("public T Held;", emitted, StringComparison.Ordinal);
        Assert.Contains(assignment, emitted, StringComparison.Ordinal);
        _ = Assert.Single(emitted.Split('\n'), line => line.Trim() == initialization);
        Assert.True(emitted.IndexOf(assignment, StringComparison.Ordinal) < emitted.IndexOf(initialization, StringComparison.Ordinal));
        Assert.DoesNotContain("__CreateDefault", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(16)]
    [InlineData(17)]
    [Trait("Tier", "2")]
    public void ConstructorFactoryInvocation_PacksWideArgumentsIntoItsSingleTupleInput(int width)
    {
        var signature = Enumerable.Repeat<IMistType>(shapes.Integer, width).ToList();
        var parameter = Constrained(signature);
        var arguments = Enumerable.Range(0, width).Select(index => HandBuiltModel.Literal(shapes.Integer, (long)index)).ToList();
        var expression = new NewExpression(HandBuiltModel.Node(), parameter, arguments, null, [], signature);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.EmitExpression(expression, writer, diagnostics);

        var actual = writer.ToString();
        Assert.StartsWith(width == 17 ? "__construct_T_0((0, 1, " : "__construct_T_0(0, 1, ", actual, StringComparison.Ordinal);
        Assert.EndsWith(width == 17 ? "15, 16))" : "14, 15)", actual, StringComparison.Ordinal);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AmbientDeclaration_RetainsItsNativeConstructorConstraintWithoutStoringASourceFactory()
    {
        var native = shapes.Type("Native");
        native.Assembly = MistAssembly.Ambient;
        var parameter = Parameter(native);
        parameter.ConstraintsList.Add(new ConstructorConstraint([]));

        _ = Assert.Single(ConstructorWitnesses.Of(native.TypeParametersList));
        Assert.Empty(ConstructorWitnesses.Stored(native));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Tier", "2")]
    public void AmbientConstruction_DoesNotSupplySourceDefaultOrConstructorFactories(bool explicitConstructor)
    {
        var native = shapes.Type("Native", isStruct: true);
        native.Assembly = MistAssembly.Ambient;
        var parameter = Parameter(native);
        parameter.ConstraintsList.Add(new ConstructorConstraint([]));
        _ = Slot(native, "Value", parameter);
        var constructor = explicitConstructor ? Constructor(native) : null;
        var product = Construct(native, shapes.Inner());
        var allocation = new NewExpression(HandBuiltModel.Node(), product, [], constructor, [], []);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.EmitExpression(allocation, writer, diagnostics);

        Assert.Equal("new Probe.Native<Inner>()", writer.ToString());
        Assert.Equal(["() => new Probe.Native<Inner>()"], ConstructorWitnesses.Arguments([Constrained([])], [product]));
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    private static string Emit(ConcreteType type)
    {
        var built = new HandBuiltModel();
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        TypeEmitter.EmitTypeBody(type, ConstraintClosureMap.Build(built.Model, diagnostics), built.Model.VariadicUses, writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    private TypeParameter Constrained(IReadOnlyList<IMistType> signature)
    {
        var parameter = Parameter(shapes.Type("Maker"));
        parameter.ConstraintsList.Add(new ConstructorConstraint(signature));
        return parameter;
    }

    private Expression ThroughFactory(IMistType product)
    {
        var maker = shapes.Type("Maker");
        var method = new Method("Create", product, [], new MemberModifiers { IsStatic = true }) { DeclaringType = maker };
        var item = new TypeParameter("U", 0, maker.Scope, null) { DeclaringMethod = method };
        item.ConstraintsList.Add(new ConstructorConstraint([]));
        method.TypeParametersList.Add(item);
        return ValueRouteProbes.Through(new TypeReferenceExpression(HandBuiltModel.Node(), maker), method, [product], [], []);
    }
}