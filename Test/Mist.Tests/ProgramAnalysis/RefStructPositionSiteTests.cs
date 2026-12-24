using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class RefStructPositionSiteTests
{
    private readonly HandBuiltModel model = new();
    private readonly StructType cursor = new("Cursor", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsRef = true } };

    [Theory]
    [InlineData("Union", "MIST0247")]
    [InlineData("Tuple", "MIST0249")]
    [InlineData("Array", "MIST0249")]
    [InlineData("TypeArgument", "MIST0244")]
    public void AWrittenCompositeHoldingARefStructIsRefusedWhereItWasWritten(string kind, string expected)
    {
        model.Model.CompositeApplications.Record(Enum.Parse<CompositeKind>(kind), [cursor, model.Type("String")], HandBuiltModel.Node(37));

        AssertSite(model.Analyze(new RefStructPositionAnalyzer(), HandBuiltModel.Block()), expected);
    }

    [Fact]
    public void AWrittenOptionalOfARefStructIsRefused()
    {
        model.Model.OptionalApplications.Record(cursor, HandBuiltModel.Node(37));

        AssertSite(model.Analyze(new RefStructPositionAnalyzer(), HandBuiltModel.Block()), "MIST0248");
    }

    [Fact]
    public void CompositesOfHeapTypesAndCompositesOutsideTheSourceAreLeftAlone()
    {
        model.Model.CompositeApplications.Record(CompositeKind.Union, [model.Type("Int32"), model.Type("String")], HandBuiltModel.Node(37));
        model.Model.CompositeApplications.Record(CompositeKind.Tuple, [cursor, cursor], HandBuiltModel.Node(37, "ambient.mist"));
        model.Model.OptionalApplications.Record(model.Type("Int32"), HandBuiltModel.Node(37));

        Assert.Empty(model.Analyze(new RefStructPositionAnalyzer(), HandBuiltModel.Block()));
    }

    [Fact]
    public void AWrittenFunctionTypeOverARefStructIsLeftAlone()
    {
        model.Model.CompositeApplications.Record(CompositeKind.Function, [cursor, model.Type("String")], HandBuiltModel.Node(37));

        Assert.Empty(model.Analyze(new RefStructPositionAnalyzer(), HandBuiltModel.Block()));
    }

    [Theory]
    [InlineData("tuple", "MIST0249")]
    [InlineData("array", "MIST0249")]
    public void AnInferredLiteralHoldingARefStructIsRefusedWhereItIsFormed(string shape, string expected)
    {
        AssertSite(model.Analyze(new RefStructPositionAnalyzer(), new ExpressionStatement(Literal(shape, isTargetTyped: false))), expected);
    }

    [Theory]
    [InlineData("tuple")]
    [InlineData("array")]
    public void ALiteralTypedByItsTargetLeavesTheRefusalToTheWrittenTarget(string shape)
    {
        Assert.Empty(model.Analyze(new RefStructPositionAnalyzer(), new ExpressionStatement(Literal(shape, isTargetTyped: true))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATupleLiteralsRecordedCompositeLeavesTheAnswerToTheLiteral(bool isTargetTyped)
    {
        var literal = Literal("tuple", isTargetTyped);
        model.Model.CompositeApplications.Record(CompositeKind.Tuple, [cursor, model.Type("Int32")], literal.Node, fromLiteral: true);

        var diagnostics = model.Analyze(new RefStructPositionAnalyzer(), new ExpressionStatement(literal));

        if(isTargetTyped)
        {
            Assert.Empty(diagnostics);
            return;
        }

        AssertSite(diagnostics, "MIST0249");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARefStructTupleElementIsRefusedOnceInEitherDeconstructionForm(bool isTargetTyped)
    {
        var literal = (TupleLiteralExpression)Literal("tuple", isTargetTyped);
        var root = new TupleDeconstructionStatement(
            [new LocalVariable("c", cursor), new LocalVariable("i", model.Type("Int32"))], literal)
        {
            HasExplicitTypes = isTargetTyped,
        };

        AssertSite(model.Analyze(new RefStructPositionAnalyzer(), root), "MIST0249");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATypedDeconstructionLeavesTheRefusalAtTheWrittenTupleType(bool throughSwitch)
    {
        var integer = model.Type("Int32");
        var literal = Literal("tuple", isTargetTyped: true, offset: 50);
        var pair = new LocalVariable("pair", literal.Type);
        model.Model.CompositeApplications.Record(CompositeKind.Tuple, [cursor, integer], HandBuiltModel.Node(37));
        var declaration = new LocalDeclarationStatement(pair, literal);
        Expression initializer = FrameFragments.Ref(pair, 70);
        if(throughSwitch)
        {
            var boolean = model.Type("Boolean");
            var arm = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), boolean, null), null, initializer);
            initializer = new SwitchExpression(HandBuiltModel.Node(60), HandBuiltModel.Literal(boolean), [arm], literal.Type);
        }

        var deconstruction = new TupleDeconstructionStatement(
            [new LocalVariable("c", cursor), new LocalVariable("i", integer)], initializer)
        {
            HasExplicitTypes = true,
        };

        AssertSite(model.Analyze(new RefStructPositionAnalyzer(), HandBuiltModel.Block(declaration, deconstruction)), "MIST0249");
    }

    [Fact]
    public void ADeconstructionOfAnOrdinaryTypedTupleIsAdmitted()
    {
        var integer = model.Type("Int32");
        var literal = new TupleLiteralExpression(
            HandBuiltModel.Node(37), [HandBuiltModel.Literal(integer), HandBuiltModel.Literal(integer)],
            [null, null], model.Interner.GetOrCreateTupleType([integer, integer]))
        {
            IsTargetTyped = true,
        };
        var root = new TupleDeconstructionStatement([new LocalVariable("x", integer), new LocalVariable("y", integer)], literal)
        {
            HasExplicitTypes = true,
        };

        Assert.Empty(model.Analyze(new RefStructPositionAnalyzer(), root));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATypedDeconstructionChecksTheTupleFormedByASwitch(bool holdsRefStruct)
    {
        var integer = model.Type("Int32");
        MemberType first = holdsRefStruct ? cursor : integer;
        var tupleType = model.Interner.GetOrCreateTupleType([first, integer]);
        var boolean = model.Type("Boolean");
        var literal = new TupleLiteralExpression(
            HandBuiltModel.Node(50), [HandBuiltModel.Literal(first), HandBuiltModel.Literal(integer)],
            [null, null], tupleType)
        {
            IsTargetTyped = true,
        };
        var arm = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), boolean, null), null, literal);
        var switched = new SwitchExpression(HandBuiltModel.Node(37), HandBuiltModel.Literal(boolean), [arm], tupleType);
        var root = new TupleDeconstructionStatement([new LocalVariable("x", first), new LocalVariable("y", integer)], switched)
        {
            HasExplicitTypes = true,
        };

        var diagnostics = model.Analyze(new RefStructPositionAnalyzer(), root);

        if(holdsRefStruct)
        {
            AssertSite(diagnostics, "MIST0249");
            return;
        }

        Assert.Empty(diagnostics);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATypedDeconstructionRefusesARefStructTupleInADefaultOrCoalescingInitializer(bool coalescing)
    {
        var integer = model.Type("Int32");
        var tupleType = model.Interner.GetOrCreateTupleType([cursor, integer]);
        var site = HandBuiltModel.Node(37);
        Expression initializer = new DefaultExpression(site, tupleType) { IsTargetTyped = true };
        if(coalescing)
        {
            var left = Literal("tuple", isTargetTyped: true, offset: 50);
            var right = Literal("tuple", isTargetTyped: true, offset: 70);
            initializer = new CoalesceExpression(site, left, right, tupleType);
        }

        var root = new TupleDeconstructionStatement([new LocalVariable("c", cursor), new LocalVariable("i", integer)], initializer)
        {
            HasExplicitTypes = true,
        };

        AssertSite(model.Analyze(new RefStructPositionAnalyzer(), root), "MIST0249");
    }

    [Fact]
    public void ATypedDeconstructionLeavesTheRefusalAtAnExplicitDefaultsWrittenType()
    {
        var integer = model.Type("Int32");
        var tupleType = model.Interner.GetOrCreateTupleType([cursor, integer]);
        model.Model.CompositeApplications.Record(CompositeKind.Tuple, [cursor, integer], HandBuiltModel.Node(37));
        var initializer = new DefaultExpression(HandBuiltModel.Node(29), tupleType);
        var root = new TupleDeconstructionStatement([new LocalVariable("c", cursor), new LocalVariable("i", integer)], initializer)
        {
            HasExplicitTypes = true,
        };

        AssertSite(model.Analyze(new RefStructPositionAnalyzer(), root), "MIST0249");
    }

    [Fact]
    public void AnOrdinaryTupleCanBeDeconstructedIntoARefStructLocalByElementConversion()
    {
        var integer = model.Type("Int32");
        var tupleType = model.Interner.GetOrCreateTupleType([integer, integer]);
        var initializer = FrameFragments.Ref(new LocalVariable("pair", tupleType), 37);
        var read = new ElementReadExpression(initializer.Node, integer);
        var cast = HandBuiltModel.Conversion(cursor, integer, cursor);
        var conversion = new ImplicitConversionExpression(read.Node, read, cursor, [new ConversionFunction(cast, integer, cursor)]);
        var root = new TupleDeconstructionStatement(
            [new LocalVariable("c", cursor), new LocalVariable("i", integer)], initializer, [conversion, null])
        {
            HasExplicitTypes = true,
        };

        Assert.Empty(model.Analyze(new RefStructPositionAnalyzer(), root));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARefStructInstallationIsRefusedWhereTheContextIsDeclared(bool isParameter)
    {
        var origin = isParameter ? FrameFragments.Parameter("p", cursor) : new LocalVariable("source", cursor);
        var root = new WithBlockStatement(FrameFragments.Ref(origin, 50), HandBuiltModel.Block(), new LocalVariable("c", cursor))
        {
            DeclarationNode = HandBuiltModel.Node(37),
        };

        AssertSite(model.Analyze(new RefStructPositionAnalyzer(), root), "MIST0646");
    }

    [Fact]
    public void AnOrdinaryContextInstallationIsAdmitted()
    {
        var integer = model.Type("Int32");
        var root = new WithBlockStatement(HandBuiltModel.Literal(integer), HandBuiltModel.Block(), new LocalVariable("i", integer))
        {
            DeclarationNode = HandBuiltModel.Node(37),
        };

        Assert.Empty(model.Analyze(new RefStructPositionAnalyzer(), root));
    }

    [Fact]
    public void ARefStructInAnInterpolationHoleIsRefusedAtTheHole()
    {
        var text = model.Type("String");
        var root = new InterpolatedStringExpression(
            HandBuiltModel.Node(), [new InterpolatedStringText("a "), new InterpolatedStringHole(HandBuiltModel.Literal(cursor, offset: 37)),
                new InterpolatedStringHole(HandBuiltModel.Literal(text, offset: 50))], text);

        AssertSite(model.Analyze(new RefStructPositionAnalyzer(), new ExpressionStatement(root)), "MIST0250");
    }

    [Theory]
    [InlineData("nested")]
    [InlineData("alias")]
    [InlineData("inherited")]
    [InlineData("derived-abstract")]
    public void ARefStructFillingAConformersTypeSlotIsRefusedOnce(string shape)
    {
        var fragment = new DeclarationFragments();
        var sequence = fragment.Abstract("ISequence");
        sequence.TypeSlotsList.Add(new TypeSlot("Cursor", 0, sequence.Scope, sequence));
        var derived = fragment.Abstract("IDerived");
        derived.BaseAbstractTypes.Add(sequence);
        var parent = fragment.Class("Parent");
        var conformer = fragment.Class("Numbers");
        conformer.BaseAbstractTypes.Add(sequence);
        if(shape == "derived-abstract")
        {
            conformer.BaseAbstractTypes.Add(derived);
        }

        if(shape == "alias")
        {
            _ = fragment.Alias("Cursor", cursor, conformer);
        }
        else if(shape == "inherited")
        {
            conformer.BaseType = parent;
            parent.NestedTypes.Add(cursor);
        }
        else
        {
            conformer.NestedTypes.Add(cursor);
        }

        var diagnostic = Assert.Single(fragment.Run(new RefStructPositionAnalyzer()));

        Assert.Equal("MIST0244", diagnostic.Number.Value);
        Assert.Equal(11, diagnostic.Position().Start.Column);
    }

    [Fact]
    public void ARefStructNestedInATypeWithNoSlotToFillIsAdmitted()
    {
        var fragment = new DeclarationFragments();
        var numbers = fragment.Class("Numbers");
        numbers.BaseAbstractTypes.Add(fragment.Abstract("ISequence"));
        numbers.NestedTypes.Add(cursor);

        Assert.Empty(fragment.Run(new RefStructPositionAnalyzer()));
    }

    [Theory]
    [InlineData("class-property", "MIST0245")]
    [InlineData("ref-struct-static-field", "MIST0246")]
    [InlineData("ref-struct-static-auto-property", "MIST0246")]
    public void StorageOffTheStackIsRefusedAtItsDeclaration(string shape, string expected)
    {
        var fragment = new DeclarationFragments();
        MemberType container = shape.StartsWith("class", StringComparison.Ordinal) ? fragment.Class("Holder") : RefStruct(fragment);
        Declare(container, shape);

        AssertSite(fragment.Run(new RefStructPositionAnalyzer()), expected);
    }

    [Fact]
    public void ARefStructFieldOrComputedStaticPropertyOfARefStructIsAdmitted()
    {
        var fragment = new DeclarationFragments();
        var container = RefStruct(fragment);
        Declare(container, "instance-field");
        Declare(container, "static-computed-property");

        Assert.Empty(fragment.Run(new RefStructPositionAnalyzer()));
    }

    [Fact]
    public void ARefStructBoundToAnAbstractItImplementsIsRefusedAsBoxing()
    {
        var thing = new AbstractType("IThing", "Probe", new Scope(null), null, null);
        cursor.BaseAbstractTypes.Add(thing);
        var root = new LocalDeclarationStatement(new LocalVariable("t", thing), HandBuiltModel.Literal(cursor, offset: 37));

        AssertSite(model.Analyze(new AssignabilityAnalyzer(), root), "MIST0250");
    }

    [Fact]
    public void ARefStructCastToAnAbstractItImplementsIsRefusedAsBoxing()
    {
        var thing = new AbstractType("IThing", "Probe", new Scope(null), null, null);
        cursor.BaseAbstractTypes.Add(thing);
        var root = new CastExpression(HandBuiltModel.Node(37), HandBuiltModel.Literal(cursor), thing, [], thing);

        AssertSite(model.Analyze(new CastAnalyzer(), root), "MIST0250");
    }

    [Theory]
    [InlineData("is")]
    [InlineData("negated-is")]
    [InlineData("switch-arm")]
    public void ARefStructTypeTestedAgainstAnAbstractItImplementsIsRefusedAsBoxing(string shape)
    {
        var thing = new AbstractType("IThing", "Probe", new Scope(null), null, null);
        cursor.BaseAbstractTypes.Add(thing);
        var boolean = model.Type("Boolean");
        Pattern test = new TypeTestPattern(HandBuiltModel.Node(37), thing, new LocalVariable("t", thing));
        Expression root = shape switch
        {
            "is" => new IsPatternExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(cursor), test, boolean),
            "negated-is" => new IsPatternExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(cursor), new NegatedPattern(HandBuiltModel.Node(), cursor, test), boolean),
            _ => new SwitchExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(cursor), [new SwitchArm(HandBuiltModel.Node(), test, null, HandBuiltModel.Literal(boolean))], boolean),
        };

        AssertSite(model.Analyze(new RefStructPositionAnalyzer(), new ExpressionStatement(root)), "MIST0250");
    }

    [Fact]
    public void ARefStructTypeTestedAgainstItsOwnTypeIsAdmitted()
    {
        var test = new TypeTestPattern(HandBuiltModel.Node(37), cursor, new LocalVariable("c", cursor));
        var root = new IsPatternExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(cursor), test, model.Type("Boolean"));

        Assert.Empty(model.Analyze(new RefStructPositionAnalyzer(), new ExpressionStatement(root)));
    }

    [Fact]
    public void ARefStructBoundToItsOwnTypeIsAdmitted()
    {
        var root = new LocalDeclarationStatement(new LocalVariable("c", cursor), HandBuiltModel.Literal(cursor, offset: 37));

        Assert.Empty(model.Analyze(new AssignabilityAnalyzer(), root));
    }

    [Theory]
    [InlineData(false, "optional abstract", "MIST0250")]
    [InlineData(true, "optional abstract", "MIST0250")]
    [InlineData(false, "union", "MIST0250")]
    [InlineData(true, "union", "MIST0250")]
    [InlineData(false, "type parameter", "MIST0244")]
    [InlineData(true, "type parameter", "MIST0244")]
    [InlineData(false, "base", null)]
    [InlineData(true, "base", null)]
    [InlineData(false, "itself", null)]
    public void AnExtensionCalledOnARefStructIsRefusedWhereItsReceiverCannotHoldOne(bool isProperty, string extended, string? expected)
    {
        var thing = new AbstractType("IThing", "Probe", new Scope(null), null, null);
        var root = HandBuiltModel.Struct("Root");
        cursor.BaseAbstractTypes.Add(thing);
        cursor.BaseType = root;
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null)
        {
            ResolvedReceiverType = extended switch
            {
                "optional abstract" => model.Interner.GetOrCreateUnionType([thing, model.Type("Void")]),
                "union" => model.Interner.GetOrCreateUnionType([thing, model.Type("Int32")]),
                "type parameter" => parameter,
                "base" => root,
                _ => cursor,
            },
        };
        if(extended == "type parameter")
        {
            block.TypeParametersList.Add(parameter);
        }

        var diagnostics = model.Analyze(new RefStructPositionAnalyzer(), new ExpressionStatement(Extension(block, isProperty)));

        if(expected is null)
        {
            Assert.Empty(diagnostics);
            return;
        }

        AssertSite(diagnostics, expected);
    }

    private Expression Extension(ExtensionBlock block, bool isProperty)
    {
        var (node, integer, receiver) = (HandBuiltModel.Node(37), model.Type("Int32"), HandBuiltModel.Literal(cursor));
        var closing = TypeSubstitution.ForParameters(block.TypeParametersList, [.. block.TypeParametersList.Select(_ => cursor)]);

        if(isProperty)
        {
            return new ExtensionPropertyAccessExpression(node, receiver, new Property("One", integer, DeclarationFragments.Public), "Carrier", integer)
            {
                Block = block,
                BlockClosing = closing,
            };
        }

        var method = new Method("One", integer, [], DeclarationFragments.Public) { DeclaringBlock = block, BlockClosing = closing };
        return new InvocationExpression(node, new MemberAccessExpression(node, receiver, "One", integer), [], integer, method, []);
    }

    private Expression Literal(string shape, bool isTargetTyped, int offset = 37)
    {
        var integer = model.Type("Int32");
        return shape == "tuple"
            ? new TupleLiteralExpression(
                HandBuiltModel.Node(offset), [HandBuiltModel.Literal(cursor), HandBuiltModel.Literal(integer)], [null, null],
                model.Interner.GetOrCreateTupleType([cursor, integer]))
            { IsTargetTyped = isTargetTyped }
            : new ArrayLiteralExpression(
                HandBuiltModel.Node(offset), cursor, [HandBuiltModel.Literal(cursor)],
                model.Interner.GetOrCreateConstructedType(model.Type("Array<,>"), [cursor]))
            { IsTargetTyped = isTargetTyped };
    }

    private static StructType RefStruct(DeclarationFragments fragment)
    {
        var type = new StructType("Lease", "Refusal", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { IsRef = true },
        };
        fragment.Types.Add(type);
        return type;
    }

    private void Declare(MemberType container, string shape)
    {
        var isStatic = shape.Contains("static", StringComparison.Ordinal);
        var modifiers = DeclarationFragments.Public with { IsStatic = isStatic };

        if(shape.Contains("field", StringComparison.Ordinal))
        {
            ((ConcreteType)container).FieldsList.Add(new Field("Data", cursor, OwnershipKind.Unrestricted, modifiers)
            {
                DeclaringType = container,
                DeclarationNode = HandBuiltModel.Node(37),
            });
            return;
        }

        container.PropertiesList.Add(new Property("Data", cursor, modifiers)
        {
            DeclaringType = container,
            DeclarationNode = HandBuiltModel.Node(37),
            Getter = shape.Contains("computed", StringComparison.Ordinal) ? null : new PropertyAccessor { IsAuto = true },
        });
    }

    private static void AssertSite(IReadOnlyList<Diagnostic> diagnostics, string expected)
    {
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(expected, diagnostic.Number.Value);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }
}