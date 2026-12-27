using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

public sealed class GuardedIndexerTests
{
    private readonly FieldEffectFragments f = new();
    private readonly Property count;
    private readonly Indexer indexer;
    private readonly LocalReferenceExpression rack;
    private readonly LocalReferenceExpression alias;
    private readonly LocalReferenceExpression slot;

    public GuardedIndexerTests()
    {
        count = Counted(new FieldReferenceExpression(HandBuiltModel.Node(), f.Count));
        var bounds = new ConjunctionPattern(HandBuiltModel.Node(), f.H.Int,
            [f.H.Compare(f.H.Int, ComparisonKind.GreaterThanOrEqual, 0L), f.H.Compare(f.H.Int, ComparisonKind.LessThan, new PropertyReferenceExpression(HandBuiltModel.Node(), count))]);
        indexer = new Indexer(f.H.Int, [new Parameter("index", HandBuiltRefinements.RefinePattern(f.H.Int, bounds, null))], new MemberModifiers())
        {
            Getter = FieldEffectFragments.Accessor(f.Reads()),
            Setter = FieldEffectFragments.Accessor(f.Writes()),
            DeclaringType = f.Owner,
        };
        rack = HandBuiltRefinements.Local(f.Owner, "rack");
        alias = HandBuiltRefinements.Local(f.Owner, "alias");
        slot = HandBuiltRefinements.Local(f.H.Int, "slot");
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("nothing", null)]
    [InlineData("a call that writes no field", null)]
    [InlineData("a call that writes a field", "MIST0277")]
    [InlineData("a write through the indexer", "MIST0277")]
    [InlineData("a call that stores the object", "MIST0277")]
    [InlineData("a new object in the local", "MIST0277")]
    [InlineData("the object passed as an argument", "MIST0277")]
    [InlineData("a call on another object", null)]
    public void ACountGuardProvesAnIndexWhileTheObservationHolds(string between, string? expected)
    {
        var other = HandBuiltRefinements.Local(f.Owner, "other");
        Statement[] step = between switch
        {
            "nothing" => [],
            "a call that writes no field" => [Call(rack, f.Method("Peek", f.Reads()))],
            "a call that writes a field" => [Call(rack, Clear())],
            "a write through the indexer" => [HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(At(rack), f.H.Literal(1L)))],
            "a call that stores the object" => [Call(rack, Stores())],
            "a new object in the local" => [HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(HandBuiltRefinements.Read(rack.Local), Made()))],
            "the object passed as an argument" => [HandBuiltRefinements.Evaluate(Passed(rack))],
            "a call on another object" => [HandBuiltRefinements.Give(other, Made()), Call(other, Clear())],
            _ => throw new ArgumentOutOfRangeException(nameof(between)),
        };

        Assert.Equal(expected, Judge(HandBuiltRefinements.Give(rack, Made()), Guarded([.. step, HandBuiltRefinements.Evaluate(At(rack))])));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(0L, "MIST0277")]
    [InlineData(1L, null)]
    [InlineData(2L, null)]
    [InlineData(3L, "MIST0277")]
    public void ACountGuardProvesAnOffsetFromTheEndNoLongerThanTheCount(long offset, string? expected)
    {
        var guard = HandBuiltRefinements.If(
            f.H.Binary(ReadCount(), BinaryOperatorKind.GreaterThanOrEqual, f.H.Literal(2L)), [HandBuiltRefinements.Evaluate(FromEnd(offset))]);

        Assert.Equal(expected, Judge(HandBuiltRefinements.Give(rack, Made()), guard));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, false, null)]
    [InlineData(false, true, null)]
    [InlineData(true, false, "MIST0277")]
    [InlineData(true, true, "MIST0277")]
    public void AWriteThroughAnAliasEndsTheProofForBothNames(bool cleared, bool readThroughAlias, string? expected)
    {
        Statement[] between = cleared ? [Call(alias, Clear())] : [];

        Assert.Equal(expected, Judge(HandBuiltRefinements.Give(rack, Made()), HandBuiltRefinements.Give(alias, HandBuiltRefinements.Read(rack.Local)),
            Guarded([.. between, HandBuiltRefinements.Evaluate(At(readThroughAlias ? alias : rack))])));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, null)]
    [InlineData(true, "MIST0277")]
    public void AGuardOutsideALoopHoldsOnlyWhereNoTurnWrites(bool writes, string? expected)
    {
        var body = HandBuiltModel.Block(HandBuiltRefinements.Evaluate(At(rack)), Call(rack, writes ? Clear() : f.Method("Peek", f.Reads())));

        Assert.Equal(expected, Judge(HandBuiltRefinements.Give(rack, Made()), Guarded(new WhileStatement(HandBuiltRefinements.Local(f.H.Bool, "more"), body))));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnIndexWithoutAGuardIsRefusedForReadWriteAndCompoundWrite()
    {
        Expression[] uses =
        [
            At(rack),
            HandBuiltRefinements.Assign(At(rack), f.H.Literal(1L)),
            new CompoundAssignmentExpression(HandBuiltModel.Node(), At(rack), BinaryOperatorKind.Add, f.H.Literal(1L), f.H.Int, null, IncrementForm.None),
        ];

        Assert.All(uses, use => Assert.Equal("MIST0277", Judge(HandBuiltRefinements.Give(rack, Made()), HandBuiltRefinements.Evaluate(use))));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AGuardOverAnObjectTheBodyDidNotBuildProvesNothing()
    {
        Assert.Equal("MIST0277", Judge(Guarded(HandBuiltRefinements.Evaluate(At(rack)))));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACapturedLocalKeepsNoFacts()
    {
        var clears = new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(Call(rack, Clear())), false, f.H.Int);

        Assert.Equal("MIST0277", Judge(HandBuiltRefinements.Give(rack, Made()), HandBuiltRefinements.Give(HandBuiltRefinements.Local(f.H.Int, "later"), clears),
            Guarded(HandBuiltRefinements.Evaluate(At(rack)))));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("called", null)]
    [InlineData("never called", null)]
    [InlineData("called by a sibling", null)]
    [InlineData("called by itself", null)]
    [InlineData("called before the object leaves", null)]
    [InlineData("called after the object left", "MIST0277")]
    [InlineData("called before and after the object left", "MIST0277")]
    [InlineData("converted to a value", "MIST0277")]
    [InlineData("called from a lambda", "MIST0277")]
    [InlineData("beside a lambda that writes", "MIST0277")]
    [InlineData("async", "MIST0277")]
    [InlineData("local only", "MIST0277")]
    [InlineData("over an object the body did not build", "MIST0277")]
    public void ALocalReadonlyFunctionProvesItsOwnGuardOverAnObjectTheBodyStillControls(string use, string? expected)
    {
        var reads = Function("Widest", new MemberModifiers { IsLocal = true, IsReadonly = use != "local only", IsAsync = use == "async" },
            Guarded(HandBuiltRefinements.Evaluate(At(rack))));
        var call = HandBuiltRefinements.Evaluate(Entering(reads));
        var leaves = HandBuiltRefinements.Evaluate(Passed(rack));
        var later = HandBuiltRefinements.Local(f.H.Int, "later");
        var sibling = Function("Sibling", new MemberModifiers(), call);
        Statement[] rest = use switch
        {
            "never called" => [],
            "called by a sibling" => [sibling, HandBuiltRefinements.Evaluate(Entering(sibling))],
            "called by itself" => [call],
            "called before the object leaves" => [call, leaves],
            "called after the object left" => [leaves, call],
            "called before and after the object left" => [call, leaves, HandBuiltRefinements.Evaluate(Entering(reads))],
            "converted to a value" => [HandBuiltRefinements.Give(later, new FunctionReferenceExpression(HandBuiltModel.Node(), null, reads.Function, f.H.Int)), call],
            "called from a lambda" => [HandBuiltRefinements.Give(later, Lambda(call)), HandBuiltRefinements.Evaluate(Entering(reads))],
            "beside a lambda that writes" => [HandBuiltRefinements.Give(later, Lambda(Call(rack, Clear()))), call],
            _ => [call],
        };
        if(use == "called by itself")
        {
            ((List<Statement>)reads.Body.Statements).Add(HandBuiltRefinements.Evaluate(Entering(reads)));
        }

        Statement[] built = use == "over an object the body did not build" ? [] : [HandBuiltRefinements.Give(rack, Made())];
        Assert.Equal(expected, Judge([.. built, reads, .. rest]));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("reads", null)]
    [InlineData("passes it on", "MIST0277")]
    [InlineData("returns an alias", "MIST0277")]
    [InlineData("returns an alias assigned twice", "MIST0277")]
    [InlineData("stores it outside", "MIST0277")]
    public void ABodyKeepsItsGuardAcrossAReadingFunctionThatHandsTheObjectToNobody(string inside, string? expected)
    {
        var second = HandBuiltRefinements.Local(f.Owner, "second");
        var outer = HandBuiltRefinements.Local(f.Owner, "outer");
        var held = HandBuiltRefinements.Read(rack.Local);
        Statement[] body = inside switch
        {
            "reads" => [HandBuiltRefinements.Give(alias, held), Call(alias, f.Method("Peek", f.Reads()))],
            "passes it on" => [HandBuiltRefinements.Evaluate(Passed(rack))],
            "returns an alias" => [HandBuiltRefinements.Give(alias, held), new ReturnStatement(HandBuiltRefinements.Read(alias.Local), f.Owner)],
            "returns an alias assigned twice" => [HandBuiltRefinements.Give(alias, Made()),
                HandBuiltRefinements.Give(second, HandBuiltRefinements.Assign(HandBuiltRefinements.Read(alias.Local), held)), new ReturnStatement(HandBuiltRefinements.Read(second.Local), f.Owner)],
            _ => [HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(HandBuiltRefinements.Read(outer.Local), held))],
        };
        var reads = Function("Reads", new MemberModifiers { IsLocal = true, IsReadonly = true }, body);

        Assert.Equal(expected, Judge(HandBuiltRefinements.Give(rack, Made()), HandBuiltRefinements.Give(outer, Made()), reads,
            Guarded(HandBuiltRefinements.Evaluate(Entering(reads)), HandBuiltRefinements.Evaluate(At(rack)))));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, null)]
    [InlineData(true, "MIST0277")]
    public void TwoCapturedNamesShareAGuardOnlyWhereEveryCallGivesThemOneObject(bool parted, string? expected)
    {
        var reads = Function("Reads", new MemberModifiers { IsLocal = true, IsReadonly = true }, Guarded(HandBuiltRefinements.Evaluate(At(alias))));
        Statement[] second = parted
            ? [HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(HandBuiltRefinements.Read(alias.Local), Made())), HandBuiltRefinements.Evaluate(Entering(reads))] : [];

        Assert.Equal(expected, Judge([HandBuiltRefinements.Give(rack, Made()), HandBuiltRefinements.Give(alias, HandBuiltRefinements.Read(rack.Local)), reads,
            HandBuiltRefinements.Evaluate(Entering(reads)), .. second]));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("own field", true)]
    [InlineData("static field", false)]
    [InlineData("call", false)]
    [InlineData("own property", true)]
    [InlineData("itself", false)]
    public void APropertyIsTheObjectsOwnStateOnlyWhenItsGetterReadsNothingElse(string reads, bool expected)
    {
        var shared = new Field("shared", f.H.Int, default, new MemberModifiers { IsStatic = true }) { DeclaringType = f.Owner };
        var property = reads switch
        {
            "own field" => count,
            "static field" => Counted(new FieldReferenceExpression(HandBuiltModel.Node(), shared)),
            "call" => Counted(f.Call(f.Method("Peek", f.Reads()))),
            "own property" => Counted(new PropertyReferenceExpression(HandBuiltModel.Node(), count)),
            _ => Recursive(),
        };

        Assert.Equal(expected, ObjectMembers.IsOwnState(property));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("reads", true)]
    [InlineData("writes", true)]
    [InlineData("stores", false)]
    [InlineData("async", false)]
    [InlineData("static", false)]
    public void AMethodKeepsItsObjectPrivateUnlessItCanLeaveAReferenceBehind(string kind, bool expected)
    {
        var method = kind switch
        {
            "reads" => f.Method("Peek", f.Reads()),
            "writes" => Clear(),
            "stores" => Stores(),
            "async" => f.Method("Start", f.Reads(), new MemberModifiers { IsAsync = true }),
            _ => f.Method("Shared", f.Reads(), new MemberModifiers { IsStatic = true }),
        };

        Assert.Equal(expected, ObjectMembers.KeepsPrivate(new ThisEscapes(), method));
    }

    private string? Judge(params Statement[] statements)
    {
        return f.H.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(statements)).Select(finding => finding.Number.Value).Distinct().SingleOrDefault();
    }

    private IfStatement Guarded(params Statement[] statements)
    {
        var observed = ReadCount();
        return HandBuiltRefinements.If(f.H.And(f.H.Binary(HandBuiltRefinements.Read(slot.Local), BinaryOperatorKind.GreaterThanOrEqual, f.H.Literal(0L)),
            f.H.Binary(HandBuiltRefinements.Read(slot.Local), BinaryOperatorKind.LessThan, observed)), statements);
    }

    private MemberAccessExpression ReadCount()
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(rack.Local), "Count", f.H.Int, member: new PropertyResult(count, f.Owner, []));
    }

    private IndexExpression FromEnd(long offset)
    {
        var bounds = indexer.ParametersList[0].Type;
        var end = new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.FromEnd, f.H.Literal(offset), f.H.Int);
        return new IndexExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(rack.Local), end, f.H.Int)
        {
            Indexer = indexer,
            FromEnd = new CountedIndexer(indexer, bounds, count),
        };
    }

    private IndexExpression At(LocalReferenceExpression receiver)
    {
        return new IndexExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(receiver.Local), HandBuiltRefinements.Read(slot.Local), f.H.Int)
        {
            Indexer = indexer,
            ParameterType = indexer.ParametersList[0].Type,
        };
    }

    private NewExpression Made()
    {
        return new NewExpression(HandBuiltModel.Node(), f.Owner, [], constructor: null, initializer: [], parameterTypes: null);
    }

    private static ExpressionStatement Call(LocalReferenceExpression receiver, Method method)
    {
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(receiver.Local), method.Name, method.ReturnType, member: new MethodGroupResult([method]));
        return HandBuiltRefinements.Evaluate(new InvocationExpression(HandBuiltModel.Node(), callee, [], method.ReturnType, method, []));
    }

    private LocalFunctionStatement Function(string name, MemberModifiers modifiers, params Statement[] statements)
    {
        var body = new Block(new BlockNode()) { Statements = new List<Statement>(statements) };
        return new LocalFunctionStatement(new Method(name, f.H.Int, [], modifiers) { Body = body }, []);
    }

    private InvocationExpression Entering(LocalFunctionStatement function)
    {
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), function.Function), [], f.H.Int, function.Function, []);
    }

    private LambdaExpression Lambda(params Statement[] statements)
    {
        return new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(statements), false, f.H.Int);
    }

    private InvocationExpression Passed(LocalReferenceExpression argument)
    {
        var taker = f.Method("Take", f.Reads(), new MemberModifiers { IsStatic = true }, null, new Parameter("taken", f.Owner));
        return f.Call(taker, HandBuiltRefinements.Read(argument.Local));
    }

    private Method Clear()
    {
        return f.Method("Clear", f.Writes());
    }

    private Method Stores()
    {
        var shared = new Field("last", f.Owner, default, new MemberModifiers { IsStatic = true }) { DeclaringType = f.Owner };
        return f.Method("Publish", HandBuiltModel.Block(
            HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(new FieldReferenceExpression(HandBuiltModel.Node(), shared), f.This)), new ReturnStatement(f.H.Literal(1L), f.H.Int)));
    }

    private Property Counted(Expression value)
    {
        return new Property("Count", f.H.Int, new MemberModifiers())
        {
            Getter = FieldEffectFragments.Accessor(HandBuiltModel.Block(new ReturnStatement(value, f.H.Int))),
            DeclaringType = f.Owner,
        };
    }

    private Property Recursive()
    {
        var statements = new List<Statement>();
        var property = new Property("Count", f.H.Int, new MemberModifiers())
        {
            Getter = FieldEffectFragments.Accessor(new Block(new BlockNode()) { Statements = statements }),
            DeclaringType = f.Owner,
        };
        statements.Add(new ReturnStatement(new PropertyReferenceExpression(HandBuiltModel.Node(), property), f.H.Int));
        return property;
    }
}