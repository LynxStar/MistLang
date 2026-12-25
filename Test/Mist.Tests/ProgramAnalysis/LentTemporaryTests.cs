using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class LentTemporaryTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("frozen-argument")]
    [InlineData("receiver")]
    public void AReplacedOutValueThatIsOnlyLentIsHeldUntilTheStatementEnds(string use)
    {
        var replace = new ReplaceExpression(HandBuiltModel.Node(), Ref(f.Local("slot")), f.New(1), f.Token);
        var statement = Run(use == "receiver" ? f.CallOn(replace, conditional: false) : f.Call(f.Peek, replace));

        Assert.Contains(replace, LentValues.Once(statement));
    }

    [Theory]
    [InlineData(OwnershipKind.Frozen, true)]
    [InlineData(OwnershipKind.Borrowed, true)]
    [InlineData(OwnershipKind.Owned, false)]
    public void AFreshArrayOfLinearElementsStaysTheCallersOnlyWhereItIsLent(OwnershipKind ownership, bool lent)
    {
        var type = new ConstructedType(f.Model.Type("Array<,>"), [f.Token]);
        var array = new ArrayLiteralExpression(HandBuiltModel.Node(), f.Token, [f.New(1), f.New(2)], type);
        var callee = new Method("Glance", f.Void, [new Parameter("items", type, new ParameterModifier(false, false, ownership))], new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };

        Assert.Equal(lent ? [array] : [], LentValues.Of(f.Call(callee, array)).Select(item => item.Value));
    }

    [Fact]
    public void ADeclarationHoldsItsFreshInitializerWhenTheCheckedTierLendsIt()
    {
        var local = f.Local("lease");
        var made = f.New(1);
        var declaration = Declare(local, made);
        var tiers = new LocalTiers(asked => ReferenceEquals(asked, local) ? Holder.Borrowed : null, _ => null);

        Assert.Same(made, Assert.Single(LentValues.Once(declaration, tiers)));
        Assert.Empty(LentValues.Once(declaration, LocalTiers.Declared));
    }

    [Fact]
    public void AFreshReceiverOfItsOwnDropIsNotHeld()
    {
        var made = f.New(1);

        Assert.DoesNotContain(made, LentValues.Once(Run(DropOf(made))));
    }

    [Fact]
    public void AFreshReceiverOfAMemberWrittenWithOwnedIsNotHeld()
    {
        var made = f.New(1);
        var call = CallOn(made, new Method("Close", f.Void, [], default) { DeclaringType = f.Token, DeclaredThisTier = ThisTier.Owned });

        Assert.Empty(LentValues.HeldReceiver(call));
        Assert.DoesNotContain(made, LentValues.Once(Run(call)));
    }

    [Fact]
    public void AFreshReceiverOfAMemberWhoseSignatureLevelIsOwnedIsNotHeld()
    {
        var made = f.New(1);
        var finish = new Method("Finish", f.Void, [], default) { DeclaringType = f.Token };
        var signatures = new Signatures(
            new Dictionary<object, MemberSignature> { [finish] = MemberSignature.Nothing with { Level = ThisTier.Owned } },
            new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>());
        var call = CallOn(made, finish);

        Assert.Empty(LentValues.HeldReceiver(call, signatures));
        Assert.Same(made, Assert.Single(LentValues.HeldReceiver(call, Signatures.Empty)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFreshReceiverIsHeldForAFieldReadUnlessTheReadMovesIt(bool moves)
    {
        var made = f.New(1);
        var field = new Field("Payload", f.Int32, default, default) { DeclaringType = f.Token };
        var read = new MemberAccessExpression(HandBuiltModel.Node(), made, field.Name, field.Type, member: new FieldResult(field, f.Token, [])) { MovesReceiver = moves };

        Assert.Equal(moves ? [] : [made], LentValues.HeldReceiver(read));
    }

    [Theory]
    [InlineData("statement")]
    [InlineData("return")]
    [InlineData("declaration")]
    [InlineData("if")]
    [InlineData("else if")]
    [InlineData("with")]
    [InlineData("foreach")]
    [InlineData("deconstruction")]
    public void AFreshReceiverIsHeldByTheStatementWhoseExpressionMakesIt(string root)
    {
        var made = f.New(1);
        var call = f.CallOn(made, conditional: false);
        Statement statement = root switch
        {
            "statement" => Run(call),
            "return" => Return(call),
            "declaration" => Declare(f.Local("kept", f.Int32), call),
            "if" => new IfStatement(call, HandBuiltModel.Block(), null),
            "else if" => f.If(HandBuiltModel.Block(), null) is var first
                ? new IfStatement(first.Condition, first.ThenBranch, new IfStatement(call, HandBuiltModel.Block(), null)) : null!,
            "with" => With(call, HandBuiltModel.Block()),
            "foreach" => new ForEachStatement(f.Local("each", f.Int32), call, HandBuiltModel.Block()),
            _ => new TupleDeconstructionStatement([f.Local("a", f.Int32), f.Local("b", f.Int32)], f.Tuple(call, HandBuiltModel.Literal(f.Int32, 2))),
        };

        Assert.Contains(made, LentValues.Once(statement));
        Assert.Contains(made, LentValues.HeldReceivers(statement));
    }

    [Theory]
    [InlineData("receiver")]
    [InlineData("argument")]
    public void AnExpressionInitializerHoldsItsTemporariesRatherThanTheLoop(string role)
    {
        var made = f.New(1);
        var initializer = Run(role == "receiver" ? f.CallOn(made, conditional: false) : f.Call(f.Peek, made));
        var loop = new ForStatement(initializer, HandBuiltModel.Literal(f.Boolean, false), null, HandBuiltModel.Block());

        Assert.Same(made, Assert.Single(LentValues.Once(initializer)));
        Assert.Empty(LentValues.Once(loop));
    }

    [Theory]
    [InlineData("copied field", true)]
    [InlineData("owned field", false)]
    [InlineData("call", true)]
    [InlineData("copied field of an owned field", true)]
    [InlineData("owned field of an owned field", false)]
    [InlineData("call on an owned field", true)]
    [InlineData("owned field lent to a call", true)]
    public void AnInitializerHoldsAFreshReceiverOnlyWhereTheDeclaredLocalKeepsNothingOfIt(string read, bool held)
    {
        var holder = f.New(1);
        var count = new Field("Count", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = f.Token };
        var twin = new Field("Twin", f.Token, OwnershipKind.Owned, default) { DeclaringType = f.Token };
        MemberAccessExpression twinOf(Expression of)
        {
            return new MemberAccessExpression(HandBuiltModel.Node(), of, "Twin", f.Token, member: new FieldResult(twin, f.Token, []));
        }

        Expression initializer = read switch
        {
            "copied field" => new MemberAccessExpression(HandBuiltModel.Node(), holder, "Count", f.Int32, member: new FieldResult(count, f.Token, [])),
            "owned field" => twinOf(holder),
            "copied field of an owned field"
                => new MemberAccessExpression(HandBuiltModel.Node(), twinOf(holder), "Count", f.Int32, member: new FieldResult(count, f.Token, [])),
            "owned field of an owned field" => twinOf(twinOf(holder)),
            "call on an owned field" => f.CallOn(twinOf(holder), conditional: false),
            "owned field lent to a call" => f.Call(f.Peek, twinOf(holder)),
            _ => f.CallOn(holder, conditional: false),
        };

        Assert.Equal(held, LentValues.InitializerReceivers(initializer).Contains(holder));
        Assert.Equal(held, LentValues.Initializing(initializer).Contains(holder));
    }

    [Fact]
    public void TheReceiversOfAConditionAreWhatItHoldsBeyondWhatItLends()
    {
        var receiver = f.New(1);
        var lent = f.New(2);
        var condition = new BinaryExpression(HandBuiltModel.Node(), f.CallOn(receiver, conditional: false), BinaryOperatorKind.LogicalAnd, f.Call(f.Peek, lent), f.Boolean);

        Assert.Equal([receiver], LentValues.Receivers(condition));
        Assert.Contains(lent, LentValues.Within(condition));
    }

    [Fact]
    public void AFreshReceiverInsideALiftedCallIsNotHeldByTheStatement()
    {
        var made = f.New(1);
        var lifted = new AsyncExpression(HandBuiltModel.Node(), f.CallOn(made, conditional: false), f.Task, isLift: true);

        Assert.DoesNotContain(made, LentValues.Within(lifted));
        Assert.Empty(LentValues.HeldReceivers(Run(lifted)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnInitializerHoldsACallResultReceiverButNeverAnExistingLender(bool fresh)
    {
        var type = (StructType)f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var make = new Method("Make", type, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Sink,
            ReturnOwnership = OwnershipKind.Owned,
        };
        Expression receiver = fresh ? f.Call(make) : Ref(f.Local("lender", type, OwnershipKind.Owned));
        var bump = new Method("Bump", f.Int32, [], default) { DeclaringType = type };
        var initializer = CallOn(receiver, bump);

        var held = LentValues.Initializing(initializer);

        if(fresh)
        {
            Assert.Same(receiver, Assert.Single(held));
        }
        else
        {
            Assert.Empty(held);
        }
    }

    [Theory]
    [InlineData("class")]
    [InlineData("struct")]
    [InlineData("ref-struct")]
    public void AFreshLinearReceiverReadThroughAnIndexerIsHeld(string shape)
    {
        var made = Fresh(f.DisciplinedValue(shape, SubstructuralDiscipline.Linear));
        var read = ReadAt(made, isRef: false);

        Assert.Equal([made], LentValues.HeldReceiver(read));
        Assert.Equal([made], LentValues.InitializerReceivers(read));
    }

    [Fact]
    public void AnInitializerKeepsTheReceiverOfAnIndexerThatReturnsByReference()
    {
        var made = f.New(1);
        var read = ReadAt(made, isRef: true);

        Assert.Equal([made], LentValues.HeldReceiver(read));
        Assert.Empty(LentValues.InitializerReceivers(read));
    }

    [Theory]
    [InlineData("class", true, true)]
    [InlineData("class", false, false)]
    [InlineData("ref-struct", true, false)]
    public void AnInitializerHoldsTheReceiverOfATaskOnlyWhereItAwaitsTheTask(string shape, bool awaited, bool held)
    {
        var tasks = new PendingTaskFragments();
        var type = f.DisciplinedValue(shape, SubstructuralDiscipline.Linear);
        var made = Fresh(type);
        var started = CallOn(made, new Method("Start", tasks.Task, [], default) { DeclaringType = (MemberType)type });
        Expression initializer = awaited ? tasks.Await(started) : started;

        Assert.Equal(held ? [made] : [], LentValues.InitializerReceivers(initializer));
        Assert.Equal(held ? [made] : [], LentValues.Initializing(initializer));
    }

    private IndexExpression ReadAt(Expression receiver, bool isRef)
    {
        return new IndexExpression(HandBuiltModel.Node(), receiver, HandBuiltModel.Literal(f.Int32, 0), f.Int32)
        {
            Indexer = new Indexer(f.Int32, [new Parameter("i", f.Int32)], new MemberModifiers { IsRef = isRef }),
        };
    }

    [Theory]
    [InlineData("Token t", false, true)]
    [InlineData("var t", false, true)]
    [InlineData("{ } t", false, true)]
    [InlineData("var t", true, true)]
    [InlineData("var t or", false, false)]
    [InlineData("var t or, read", false, true)]
    [InlineData("not var t", false, false)]
    [InlineData("not not var t", false, true)]
    public void ALoopsBodyOwnsTheTemporaryItsConditionBindsAndHoldsTheOthersForTheTestOnly(string shape, bool isFor, bool owned)
    {
        var node = HandBuiltModel.Node();
        var local = f.Local("t");
        var made = f.New(1);
        Pattern pattern = shape switch
        {
            "Token t" => new TypeTestPattern(node, f.Token, local),
            "{ } t" => new PropertyPattern(node, f.Token, [], local),
            _ => new CatchAllPattern(node, f.Token, local),
        };
        var test = new IsPatternExpression(node, made, pattern, f.Boolean);
        Expression condition = shape switch
        {
            "var t or" or "var t or, read" => new BinaryExpression(node, test, BinaryOperatorKind.LogicalOr, f.Condition(), f.Boolean),
            "not var t" => not(test),
            "not not var t" => not(not(test)),
            _ => test,
        };
        var body = shape == "var t or, read" ? HandBuiltModel.Block(Run(f.Call(f.Peek, Ref(local)))) : HandBuiltModel.Block();
        Statement loop = isFor ? new ForStatement(null, condition, null, body) : new WhileStatement(condition, body);

        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(loop));

        Assert.Equal(owned, plan.Bound(loop).Any(lifetime => ReferenceEquals(lifetime.Site.Binding, local)));
        Assert.Equal(!owned, LentValues.Repeated(loop).Contains(made));

        UnaryExpression not(Expression operand)
        {
            return new UnaryExpression(node, UnaryOperatorKind.LogicalNot, operand, f.Boolean);
        }
    }

    [Theory]
    [InlineData("made")]
    [InlineData("returned")]
    [InlineData("array")]
    [InlineData("propagated")]
    public void AFreshRelevantReceiverIsHeldUntilTheStatementEnds(string made)
    {
        var shapes = new ResultModel();
        var array = new ConstructedType(f.Model.Type("Array<,>"), [f.Shared]);
        Expression fresh = made switch
        {
            "returned" => f.Call(new Method("Share", f.Shared, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink }),
            "array" => new ArrayLiteralExpression(HandBuiltModel.Node(), f.Shared, [f.New(1, f.Shared)], array),
            "propagated" => shapes.Propagate(Ref(f.Local("made", shapes.Result(f.Shared, shapes.Text))), shapes.Result(shapes.Integer, shapes.Text)),
            _ => f.New(1, f.Shared),
        };
        var call = CallOn(fresh, new Method("Count", f.Int32, [], default) { DeclaringType = f.Shared });

        Assert.Equal([fresh], LentValues.Once(Run(call)));
        Assert.Equal([fresh], LentValues.Initializing(call));
    }

    [Theory]
    [InlineData("named", null)]
    [InlineData("fresh", ThisTier.Owned)]
    public void ANamedRelevantReceiverOrAConsumedOneIsNotHeld(string made, ThisTier? tier)
    {
        var receiver = made == "named" ? Ref(f.Local("shared", f.Shared)) : (Expression)f.New(1, f.Shared);
        var call = CallOn(receiver, new Method("Close", f.Void, [], default) { DeclaringType = f.Shared, DeclaredThisTier = tier });

        Assert.Empty(LentValues.HeldReceiver(call));
        Assert.Empty(LentValues.HeldReceiver(DropOf(receiver)));
    }

    [Theory]
    [InlineData("this", nameof(ReceiverReach.Whole))]
    [InlineData("wrapped this", nameof(ReceiverReach.Whole))]
    [InlineData("local", nameof(ReceiverReach.Whole))]
    [InlineData("own call", nameof(ReceiverReach.Whole))]
    [InlineData("this or another", nameof(ReceiverReach.Whole))]
    [InlineData("part", nameof(ReceiverReach.Part))]
    [InlineData("no body", nameof(ReceiverReach.Part))]
    [InlineData("another", nameof(ReceiverReach.None))]
    public void ARelevantReceiverIsHeldUntilTheCallAnswersAndTheAnswerMayTakeIt(string returned, string reach)
    {
        var self = new ThisExpression(HandBuiltModel.Node(), f.Shared);
        var alias = f.Local("me", f.Shared);
        Expression value = returned switch
        {
            "wrapped this" => new ResultConstructionExpression(HandBuiltModel.Node(), self, new ResultModel().Result(f.Shared, f.Int32), ResultCase.Success),
            "part" => Ref(new Field("Part", f.Shared, default, default) { DeclaringType = f.Shared }),
            "own call" => CallOn(self, Answering("Inner", Return(self))),
            "local" => Ref(alias),
            "another" => f.New(2, f.Shared),
            _ => self,
        };
        var made = f.New(1, f.Shared);
        var method = returned switch
        {
            "no body" => new Method("Next", f.Shared, [], default) { DeclaringType = f.Shared },
            "local" => Answering("Next", Declare(alias, self), Return(value)),
            "this or another" => Answering("Next", Return(f.New(2, f.Shared)), Return(value)),
            _ => Answering("Next", Return(value)),
        };
        var call = CallOn(made, method);

        Assert.Equal([made], LentValues.HeldReceiver(call));
        var (at, answer) = Assert.Single(YieldedReceivers.In(Run(call)));
        Assert.Same(call, at);
        Assert.Equal([made], answer.Receivers);
        Assert.Equal(reach, answer.Reach.ToString());
    }

    [Fact]
    public void ANamedReceiverIsNeverTakenByAnAnswer()
    {
        var call = CallOn(Ref(f.Local("shared", f.Shared)), Answering("Next", Return(new ThisExpression(HandBuiltModel.Node(), f.Shared))));

        Assert.Empty(YieldedReceivers.In(Run(call)));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void AnElementReadHoldsTheWholeAcrossAPropagatingIndexAndTakesItWhereNoLongerUseDoes(bool used, bool propagates)
    {
        var shapes = new ResultModel();
        var outcome = shapes.Result(shapes.Integer, shapes.Text);
        Expression index = propagates ? shapes.Propagate(Ref(f.Local("outcome", outcome)), outcome) : HandBuiltModel.Literal(f.Int32, 0);
        var made = f.New(1, f.Shared);
        var element = new IndexExpression(HandBuiltModel.Node(), made, index, f.Shared);
        Expression use = used ? CallOn(element, new Method("Count", f.Int32, [], default) { DeclaringType = f.Shared }) : element;

        Assert.Equal(used || propagates ? [made] : [], LentValues.HeldReceiver(use));
        Assert.Equal(used || !propagates ? [] : [element], YieldedReceivers.In(Run(use)).Select(found => found.At));
    }

    [Fact]
    public void AReadThroughARelevantPartHoldsTheFreshWholeOnlyAtTheUseThatEndsIt()
    {
        var made = f.New(1, f.Shared);
        var field = new Field("Part", f.Shared, default, default) { DeclaringType = f.Shared };
        var part = new MemberAccessExpression(HandBuiltModel.Node(), made, field.Name, f.Shared, member: new FieldResult(field, f.Shared, []));
        var call = CallOn(part, new Method("Count", f.Int32, [], default) { DeclaringType = f.Shared });

        Assert.Empty(LentValues.HeldReceiver(part));
        Assert.Equal([made], LentValues.HeldReceiver(call));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnArrayOfLinearElementsReadAsAReceiverIsHeldOnlyWhereItIsFresh(bool fresh)
    {
        var type = new ConstructedType(f.Model.Type("Array<,>"), [f.Token]);
        Expression array = fresh ? new ArrayLiteralExpression(HandBuiltModel.Node(), f.Token, [f.New(1), f.New(2)], type) : Ref(f.Local("tokens", type));
        var length = new Property("Length", f.Int32, default) { Getter = new PropertyAccessor() };
        var read = new MemberAccessExpression(HandBuiltModel.Node(), array, length.Name, f.Int32, member: new PropertyResult(length, type, []));

        Assert.Equal(fresh ? [array] : [], LentValues.HeldReceiver(read));
        Assert.Equal(fresh ? [array] : [], LentValues.Initializing(read));
    }

    [Fact]
    public void AnElementReadTakesTheWholeWhereTheReadOverItHoldsNothing()
    {
        var shapes = new ResultModel();
        var outcome = shapes.Result(shapes.Integer, shapes.Text);
        var made = f.New(1, f.Shared);
        var element = new IndexExpression(HandBuiltModel.Node(), made, shapes.Propagate(Ref(f.Local("outcome", outcome)), outcome), f.Shared);
        var field = new Field("Part", f.Shared, default, default) { DeclaringType = f.Shared };
        var part = new MemberAccessExpression(HandBuiltModel.Node(), element, field.Name, f.Shared, member: new FieldResult(field, f.Shared, []));

        var (at, answer) = Assert.Single(YieldedReceivers.In(Run(part)));
        Assert.Same(element, at);
        Assert.Equal([made], answer.Receivers);
    }

    [Theory]
    [InlineData("interface", true)]
    [InlineData("result", true)]
    [InlineData("optional", true)]
    [InlineData("union", true)]
    [InlineData("task", true)]
    [InlineData("number", false)]
    [InlineData("scalar result", false)]
    public void AnAnswerCanHideTheReceiverBehindAnInterface(string shape, bool expected)
    {
        var contract = new AbstractType("ILook", "Probe", null, null, null);
        var shapes = new ResultModel();
        var type = shape switch
        {
            "interface" => contract,
            "result" => shapes.Result(contract, shapes.Text),
            "optional" => new UnionType([contract, f.Void]),
            "union" => new UnionType([contract, f.Int32, shapes.Text]),
            "task" => new PendingTaskFragments().TaskOf(contract),
            "scalar result" => shapes.Result(f.Int32, shapes.Text),
            _ => f.Int32,
        };

        Assert.Equal(expected, YieldedReceivers.CanHideReceiver(type));
    }

    private Method Answering(string name, params Statement[] statements)
    {
        return new Method(name, f.Shared, [], default) { DeclaringType = f.Shared, Body = HandBuiltModel.Block(statements) };
    }

    private static InvocationExpression CallOn(Expression receiver, Method method)
    {
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, method.ReturnType);
        return new InvocationExpression(HandBuiltModel.Node(), callee, [], method.ReturnType, method, []);
    }
}