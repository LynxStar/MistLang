using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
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
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirement 2 over hand-built bodies: each hand-out of an Owned_Value as a Shared_Reference is one
/// report, across every ownership rule, and the refused hand-out leaves its source as it was (2.4).
/// </summary>
[Trait("Tier", "2")]
public sealed class HandOutRefusalTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly AbstractType shape = new("IShape", "Probe", new Scope(null), null, null);
    private readonly AbstractType greeting = new("IGreeting", "Probe", new Scope(null), null, null);
    private readonly Method describe;
    private readonly Method stash;
    private readonly Method keep;
    private readonly Method area;

    public HandOutRefusalTests()
    {
        f.Engine.BaseAbstractTypes.Add(shape);
        f.Engine.BaseAbstractTypes.Add(greeting);
        describe = new Method("Describe", f.Int32, [], DeclarationFragments.Public) { DeclaringType = greeting, Body = HandBuiltModel.Block() };
        greeting.MethodsList.Add(describe);
        area = f.Method(f.Engine, "Area", ThisTier.ReadonlyRef);
        stash = Static("Stash", f.Int32, Declared("s", shape, OwnershipKind.Unrestricted));
        keep = Static("Keep", f.Void, Declared("e", f.Engine, OwnershipKind.Owned));
    }

    [Theory]
    [InlineData("declaration")]
    [InlineData("argument")]
    [InlineData("return")]
    [InlineData("cast")]
    [InlineData("as")]
    [InlineData("pattern")]
    [InlineData("switch arm")]
    [InlineData("method group")]
    [InlineData("anonymous object")]
    [InlineData("extension of unknown")]
    [InlineData("tuple")]
    [InlineData("operator operand")]
    [InlineData("result payload")]
    [InlineData("property pattern")]
    [InlineData("coalescing left side")]
    [InlineData("user conversion operand")]
    [InlineData("extension property of an abstract type")]
    [InlineData("argument of a specialized extension member")]
    [InlineData("initializer entry")]
    public void AnOwnedValueHandedOutAsASharedReferenceIsReportedAsAHandOut(string site)
    {
        var e = Written("e", f.Engine, OwnershipKind.Owned);
        var look = Static("Look", f.Void, Declared("e", f.Engine, OwnershipKind.Frozen));
        var body = HandBuiltModel.Block(
            Declare(e, New(f.Engine)), HandOut(site, Ref(e, 37)), Run(CallOn(Ref(e), f.Rev)), Run(Pass(look, Ref(e))), Run(Pass(keep, Ref(e))));

        var found = AllOwnershipRules(body);
        var diagnostic = Assert.Single(found, reported => reported.Number.Value == "MIST0486");

        Assert.Equal(site == "result payload" ? ["MIST0227", "MIST0486"] : ["MIST0486"], found.Select(reported => reported.Number.Value).Order());
        Assert.Contains(site == "tuple" ? "this value" : "'e'", diagnostic.Message);
    }

    [Fact]
    public void ALeaseHandedOutIsRefusedAsTheHandOutAndNotAgainAsAnEscape()
    {
        var b = Bound(Declared("b", f.Engine, OwnershipKind.Borrowed));
        var body = HandBuiltModel.Block(Run(Pass(stash, Conversion(Ref(b, 37), shape))));

        var diagnostic = Assert.Single(AllOwnershipRules(body));

        Assert.Equal("MIST0486", diagnostic.Number.Value);
    }

    [Fact]
    public void AValueOfAnOwnedTypeStaysWhereItsOwnTypeIsExpected()
    {
        var e = Written("e", f.Engine, OwnershipKind.Owned);
        var x = new LocalVariable("x", f.Engine);
        var take = Static("Look", f.Void, Declared("e", f.Engine, OwnershipKind.Frozen));
        var body = HandBuiltModel.Block(
            Declare(e, New(f.Engine)),
            Run(new IsPatternExpression(HandBuiltModel.Node(), Ref(e), new TypeTestPattern(HandBuiltModel.Node(), f.Engine, x), f.Int32)),
            Run(Pass(take, Ref(e))),
            Run(Pass(stash, Conversion(new LiteralExpression(HandBuiltModel.Node(), 1, f.Int32), shape))));

        Assert.Empty(AllOwnershipRules(body));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void OnlyADotNetCalleeTakesWhatItIsGivenWhateverItsParameterLacks(bool projected, bool refused)
    {
        var e = Written("e", f.Engine, OwnershipKind.Owned);
        var callee = Static("WriteLine", f.Void, Parameter("value", shape, OwnershipKind.Unrestricted));
        var native = projected ? new Method(callee.Name, f.Void, [.. callee.ParametersList], callee.Modifiers with { IsClrProjected = true }) : callee;
        var body = HandBuiltModel.Block(Declare(e, New(f.Engine)), Run(Pass(native, Conversion(Ref(e, 37), shape))));

        Assert.Equal(refused ? ["MIST0486"] : [], f.Model.Analyze(new HandOutAnalyzer(), body).Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData(false, new string[0])]
    [InlineData(true, new[] { "MIST0486" })]
    public void AnOwnedValueInAMistValuePackMeetsTheTypeItsElementIsClosedWith(bool closedShared, string[] expected)
    {
        var e = Written("e", f.Engine, OwnershipKind.Owned);
        var count = Static("Count", f.Int32);
        var pack = new TypeParameter("TArgs", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed };
        count.TypeParametersList.Add(pack);
        count.ParametersList.Add(new Parameter("args", new TupleType([new SpreadType(pack)]), default) { IsFlattened = true });
        var element = closedShared ? (IMistType)shape : f.Engine;
        var call = new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), count), [Ref(e, 37), HandBuiltModel.Literal(f.Int32, 2)], f.Int32, count, [new TupleType([element, f.Int32])]);
        var body = HandBuiltModel.Block(Declare(e, New(f.Engine)), Run(call));

        Assert.Equal(expected, AllOwnershipRules(body).Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData("this passed")]
    [InlineData("implicit default")]
    [InlineData("method group of this")]
    [InlineData("local function reading this, as a function value")]
    [InlineData("local function reading this, returned")]
    public void ThisOfAnOwnedValueIsNeverASharedReference(string site)
    {
        var self = This(f.Engine);
        var function = f.Model.Interner.GetOrCreateFunctionType([], f.Int32);
        var look = LocalFunction(Access(This(f.Engine), f.Rpm));
        Statement statement = site switch
        {
            "this passed" => Run(Pass(stash, Conversion(self, shape))),
            "implicit default" => Run(new InvocationExpression(
                HandBuiltModel.Node(37), new MethodReferenceExpression(HandBuiltModel.Node(), describe), [], f.Int32, describe, [])),
            "method group of this" => Run(new FunctionReferenceExpression(HandBuiltModel.Node(37), null, area, function)),
            "local function reading this, as a function value" => Declare(new LocalVariable("g", function), new FunctionReferenceExpression(HandBuiltModel.Node(37), null, look.Function, function)),
            _ => new ReturnStatement(new FunctionReferenceExpression(HandBuiltModel.Node(37), null, look.Function, function), function),
        };
        var member = f.Body(f.Engine, "Use", ThisTier.Owned, look, statement, Run(Pass(keep, This(f.Engine))));

        var diagnostic = Assert.Single(AllOwnershipRules(member.Body!, f.Engine, member));

        Assert.Equal("MIST0486", diagnostic.Number.Value);
        Assert.Contains("'this'", diagnostic.Message);
    }

    [Theory]
    [InlineData("a static method")]
    [InlineData("a local function that never reaches this")]
    public void AFunctionValueThatBindsNoThisHandsNothingOut(string target)
    {
        var function = f.Model.Interner.GetOrCreateFunctionType([], f.Int32);
        var plain = LocalFunction(new LiteralExpression(HandBuiltModel.Node(), 1, f.Int32));
        var method = target == "a static method" ? Static("Make", f.Int32) : plain.Function;
        var member = f.Body(f.Engine, "Use", ThisTier.Borrowed, plain, Declare(new LocalVariable("g", function), new FunctionReferenceExpression(HandBuiltModel.Node(37), null, method, function)));

        Assert.Empty(f.Model.Analyze(new HandOutAnalyzer(), member.Body, owner: f.Engine, member: member));
    }

    [Theory]
    [InlineData("unknown", true)]
    [InlineData("Engine?", false)]
    public void APatternNarrowingToAnOwnedValueNeedsAnOwnedOperand(string operand, bool refused)
    {
        var type = operand == "unknown" ? UnknownType.Instance : f.Model.Interner.GetOrCreateUnionType([f.Engine, f.Void]);
        var o = Bound(Declared("o", type, operand == "unknown" ? OwnershipKind.Unrestricted : OwnershipKind.Borrowed));
        var test = new IsPatternExpression(HandBuiltModel.Node(), Ref(o, 37), new TypeTestPattern(HandBuiltModel.Node(), f.Engine, new LocalVariable("x", f.Engine)), f.Int32);

        var found = f.Model.Analyze(new HandOutAnalyzer(), HandBuiltModel.Block(Run(test)));

        Assert.Equal(refused ? ["MIST0566"] : [], found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Fact]
    public void AnOwnedValueStoredIntoAnOrdinaryHoldersFieldIsRefusedAtTheStore()
    {
        var holder = Class("Shelf", default);
        var last = Hold(holder, "Last", shape);
        var e = Written("e", f.Engine, OwnershipKind.Owned);
        var store = Assign(Access(New(holder), last), Conversion(Ref(e, 37), shape));
        var body = HandBuiltModel.Block(Declare(e, New(f.Engine)), Run(store), Run(Pass(keep, Ref(e))));

        Assert.Equal("MIST0486", Assert.Single(AllOwnershipRules(body)).Number.Value);
    }

    [Fact]
    public void AStoreIntoAFieldTheFieldRulesRefuseLeavesTheValueOwnedAndIsNotReportedAgain()
    {
        var garage = Class("Garage", default);
        var main = Hold(garage, "Main", f.Engine);
        var e = Written("e", f.Engine, OwnershipKind.Owned);
        var body = HandBuiltModel.Block(Declare(e, New(f.Engine)), Run(Assign(Access(New(garage), main), Ref(e, 37))), Run(Pass(keep, Ref(e))));

        Assert.Empty(AllOwnershipRules(body));
    }

    [Theory]
    [InlineData("an owned local")]
    [InlineData("an inferred local")]
    [InlineData("a linear local")]
    [InlineData("an optional of a linear value")]
    [InlineData("a lease alias")]
    [InlineData("a lease alias in a local function")]
    public void AClosureNeverCapturesAnOwnedValueAndReportsEachLocalOnce(string captured)
    {
        var x = Bound(Declared("x", f.Engine, OwnershipKind.Borrowed));
        var (local, initializer) = captured switch
        {
            "an owned local" => (Written("e", f.Engine, OwnershipKind.Owned), (Expression)New(f.Engine)),
            "an inferred local" => (Local("e", f.Engine, infers: true), New(f.Engine)),
            "a linear local" => (Local("e", f.Ticket), New(f.Ticket)),
            "an optional of a linear value" => (Local("e", f.Model.Interner.GetOrCreateUnionType([f.Ticket, f.Void])), Conversion(New(f.Ticket), f.Model.Interner.GetOrCreateUnionType([f.Ticket, f.Void]))),
            _ => (Local("e", f.Engine, infers: true), Ref(x)),
        };
        var twice = new BinaryExpression(HandBuiltModel.Node(), Ref(local, 37), BinaryOperatorKind.Equal, Ref(local, 41), f.Int32);
        Statement closure = captured == "a lease alias in a local function" ? LocalFunction(twice) : Run(Closure(twice));
        var body = HandBuiltModel.Block(Declare(local, initializer), closure, Run(Ref(local)));

        var diagnostic = Assert.Single(AllOwnershipRules(body));

        Assert.Equal("MIST0269", diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Theory]
    [InlineData("an owned local passed to a nested call of a lift")]
    [InlineData("an owned local an async block moves")]
    [InlineData("a readonly ref of an owned value an async block hands out")]
    public void ATaskBodyUsesAnOwnedValueOfItsEnclosingScopeOnlyAsAnOperandItsTaskLends(string captured)
    {
        var measure = Static("Measure", f.Int32, Declared("e", f.Engine, OwnershipKind.Borrowed));
        var pick = new Method("Pick", f.Engine, [Declared("e", f.Engine, OwnershipKind.Borrowed)], new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Public })
        {
            ReturnOwnership = OwnershipKind.Owned,
        };
        var owned = Written("e", f.Engine, OwnershipKind.Owned);
        var lent = new LocalVariable("e", f.Engine) { IsRef = true, IsReadonly = true, Parameter = Declared("e", f.Engine, OwnershipKind.Unrestricted, isRef: true) };
        Statement task = captured switch
        {
            "an owned local passed to a nested call of a lift" => Run(new AsyncExpression(HandBuiltModel.Node(), Pass(keep, Pass(pick, Ref(owned, 37))), f.Int32, isLift: true)),
            "an owned local an async block moves" => Run(new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(Run(Pass(keep, Ref(owned, 37)))), f.Int32, false)),
            _ => Run(new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(Run(Pass(stash, Conversion(Ref(lent, 37), shape)))), f.Int32, false)),
        };
        var read = Static("Read", f.Void, Declared("e", f.Engine, OwnershipKind.Unrestricted, isRef: true));
        var body = captured.StartsWith("an owned", StringComparison.Ordinal)
            ? HandBuiltModel.Block(Declare(owned, New(f.Engine)), task, Run(Pass(measure, Ref(owned))))
            : HandBuiltModel.Block(task, Run(Pass(read, Ref(lent))));

        var found = AllOwnershipRules(body);

        Assert.Equal(captured.StartsWith("an owned", StringComparison.Ordinal) ? ["MIST0269"] : ["MIST0486", "MIST0269"], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [InlineData("an owned local a lift lends")]
    [InlineData("an owned local an async block lends")]
    public void ATaskBodyLendsAnOwnedValueOfItsEnclosingScopeUntilItsTaskCompletes(string captured)
    {
        var measure = Static("Measure", f.Int32, Declared("e", f.Engine, OwnershipKind.Borrowed));
        var owned = Written("e", f.Engine, OwnershipKind.Owned);
        Statement task = captured == "an owned local a lift lends"
            ? Run(new AsyncExpression(HandBuiltModel.Node(), Pass(measure, Ref(owned)), f.Int32, isLift: true))
            : Run(new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(Run(Pass(measure, Ref(owned)))), f.Int32, false));
        var body = HandBuiltModel.Block(Declare(owned, New(f.Engine)), task, Run(Pass(keep, Ref(owned, 37))));

        var found = AllOwnershipRules(body);

        Assert.Equal(3, found.Count);
        Assert.All(found, diagnostic => Assert.Equal(("MIST0229", 37), (diagnostic.Number.Value, Assert.IsType<SourceRange>(diagnostic.Location).Offset)));
    }

    [Theory]
    [InlineData("lambda", true)]
    [InlineData("lambda through a local function", true)]
    [InlineData("local function", false)]
    public void OnlyALocalFunctionMayReachThisOfAnOwnedValue(string closure, bool refused)
    {
        var read = Access(This(f.Engine), f.Rpm);
        var look = new Method("Look", f.Int32, [], DeclarationFragments.Public) { Body = HandBuiltModel.Block(new ReturnStatement(read, f.Int32)) };
        var local = new LocalFunctionStatement(look, []);
        Statement statement = closure switch
        {
            "lambda" => Run(Closure(read)),
            "lambda through a local function" => Run(Closure(Pass(look))),
            _ => Run(Pass(look)),
        };
        var member = f.Body(f.Engine, "Use", ThisTier.ReadonlyRef, local, statement);

        var found = f.Model.Analyze(new EscapeAnalyzer(), member.Body, owner: f.Engine, member: member);

        Assert.Equal(refused ? ["MIST0269"] : [], found.Select(diagnostic => diagnostic.Number.Value));
    }

    private LocalFunctionStatement LocalFunction(Expression result)
    {
        return new LocalFunctionStatement(new Method("Look", f.Int32, [], DeclarationFragments.Public) { Body = HandBuiltModel.Block(new ReturnStatement(result, f.Int32)) }, []);
    }

    private LambdaExpression Closure(Expression result)
    {
        return new LambdaExpression(HandBuiltModel.Node(), [], result, null, false, f.Model.Interner.GetOrCreateFunctionType([], result.Type));
    }

    private Statement HandOut(string site, LocalReferenceExpression e)
    {
        var s = new LocalVariable("s", shape);

        return site switch
        {
            "declaration" => Declare(s, Conversion(e, shape)),
            "argument" => Run(Pass(stash, Conversion(e, shape))),
            "return" => new IfStatement(new LiteralExpression(HandBuiltModel.Node(), true, f.Int32), HandBuiltModel.Block(new ReturnStatement(Conversion(e, shape), shape)), null),
            "initializer entry" => Run(Holder(Conversion(e, shape))),
            "cast" => Declare(s, new CastExpression(HandBuiltModel.Node(), e, shape, [], shape)),
            "as" => Declare(s, new AsExpression(HandBuiltModel.Node(), e, shape, AsConversionKind.Widening, null, shape)),
            "pattern" => Run(new IsPatternExpression(HandBuiltModel.Node(), e, new TypeTestPattern(HandBuiltModel.Node(), shape, s), f.Int32)),
            "switch arm" => Run(new SwitchExpression(HandBuiltModel.Node(), e,
                [new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), shape, s), null, new LiteralExpression(HandBuiltModel.Node(), 1, f.Int32))], f.Int32)),
            "method group" => Run(new FunctionReferenceExpression(HandBuiltModel.Node(), e, area, f.Model.Interner.GetOrCreateFunctionType([], f.Int32))),
            "anonymous object" => Run(new AnonymousObjectExpression(HandBuiltModel.Node(), [e], new AnonymousType(["E"], [f.Engine]))),
            "extension of unknown" => Run(CallOn(e, new Method("ToString", f.Int32, [], DeclarationFragments.Public)
            {
                DeclaringBlock = new ExtensionBlock("self", "Standard", new Scope(null), null) { ResolvedReceiverType = UnknownType.Instance },
                Body = HandBuiltModel.Block(),
            })),
            "tuple" => Declare(new LocalVariable("t", Tuple(shape, f.Int32)), Literal(Tuple(f.Engine, f.Int32), e, new LiteralExpression(HandBuiltModel.Node(), 1, f.Int32))),
            "result payload" => Payload(e),
            "property pattern" => Run(new IsPatternExpression(HandBuiltModel.Node(), e, new PropertyPattern(HandBuiltModel.Node(), shape, [], s), f.Int32)),
            "coalescing left side" => Declare(s, new CoalesceExpression(HandBuiltModel.Node(), e, Ref(Bound(Declared("other", shape, OwnershipKind.Unrestricted))), shape)),
            "user conversion operand" => Declare(new LocalVariable("n", f.Int32), Converted(e)),
            "extension property of an abstract type" => Run(new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), e, new Property("Size", f.Int32, DeclarationFragments.Public), "ShapeExtensions", f.Int32)
            {
                Block = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = shape },
            }),
            "argument of a specialized extension member" => Run(Pass(Specialized(), Conversion(e, shape))),
            _ => Run(Operand(e)),
        };
    }

    private LocalDeclarationStatement Payload(Expression e)
    {
        var result = f.Model.Interner.GetOrCreateConstructedType(f.Model.Type("Result<,>"), [shape, f.Int32]);

        return Declare(new LocalVariable("r", result), new ResultConstructionExpression(HandBuiltModel.Node(), e, result, ResultCase.Success));
    }

    private ImplicitConversionExpression Converted(Expression e)
    {
        var measure = new CastOperator(f.Int32, Declared("value", shape, OwnershipKind.Unrestricted), true, DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = f.Counter };

        return new ImplicitConversionExpression(HandBuiltModel.Node(), e, f.Int32, [new ConversionFunction(measure, shape, f.Int32)]);
    }

    private Method Specialized()
    {
        var declared = new Method("Put", f.Int32, [Declared("s", shape, OwnershipKind.Unrestricted)], DeclarationFragments.Public with { IsStatic = true }) { Body = HandBuiltModel.Block() };

        return new Method("Put", f.Int32, [new Parameter("s", shape)], DeclarationFragments.Public with { IsStatic = true }) { SourceDeclaration = declared };
    }

    private static InvocationExpression Pass(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }

    private BinaryExpression Operand(Expression e)
    {
        var plus = new Operator(OperatorKind.Plus, f.Int32, [Declared("left", shape, OwnershipKind.Unrestricted), Declared("right", f.Int32, OwnershipKind.Unrestricted)],
            DeclarationFragments.Public with { IsStatic = true })
        { DeclaringType = f.Counter };

        return new BinaryExpression(HandBuiltModel.Node(), e, BinaryOperatorKind.Add, new LiteralExpression(HandBuiltModel.Node(), 1, f.Int32), f.Int32) { Operator = plus };
    }

    private IReadOnlyList<Diagnostic> AllOwnershipRules(Block body, MistType? owner = null, object? member = null)
    {
        return
        [
            .. f.Model.Analyze(new OwnershipAnalyzer(), body, owner: owner, member: member), .. f.Model.Analyze(new HandOutAnalyzer(), body, owner: owner, member: member),
            .. f.Model.Analyze(new TierAnalyzer(), body, owner: owner, member: member), .. f.Model.Analyze(new EscapeAnalyzer(), body, owner: owner, member: member),
            .. f.Model.Analyze(new ClrBoundaryAnalyzer(), body, owner: owner, member: member),
        ];
    }

    private NewExpression Holder(Expression value)
    {
        var holder = Class("Shelf", default);
        var held = Hold(holder, "S", shape);

        return new NewExpression(HandBuiltModel.Node(), holder, [], null, [new ObjectInitializerAssignment(HandBuiltModel.Node(), "S", value, shape, member: new FieldResult(held, holder, []))], []);
    }

    private static ImplicitConversionExpression Conversion(Expression value, IMistType to)
    {
        return new ImplicitConversionExpression(value.Node, value, to, []);
    }

    private static Parameter Declared(string name, IMistType type, OwnershipKind ownership, bool isRef = false)
    {
        return new Parameter(name, type, new ParameterModifier(isRef, isRef, ownership)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(37) };
    }

    private static LocalVariable Written(string name, IMistType type, OwnershipKind ownership)
    {
        return new LocalVariable(name, type) { Ownership = ownership, WrittenOwnership = ownership, DeclarationNode = HandBuiltModel.Node(37) };
    }
}