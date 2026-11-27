using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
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
    public void AnOwnedValueHandedOutAsASharedReferenceIsOneReportAndStaysLive(string site)
    {
        var e = Written("e", f.Engine, OwnershipKind.Owned);
        var body = HandBuiltModel.Block(Declare(e, New(f.Engine)), HandOut(site, Ref(e, 37)), Run(Pass(keep, Ref(e))));

        var diagnostic = Assert.Single(AllOwnershipRules(body));

        Assert.Equal("MIST0486", diagnostic.Number.Value);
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

    [Fact]
    public void ANetParameterKeepsItsOwnHandling()
    {
        var e = Written("e", f.Engine, OwnershipKind.Owned);
        var native = Static("WriteLine", f.Void, Parameter("value", shape, OwnershipKind.Unrestricted));
        var body = HandBuiltModel.Block(Declare(e, New(f.Engine)), Run(Pass(native, Conversion(Ref(e, 37), shape))));

        Assert.Empty(f.Model.Analyze(new HandOutAnalyzer(), body));
    }

    [Theory]
    [InlineData("this passed")]
    [InlineData("implicit default")]
    [InlineData("method group of this")]
    public void ThisOfAnOwnedValueIsNeverASharedReference(string site)
    {
        var self = This(f.Engine);
        Statement statement = site switch
        {
            "this passed" => Run(Pass(stash, Conversion(self, shape))),
            "implicit default" => Run(new InvocationExpression(
                HandBuiltModel.Node(37), new MethodReferenceExpression(HandBuiltModel.Node(), describe), [], f.Int32, describe, [])),
            _ => Run(new FunctionReferenceExpression(HandBuiltModel.Node(37), null, area, f.Model.Interner.GetOrCreateFunctionType([], f.Int32))),
        };
        var member = f.Body(f.Engine, "Use", ThisTier.Borrowed, statement);

        var diagnostic = Assert.Single(f.Model.Analyze(new HandOutAnalyzer(), member.Body, owner: f.Engine, member: member));

        Assert.Equal("MIST0486", diagnostic.Number.Value);
        Assert.Contains("'this'", diagnostic.Message);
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
        var body = HandBuiltModel.Block(Declare(local, initializer), Run(Closure(twice)));

        var diagnostic = Assert.Single(AllOwnershipRules(body));

        Assert.Equal("MIST0269", diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Fact]
    public void ATaskBodyNeverUsesAnOwnedValueOfItsEnclosingScope()
    {
        var e = Written("e", f.Engine, OwnershipKind.Owned);
        var measure = Static("Measure", f.Int32, Declared("e", f.Engine, OwnershipKind.Borrowed));
        var lifted = new AsyncExpression(HandBuiltModel.Node(), Pass(measure, Ref(e, 37)), f.Int32, isLift: true);
        var body = HandBuiltModel.Block(Declare(e, New(f.Engine)), Run(lifted));

        Assert.Equal("MIST0269", Assert.Single(f.Model.Analyze(new EscapeAnalyzer(), body)).Number.Value);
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
            "return" => new ReturnStatement(Conversion(e, shape), shape),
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
            _ => Run(Operand(e)),
        };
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

    private IReadOnlyList<Diagnostic> AllOwnershipRules(Block body)
    {
        return
        [
            .. f.Model.Analyze(new OwnershipAnalyzer(), body), .. f.Model.Analyze(new HandOutAnalyzer(), body),
            .. f.Model.Analyze(new TierAnalyzer(), body), .. f.Model.Analyze(new EscapeAnalyzer(), body),
        ];
    }

    private static ImplicitConversionExpression Conversion(Expression value, IMistType to)
    {
        return new ImplicitConversionExpression(value.Node, value, to, []);
    }

    private static Parameter Declared(string name, IMistType type, OwnershipKind ownership)
    {
        return new Parameter(name, type, new ParameterModifier(false, false, ownership)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(37) };
    }

    private static LocalVariable Written(string name, IMistType type, OwnershipKind ownership)
    {
        return new LocalVariable(name, type) { Ownership = ownership, WrittenOwnership = ownership, DeclarationNode = HandBuiltModel.Node(37) };
    }
}