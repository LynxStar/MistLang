using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class AssignabilitySiteTests
{
    [Theory]
    [InlineData("local-initializer")]
    [InlineData("assignment")]
    [InlineData("coalescing-assignment")]
    [InlineData("return")]
    [InlineData("void-body-return")]
    [InlineData("exit-code-return")]
    [InlineData("argument")]
    [InlineData("constructor-argument")]
    [InlineData("object-initializer")]
    [InlineData("collection-element")]
    [InlineData("index")]
    [InlineData("slot-borrow-argument")]
    [InlineData("default-override")]
    [InlineData("projected-argument")]
    [InlineData("projected-constructor-argument")]
    [InlineData("projected-index")]
    [InlineData("coalesce")]
    [InlineData("switch-arm")]
    [InlineData("array-element")]
    [InlineData("lambda-result")]
    [InlineData("lambda-return")]
    [InlineData("foreach-element")]
    [InlineData("deconstruction-element")]
    [InlineData("enum-value")]
    [InlineData("field-initializer")]
    [InlineData("property-initializer")]
    [InlineData("getter-expression")]
    [InlineData("getter-return")]
    [InlineData("indexer-getter-expression")]
    [InlineData("constructor-chain")]
    public void RefusalIsAtTheValueForEveryKindOfSlot(string site)
    {
        var input = new HandBuiltModel();
        var integer = input.Type("Int32");
        var text = input.Type("String");
        var value = HandBuiltModel.Literal(text, "bad", 37);
        var owner = HandBuiltModel.Class("Holder");
        var local = new LocalVariable("target", integer);
        var target = new LocalReferenceExpression(HandBuiltModel.Node(3), local);
        var optional = input.Interner.GetOrCreateUnionType([integer, input.Type("Void")]);
        var array = input.Interner.GetOrCreateConstructedType(input.Type("Array<,>"), [integer, input.Interner.GetOrCreateUnknownValue(integer)]);
        object? root;
        IReadOnlyList<MistType> declarations = [];

        switch(site)
        {
            case "local-initializer":
                root = new LocalDeclarationStatement(local, value);
                break;
            case "assignment":
                root = new AssignmentExpression(HandBuiltModel.Node(3), target, value, integer);
                break;
            case "coalescing-assignment":
                root = new AssignmentExpression(
                    HandBuiltModel.Node(3), new LocalReferenceExpression(HandBuiltModel.Node(3), new LocalVariable("held", optional)), value, integer, isCoalescing: true);
                break;
            case "return":
                root = new ReturnStatement(value, integer);
                break;
            case "void-body-return":
                root = new ReturnStatement(value, input.Type("Void"));
                break;
            case "exit-code-return":
                root = new ReturnStatement(value, integer) { IsExitCode = true };
                break;
            case "argument":
                root = new InvocationExpression(HandBuiltModel.Node(3), target, [value], integer, null, [integer]);
                break;
            case "constructor-argument":
                root = new NewExpression(HandBuiltModel.Node(3), owner, [value], null, [], [integer]);
                break;
            case "object-initializer":
                root = new NewExpression(HandBuiltModel.Node(3), owner, [], null,
                    [new ObjectInitializerAssignment(HandBuiltModel.Node(3), "Count", value, integer)], []);
                break;
            case "collection-element":
                var add = new Method("Add", input.Type("Void"), [new Parameter("item", integer)], default);
                root = new NewExpression(HandBuiltModel.Node(3), owner, [], null,
                    [new ObjectInitializerAssignment(HandBuiltModel.Node(3), null, value, null, add) { AddParameterTypes = [integer] }], []);
                break;
            case "index":
                root = new IndexExpression(HandBuiltModel.Node(3), target, value, integer) { ParameterType = integer };
                break;
            case "slot-borrow-argument":
                var borrowedRef = new ParameterModifier(false, true, OwnershipKind.Borrowed, ByRefDirection.Ref);
                var lend = new Method("Lend", integer, [new Parameter("slot", integer, borrowedRef)], default);
                var location = new LocalReferenceExpression(value.Node, new LocalVariable("slot", text));
                root = new InvocationExpression(HandBuiltModel.Node(3), target, [location], integer, lend, [integer]) { WrittenRef = [true] };
                break;
            case "default-override":
                owner.FieldsList.Add(new Field("Count", integer, default, default));
                owner.DefaultBlock = new DefaultBlock([new DefaultValueEntry("Count", value)], new DefaultBlockDeclarationNode());
                declarations = [owner];
                root = null;
                break;
            case "projected-argument":
                root = new InvocationExpression(HandBuiltModel.Node(3), target, [value], integer, Projected(integer), [integer]);
                break;
            case "projected-constructor-argument":
                root = new NewExpression(HandBuiltModel.Node(3), owner, [value], new Constructor("Holder", owner, [new Parameter("value", integer)], new MemberModifiers { IsClrProjected = true }), [], [integer]);
                break;
            case "projected-index":
                root = new IndexExpression(HandBuiltModel.Node(3), target, value, integer)
                {
                    ParameterType = integer,
                    Indexer = new Indexer(integer, [new Parameter("key", integer)], new MemberModifiers { IsClrProjected = true }),
                };
                break;
            case "coalesce":
                root = new CoalesceExpression(HandBuiltModel.Node(3), HandBuiltModel.Literal(optional), value, integer);
                break;
            case "switch-arm":
                root = new SwitchExpression(HandBuiltModel.Node(3), target,
                    [new SwitchArm(HandBuiltModel.Node(3), new CatchAllPattern(HandBuiltModel.Node(3), integer, null), null, value)], integer);
                break;
            case "array-element":
                root = new ArrayLiteralExpression(HandBuiltModel.Node(3), integer, [value], array);
                break;
            case "lambda-result":
                root = new LambdaExpression(HandBuiltModel.Node(3), [], value, null, false,
                    input.Interner.GetOrCreateFunctionType([], integer));
                break;
            case "lambda-return":
                root = new LambdaExpression(HandBuiltModel.Node(3), [], null,
                    HandBuiltModel.Block(new ReturnStatement(value, integer)), false,
                    input.Interner.GetOrCreateFunctionType([], integer));
                break;
            case "foreach-element":
                root = new ForEachStatement(new LocalVariable("each", text), HandBuiltModel.Literal(array, offset: 37), HandBuiltModel.Block());
                break;
            case "deconstruction-element":
                root = new TupleDeconstructionStatement([new LocalVariable("first", text)],
                    HandBuiltModel.Literal(input.Interner.GetOrCreateTupleType([integer]), offset: 37));
                break;
            case "enum-value":
                var enumeration = HandBuiltModel.Enum("Named", integer);
                enumeration.MembersList.Add(new EnumMember("A", false, value));
                declarations = [enumeration];
                root = null;
                break;
            case "field-initializer":
                owner.FieldsList.Add(new Field("Count", integer, default, default) { Initializer = value });
                declarations = [owner];
                root = null;
                break;
            case "property-initializer":
                owner.PropertiesList.Add(new Property("Count", integer, default) { Initializer = value });
                declarations = [owner];
                root = null;
                break;
            case "getter-expression":
                owner.PropertiesList.Add(new Property("Count", integer, default) { Getter = new PropertyAccessor { ExpressionBody = value } });
                declarations = [owner];
                root = null;
                break;
            case "getter-return":
                root = HandBuiltModel.Block(new ReturnStatement(value, integer));
                owner.PropertiesList.Add(new Property("Count", integer, default) { Getter = new PropertyAccessor { Body = (Block)root } });
                declarations = [owner];
                break;
            case "indexer-getter-expression":
                owner.IndexersList.Add(new Indexer(integer, [], default) { Getter = new PropertyAccessor { ExpressionBody = value } });
                declarations = [owner];
                root = null;
                break;
            case "constructor-chain":
                var constructor = new Constructor("Holder", owner, [], default) { ChainParameterTypes = [integer] };
                constructor.ChainArgumentsList.Add(value);
                owner.ConstructorsList.Add(constructor);
                declarations = [owner];
                root = null;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(site));
        }

        var findings = input.Analyze(new AssignabilityAnalyzer(), root, declarations);
        var diagnostic = Assert.Single(findings, finding => finding.Number.Value == "MIST0157");

        Assert.Equal(site == "slot-borrow-argument" ? ["MIST0157", "MIST0577"] : ["MIST0157"], findings.Select(finding => finding.Number.Value).Order());
        Assert.Equal("hand-built.mist", diagnostic.Location.Path);
        Assert.Equal(1, diagnostic.Position().Start.Line);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }

    [Theory]
    [InlineData("sequence", true)]
    [InlineData("element", true)]
    [InlineData("loop", false)]
    public void ACombinationIsNoSequenceAndItsLoopYieldsOnlyItsOwnEnum(string site, bool refused)
    {
        var input = new HandBuiltModel();
        var flags = HandBuiltModel.Enum("Access", input.Type("Int32"));
        flags.IsFlags = true;
        var value = HandBuiltModel.Literal(flags, offset: 37);
        var sequence = input.Interner.GetOrCreateConstructedType(new AbstractType("IEnumerable<>", "Standard", null, null, null), [flags]);
        Statement root = site == "sequence"
            ? new LocalDeclarationStatement(new LocalVariable("all", sequence), value)
            : new ForEachStatement(new LocalVariable("one", site == "loop" ? flags : input.Type("String")), value, HandBuiltModel.Block());

        var findings = input.Analyze(new AssignabilityAnalyzer(), root);

        Assert.Equal(refused ? [("MIST0157", 38)] : [], findings.Select(finding => (finding.Number.Value, finding.Position().Start.Column)));
    }

    [Theory]
    [InlineData("method", true)]
    [InlineData("lambda", true)]
    [InlineData("void-method", false)]
    [InlineData("unconstrained-lambda", false)]
    public void ABareReturnIsRefusedAtTheReturnWhereTheBodyProducesAValue(string body, bool refused)
    {
        var input = new HandBuiltModel();
        var integer = input.Type("Int32");
        IMistType? result = body switch
        {
            "void-method" => input.Type("Void"),
            "unconstrained-lambda" => null,
            _ => integer,
        };
        var block = HandBuiltModel.Block(new ReturnStatement(null, result) { Node = HandBuiltModel.Node(37) });
        object root = body.EndsWith("lambda", StringComparison.Ordinal)
            ? new LambdaExpression(HandBuiltModel.Node(3), [], null, block, false, input.Interner.GetOrCreateFunctionType([], result ?? input.Type("Void")))
            : block;

        var findings = input.Analyze(new AssignabilityAnalyzer(), root);

        Assert.Equal(refused ? [("MIST0689", 38)] : [], findings.Select(finding => (finding.Number.Value, finding.Position().Start.Column)));
    }

    [Theory]
    [InlineData("wider", true)]
    [InlineData("narrower", true)]
    [InlineData("identical", false)]
    public void ASlotBorrowLendsOnlyALocationDeclaredWithExactlyItsParameterType(string location, bool refused)
    {
        var h = new HandBuiltRefinements();
        var wide = h.Int;
        IMistType positive = h.Refine(wide, ComparisonKind.GreaterThan, 0L, "Positive");
        var (declared, parameterType) = location switch
        {
            "wider" => (wide, positive),
            "narrower" => (positive, wide),
            _ => (positive, positive),
        };
        var lent = HandBuiltRefinements.Local(declared, "count", 20);
        var modifier = new ParameterModifier(false, true, OwnershipKind.Borrowed, ByRefDirection.Ref);
        var lend = new Method("Lend", h.Int, [new Parameter("slot", parameterType, modifier)], new MemberModifiers { IsStatic = true });
        var call = new InvocationExpression(HandBuiltModel.Node(), h.Literal(0L), [lent], h.Int, lend, [parameterType]) { WrittenRef = [true] };

        var findings = h.Built.Analyze(new AssignabilityAnalyzer(), HandBuiltRefinements.Evaluate(call));

        Assert.Equal(refused ? [("MIST0577", 21)] : [], findings.Select(finding => (finding.Number.Value, finding.Position().Start.Column)));
    }

    [Theory]
    [InlineData(false, true, false, "MIST0157")]
    [InlineData(true, true, false, "MIST0157")]
    [InlineData(false, true, true, null)]
    [InlineData(true, true, true, null)]
    [InlineData(false, false, false, "MIST0157")]
    [InlineData(true, false, false, "MIST0157")]
    [InlineData(false, false, true, null)]
    [InlineData(true, false, true, null)]
    public void ReadonlyReferenceCallsCheckTheStorageType(bool projected, bool writtenRef, bool exact, string? expected)
    {
        var input = new HandBuiltModel();
        var integer = input.Type("Int32");
        var target = exact ? integer : input.Type("Int64");
        var location = new LocalReferenceExpression(HandBuiltModel.Node(20), new LocalVariable("value", integer));
        var modifier = new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.In);
        var method = new Method("Read", target, [new Parameter("value", target, modifier)], new MemberModifiers { IsClrProjected = projected });
        var call = new InvocationExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(integer), [location], target, method, [target])
        {
            WrittenRef = [writtenRef],
        };

        var findings = input.Analyze(new AssignabilityAnalyzer(), call);

        Assert.Equal(expected is null ? [] : [(expected, 21)], findings.Select(finding => (finding.Number.Value, finding.Position().Start.Column)));
    }

    [Fact]
    public void AnIncompatibleDeconstructionElementReportsAtItsDeclaredTarget()
    {
        var input = new HandBuiltModel();
        var type = input.Interner.GetOrCreateTupleType([input.Type("Int32")]);
        var local = new LocalVariable("first", input.Type("String")) { DeclarationNode = HandBuiltModel.Node(20) };
        var body = new TupleDeconstructionStatement([local], HandBuiltModel.Literal(type, offset: 37));

        var diagnostic = Assert.Single(input.Analyze(new AssignabilityAnalyzer(), body));

        Assert.Equal("MIST0157", diagnostic.Number.Value);
        Assert.Equal(21, diagnostic.Position().Start.Column);
    }

    [Fact]
    public void ATupleOfARefinementIsAdmittedWhereItsSlotHoldsTheBase()
    {
        var types = new HandBuiltRefinements();
        var small = types.Refine(types.Int, ComparisonKind.LessThan, 10L, "Small");
        var stored = HandBuiltRefinements.Local(types.Built.Interner.GetOrCreateTupleType([small, types.String]));
        var slot = types.Built.Interner.GetOrCreateTupleType([types.Int, types.String]);

        Assert.Empty(types.Built.Analyze(new AssignabilityAnalyzer(), HandBuiltRefinements.Need(stored, slot)));
    }

    [Fact]
    public void AnAmbiguousConversionReportsAtItsOriginalOperand()
    {
        var input = new AssignabilityTypes();
        var value = HandBuiltModel.Literal(input["Tally"], offset: 37);
        var tally = Assert.IsType<ClassType>(input["Tally"]);
        var converted = new ImplicitConversionExpression(value.Node, value, input["Double"],
            [.. tally.CastOperatorsList.Select(conversion => new ConversionFunction(conversion, tally, conversion.ReturnType))]);

        var diagnostic = Assert.Single(input.Model.Analyze(new AssignabilityAnalyzer(), converted));

        Assert.Equal("MIST0156", diagnostic.Number.Value);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }

    [Theory]
    [InlineData("unpaired-call")]
    [InlineData("elementless-params-call")]
    [InlineData("from-end-index")]
    [InlineData("failed-target")]
    public void ASlotTheAnalyzerDoesNotOwnRemainsSilent(string site)
    {
        var input = new HandBuiltModel();
        var integer = input.Type("Int32");
        var value = HandBuiltModel.Literal(input.Type("String"), "bad");
        var receiver = HandBuiltModel.Literal(integer);
        var parameter = new Parameter("value", integer) { IsFlattened = site == "elementless-params-call" };
        var method = new Method("Take", integer, [parameter], default);
        object root = site switch
        {
            "elementless-params-call" => new InvocationExpression(HandBuiltModel.Node(), receiver, [value], integer, method, [integer]),
            "unpaired-call" => new InvocationExpression(HandBuiltModel.Node(), receiver, [value], integer, method, []),
            "from-end-index" => new IndexExpression(HandBuiltModel.Node(), receiver, value, integer),
            "failed-target" => new AssignmentExpression(HandBuiltModel.Node(), new ErrorExpression(HandBuiltModel.Node()), value, integer),
            _ => throw new ArgumentOutOfRangeException(nameof(site)),
        };

        Assert.Empty(input.Analyze(new AssignabilityAnalyzer(), root));
    }

    [Fact]
    public void ASubstitutedRefinementIsDisplayedWithItsBoundBase()
    {
        var input = new AssignabilityTypes();
        var root = new LocalDeclarationStatement(new LocalVariable("named", input["Ne<String>"]), HandBuiltModel.Literal(input["Ne<Int32>"]));

        var diagnostic = Assert.Single(input.Model.Analyze(new AssignabilityAnalyzer(), root));

        Assert.Contains("'int' to 'string'", diagnostic.Message);
    }

    private static Method Projected(ClassType parameterType)
    {
        return new Method("Take", parameterType, [new Parameter("value", parameterType)], new MemberModifiers { IsClrProjected = true });
    }
}