using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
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

        Assert.Contains(replace, LentValues.Once(new FlowGraphs(), statement));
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

        Assert.Equal(lent ? [array] : [], LentValues.Of(new FlowGraphs(), f.Call(callee, array)).Select(item => item.Value));
    }

    [Theory]
    [InlineData("wrapped", OwnershipKind.Frozen, true)]
    [InlineData("wrapped", OwnershipKind.Borrowed, true)]
    [InlineData("wrapped", OwnershipKind.Owned, false)]
    [InlineData("rewrapped", OwnershipKind.Frozen, true)]
    [InlineData("wrapped selection", OwnershipKind.Frozen, true)]
    [InlineData("selected wrapper", OwnershipKind.Frozen, true)]
    [InlineData("selected wrapper", OwnershipKind.Owned, false)]
    public void AFreshPayloadWrappedInAResultStaysTheCallersOnlyWhereTheResultIsLent(string made, OwnershipKind ownership, bool lent)
    {
        var shapes = new ResultModel();
        var fresh = f.New(1);
        var argument = Wrapping(made, fresh, shapes);

        Assert.Equal(lent ? [fresh] : [], LentValues.Of(new FlowGraphs(), f.Call(Reading(argument.Type, ownership), argument)).Select(item => item.Value));
    }

    [Theory]
    [InlineData("wrapped")]
    [InlineData("rewrapped")]
    [InlineData("wrapped selection")]
    [InlineData("selected wrapper")]
    public void ANamedPayloadWrappedInALentResultStaysWithItsLocal(string made)
    {
        var shapes = new ResultModel();
        var argument = Wrapping(made, Ref(f.Local("named")), shapes);

        Assert.Empty(LentValues.Of(new FlowGraphs(), f.Call(Reading(argument.Type, OwnershipKind.Frozen), argument)));
    }

    [Fact]
    public void ADeclarationHoldsItsFreshInitializerWhenTheCheckedTierLendsIt()
    {
        var local = f.Local("lease");
        var made = f.New(1);
        var declaration = Declare(local, made);
        var tiers = new LocalTiers(asked => ReferenceEquals(asked, local) ? Holder.Borrowed : null, _ => null);

        Assert.Same(made, Assert.Single(LentValues.Once(new FlowGraphs(), declaration, tiers)));
        Assert.Empty(LentValues.Once(new FlowGraphs(), declaration, LocalTiers.Declared));
    }

    [Fact]
    public void AFreshReceiverOfItsOwnDropIsNotHeld()
    {
        var made = f.New(1);

        Assert.DoesNotContain(made, LentValues.Once(new FlowGraphs(), Run(DropOf(made))));
    }

    [Fact]
    public void AFreshReceiverOfAMemberWrittenWithOwnedIsNotHeld()
    {
        var made = f.New(1);
        var call = CallOn(made, new Method("Close", f.Void, [], default) { DeclaringType = f.Token, DeclaredThisTier = ThisTier.Owned });

        Assert.Empty(LentValues.HeldReceiver(new FlowGraphs(), call));
        Assert.DoesNotContain(made, LentValues.Once(new FlowGraphs(), Run(call)));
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

        Assert.Empty(LentValues.HeldReceiver(new FlowGraphs(), call, signatures));
        Assert.Same(made, Assert.Single(LentValues.HeldReceiver(new FlowGraphs(), call, Signatures.Empty)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFreshReceiverIsHeldForAFieldReadUnlessTheReadMovesIt(bool moves)
    {
        var made = f.New(1);
        var field = new Field("Payload", f.Int32, default, default) { DeclaringType = f.Token };
        var read = new MemberAccessExpression(HandBuiltModel.Node(), made, field.Name, field.Type, member: new FieldResult(field, f.Token, [])) { MovesReceiver = moves };

        Assert.Equal(moves ? [] : [made], LentValues.HeldReceiver(new FlowGraphs(), read));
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

        Assert.Contains(made, LentValues.Once(new FlowGraphs(), statement));
        Assert.Contains(made, LentValues.HeldReceivers(new FlowGraphs(), statement));
    }

    [Theory]
    [InlineData("receiver")]
    [InlineData("argument")]
    public void AnExpressionInitializerHoldsItsTemporariesRatherThanTheLoop(string role)
    {
        var made = f.New(1);
        var initializer = Run(role == "receiver" ? f.CallOn(made, conditional: false) : f.Call(f.Peek, made));
        var loop = new ForStatement(initializer, HandBuiltModel.Literal(f.Boolean, false), null, HandBuiltModel.Block());

        Assert.Same(made, Assert.Single(LentValues.Once(new FlowGraphs(), initializer)));
        Assert.Empty(LentValues.Once(new FlowGraphs(), loop));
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

        Assert.Equal(held, LentValues.InitializerReceivers(new FlowGraphs(), initializer).Contains(holder));
        Assert.Equal(held, LentValues.Initializing(new FlowGraphs(), initializer).Contains(holder));
    }

    [Fact]
    public void TheReceiversOfAConditionAreWhatItHoldsBeyondWhatItLends()
    {
        var receiver = f.New(1);
        var lent = f.New(2);
        var condition = new BinaryExpression(HandBuiltModel.Node(), f.CallOn(receiver, conditional: false), BinaryOperatorKind.LogicalAnd, f.Call(f.Peek, lent), f.Boolean);

        Assert.Equal([receiver], LentValues.Receivers(new FlowGraphs(), condition));
        Assert.Contains(lent, LentValues.Within(new FlowGraphs(), condition));
    }

    [Fact]
    public void AFreshReceiverInsideALiftedCallIsNotHeldByTheStatement()
    {
        var made = f.New(1);
        var lifted = new AsyncExpression(HandBuiltModel.Node(), f.CallOn(made, conditional: false), f.Task, isLift: true);

        Assert.DoesNotContain(made, LentValues.Within(new FlowGraphs(), lifted));
        Assert.Empty(LentValues.HeldReceivers(new FlowGraphs(), Run(lifted)));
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

        var held = LentValues.Initializing(new FlowGraphs(), initializer);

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

        Assert.Equal([made], LentValues.HeldReceiver(new FlowGraphs(), read));
        Assert.Equal([made], LentValues.InitializerReceivers(new FlowGraphs(), read));
    }

    [Fact]
    public void AnInitializerKeepsTheReceiverOfAnIndexerThatReturnsByReference()
    {
        var made = f.New(1);
        var read = ReadAt(made, isRef: true);

        Assert.Equal([made], LentValues.HeldReceiver(new FlowGraphs(), read));
        Assert.Empty(LentValues.InitializerReceivers(new FlowGraphs(), read));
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

        Assert.Equal(held ? [made] : [], LentValues.InitializerReceivers(new FlowGraphs(), initializer));
        Assert.Equal(held ? [made] : [], LentValues.Initializing(new FlowGraphs(), initializer));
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

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(loop));

        Assert.Equal(owned, plan.Bound(loop).Any(lifetime => ReferenceEquals(lifetime.Site.Binding, local)));
        Assert.Equal(!owned, LentValues.Repeated(new FlowGraphs(), loop).Contains(made));

        UnaryExpression not(Expression operand)
        {
            return new UnaryExpression(node, UnaryOperatorKind.LogicalNot, operand, f.Boolean);
        }
    }

    private Method Reading(IMistType type, OwnershipKind ownership)
    {
        return new Method("Read", f.Void, [new Parameter("r", type, new ParameterModifier(false, false, ownership))], new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };
    }

    private Expression Wrapping(string made, Expression payload, ResultModel shapes)
    {
        return made switch
        {
            "rewrapped" => new ResultIdentityExpression(HandBuiltModel.Node(), wrap(payload)),
            "wrapped selection" => wrap(select(payload)),
            "selected wrapper" => select(wrap(payload)),
            _ => wrap(payload),
        };

        Expression select(Expression value)
        {
            return f.Selected("switch", value, Ref(f.Local("other", value.Type)));
        }

        Expression wrap(Expression value)
        {
            return new ResultConstructionExpression(HandBuiltModel.Node(), value, shapes.Result(value.Type, shapes.Text), ResultCase.Success);
        }
    }

    private static InvocationExpression CallOn(Expression receiver, Method method)
    {
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, method.ReturnType);
        return new InvocationExpression(HandBuiltModel.Node(), callee, [], method.ReturnType, method, []);
    }
}