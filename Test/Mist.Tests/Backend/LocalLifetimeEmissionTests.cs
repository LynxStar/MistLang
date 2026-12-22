// What the C# does with a linear local's obligation: which finally releases it, under which flag, and
// at which node that flag changes. Asserted on the whole emitted body, because a release can be
// present and still wrong -- on the wrong path, in the wrong order, or after the hand-off it should
// have seen -- and only the full text shows which. No stdout: none of the exceptional paths here is
// observable in a Mist program, which has no way to catch.

using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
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
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed partial class LocalLifetimeEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AnInitializerKeepsItsStackOnlyReceiverInTheSynchronousRegion(bool loop, bool awaitFirst)
    {
        var call = BumpTemporary();
        var awaitPending = Drop(f.Local("pending", f.Task));
        var value = awaitFirst
            ? new BinaryExpression(HandBuiltModel.Node(), awaitPending, BinaryOperatorKind.Add, call, f.Int32)
            : (Expression)call;
        var initializer = Declare(f.Local("result", f.Int32), value);
        var body = (loop, awaitFirst) switch
        {
            (true, _) => HandBuiltModel.Block(f.For(initializer, HandBuiltModel.Block(Run(awaitPending)))),
            (_, true) => HandBuiltModel.Block(initializer),
            _ => HandBuiltModel.Block(initializer, Run(awaitPending)),
        };
        using var plan = LifetimeLowering.Enter(LifetimePlan.Empty);

        var emitted = Emitted(body);

        var storage = emitted.IndexOf("Lease __e", StringComparison.Ordinal);
        var bumpCall = emitted.IndexOf(".Bump()", StringComparison.Ordinal);
        var cleanup = emitted.IndexOf("finally", StringComparison.Ordinal);
        var drop = emitted.IndexOf(".Drop();", StringComparison.Ordinal);
        var awaitSite = emitted.IndexOf("await pending", StringComparison.Ordinal);
        Assert.True(storage >= 0 && storage < bumpCall && bumpCall < cleanup && cleanup < drop, emitted);
        if(awaitFirst)
        {
            Assert.True(awaitSite >= 0 && awaitSite < storage, emitted);
        }
        else
        {
            var follows = loop ? emitted.IndexOf("for (", StringComparison.Ordinal) : awaitSite;
            Assert.True(drop < follows && follows <= awaitSite, emitted);
        }

        Assert.Equal(drop, emitted.LastIndexOf(".Drop();", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASelectedReceiverIsReleasedAfterTheRemainingInitializer(bool awaitInSameArm)
    {
        var node = HandBuiltModel.Node();
        var pending = Drop(f.Local("pending", f.Task));
        var call = BumpTemporary();
        var first = awaitInSameArm ? new BinaryExpression(node, pending, BinaryOperatorKind.Add, call, f.Int32) : (Expression)call;
        var second = awaitInSameArm ? HandBuiltModel.Literal(f.Int32, 0) : (Expression)pending;
        var choice = new SwitchExpression(node, f.Condition(),
        [
            new SwitchArm(node, new ComparisonPattern(node, f.Boolean, ComparisonKind.Equal, HandBuiltModel.Literal(f.Boolean, true)), null, first),
            new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, second),
        ], f.Int32);
        var value = new BinaryExpression(node, choice, BinaryOperatorKind.Add, f.Call(f.Risky), f.Int32);
        using var plan = LifetimeLowering.Enter(LifetimePlan.Empty);

        var emitted = Emitted(HandBuiltModel.Block(Declare(f.Local("result", f.Int32), value)));

        var storage = emitted.IndexOf("Lease __e", StringComparison.Ordinal);
        var bump = emitted.IndexOf(".Bump()", StringComparison.Ordinal);
        var tail = emitted.IndexOf("Risky()", StringComparison.Ordinal);
        var drop = emitted.IndexOf(".Drop();", StringComparison.Ordinal);
        var otherwise = emitted.IndexOf("case var _:", StringComparison.Ordinal);
        var awaitSite = emitted.IndexOf("await pending", StringComparison.Ordinal);
        Assert.True(storage >= 0 && storage < bump && bump < tail && tail < drop && drop < otherwise, emitted);
        Assert.True(awaitInSameArm ? awaitSite >= 0 && awaitSite < storage : otherwise < awaitSite, emitted);
        Assert.Equal(drop, emitted.LastIndexOf(".Drop();", StringComparison.Ordinal));
    }

    [Fact]
    public void AShortCircuitReceiverIsAcquiredOnlyAfterTheAwaitedTestPasses()
    {
        var node = HandBuiltModel.Node();
        var left = new BinaryExpression(node, Drop(f.Local("pending", f.Task)), BinaryOperatorKind.Equal,
            HandBuiltModel.Literal(f.Int32, 400), f.Boolean);
        var right = new BinaryExpression(node, BumpTemporary(), BinaryOperatorKind.Equal,
            HandBuiltModel.Literal(f.Int32, 310), f.Boolean);
        var value = new BinaryExpression(node, left, BinaryOperatorKind.LogicalAnd, right, f.Boolean);
        using var plan = LifetimeLowering.Enter(LifetimePlan.Empty);

        var emitted = Emitted(HandBuiltModel.Block(Declare(f.Local("result", f.Boolean), value)));

        var test = emitted.IndexOf("if (await pending == 400)", StringComparison.Ordinal);
        var storage = emitted.IndexOf("Lease __e", StringComparison.Ordinal);
        var bump = emitted.IndexOf(".Bump()", StringComparison.Ordinal);
        var drop = emitted.IndexOf(".Drop();", StringComparison.Ordinal);
        var skipped = emitted.IndexOf("\nelse\n", StringComparison.Ordinal);
        Assert.True(test >= 0 && test < storage && storage < bump && bump < drop && drop < skipped, emitted);
        Assert.Equal(drop, emitted.LastIndexOf(".Drop();", StringComparison.Ordinal));
    }

    [Fact]
    public void AFailedGuardKeepsTheReceiverThroughTheNextMatchingArm()
    {
        var node = HandBuiltModel.Node();
        var guard = new BinaryExpression(node, BumpTemporary(), BinaryOperatorKind.Equal,
            HandBuiltModel.Literal(f.Int32, 310), f.Boolean);
        var yes = new ComparisonPattern(node, f.Boolean, ComparisonKind.Equal, HandBuiltModel.Literal(f.Boolean, true));
        var no = new ComparisonPattern(node, f.Boolean, ComparisonKind.Equal, HandBuiltModel.Literal(f.Boolean, false));
        var choice = new SwitchExpression(node, f.Condition(),
        [
            new SwitchArm(node, yes, guard, HandBuiltModel.Literal(f.Int32, 1)),
            new SwitchArm(node, no, null, Drop(f.Local("pending", f.Task))),
            new SwitchArm(node, yes, null, f.Call(f.Risky)),
        ], f.Int32);
        using var plan = LifetimeLowering.Enter(LifetimePlan.Empty);

        var emitted = Emitted(HandBuiltModel.Block(Declare(f.Local("result", f.Int32), choice)));

        var storage = emitted.IndexOf("Lease __e", StringComparison.Ordinal);
        var fallback = emitted.IndexOf("Risky()", StringComparison.Ordinal);
        var drop = emitted.IndexOf(".Drop();", StringComparison.Ordinal);
        var awaitSite = emitted.IndexOf("await pending", StringComparison.Ordinal);
        Assert.True(storage >= 0 && storage < fallback && fallback < drop && drop < awaitSite, emitted);
        Assert.Equal(drop, emitted.LastIndexOf(".Drop();", StringComparison.Ordinal));
        Assert.Equal(awaitSite, emitted.LastIndexOf("await pending", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ObjectInitializationKeepsConstructorAndSetterEffectsInOrderAroundAReceiver(bool initOnly)
    {
        var node = HandBuiltModel.Node();
        var creation = new NewExpression(node, f.Box, [], null,
        [
            entry("First", Drop(f.Local("pending", f.Task)), initOnly),
            entry("Second", BumpTemporary(), initOnly),
            entry("Last", f.Call(f.Risky), false),
        ], []);
        using var plan = LifetimeLowering.Enter(LifetimePlan.Empty);

        var emitted = Emitted(HandBuiltModel.Block(Declare(f.Local("result", f.Box), creation)));

        var construction = emitted.IndexOf("new Box()", StringComparison.Ordinal);
        var awaitSite = emitted.IndexOf("await pending", StringComparison.Ordinal);
        var first = emitted.IndexOf(initOnly ? ", \"First\", " : ".First =", StringComparison.Ordinal);
        var storage = emitted.IndexOf("Lease __e", StringComparison.Ordinal);
        var second = emitted.IndexOf(initOnly ? ", \"Second\", " : ".Second =", StringComparison.Ordinal);
        var last = emitted.IndexOf(".Last =", StringComparison.Ordinal);
        var drop = emitted.IndexOf(".Drop();", StringComparison.Ordinal);
        Assert.True(construction >= 0 && construction < awaitSite && awaitSite < first && first < storage && storage < second && second < last && last < drop, emitted);
        Assert.Equal(drop, emitted.LastIndexOf(".Drop();", StringComparison.Ordinal));
        if(initOnly)
        {
            Assert.Contains("MistInitializerWrites.Set<", emitted, StringComparison.Ordinal);
            Assert.DoesNotContain(".First =", emitted, StringComparison.Ordinal);
            Assert.DoesNotContain(".Second =", emitted, StringComparison.Ordinal);
        }

        ObjectInitializerAssignment entry(string name, Expression value, bool init)
        {
            var property = new Property(name, f.Int32, default)
            {
                DeclaringType = f.Box,
                Setter = new PropertyAccessor { IsInit = init },
            };
            return new ObjectInitializerAssignment(node, name, value, f.Int32, member: new PropertyResult(property, f.Box, []));
        }
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public void SplitConstructionPreservesOptionalArgumentsWhenEveryRequiredMemberIsAssigned(bool complete, bool generic, bool callerInfo)
    {
        var node = HandBuiltModel.Node();
        var required = new AttributeData(
            new ClassType("RequiredMemberAttribute", "System.Runtime.CompilerServices", new Scope(null), null, null), [], []);
        var property = new Property("First", f.Int32, default)
        {
            DeclaringType = f.Box,
            Setter = new PropertyAccessor { IsInit = true },
        };
        property.AttributesList.Add(required);
        f.Box.PropertiesList.Add(property);

        IMistType product = f.Box;
        IMistType declaredParameterType = f.Int32;
        if(generic)
        {
            var parameter = new TypeParameter("T", 0, f.Box.Scope, f.Box);
            f.Box.TypeParametersList.Add(parameter);
            declaredParameterType = parameter;
            product = new ConstructedType(f.Box, [f.Int32]);
        }

        if(callerInfo)
        {
            declaredParameterType = new ClassType("String", "System", new Scope(null), null, null);
        }

        var argument = new Parameter("marker", declaredParameterType) { HasNativeDefault = true };
        if(callerInfo)
        {
            argument.AttributesList.Add(new AttributeData(
                new ClassType("CallerMemberNameAttribute", "System.Runtime.CompilerServices", new Scope(null), null, null), [], []));
        }

        var constructor = new Constructor("Box", f.Box, [argument], default)
        {
            DeclaringType = f.Box,
            NativeParameterDefaults = [callerInfo ? "fallback" : generic ? null : 90],
        };
        var name = complete ? "First" : "Second";
        var member = complete ? new PropertyResult(property, product, []) : null;
        var creation = new NewExpression(node, product, [], constructor,
        [
            new ObjectInitializerAssignment(node, "Before", Drop(f.Local("pending", f.Task)), f.Int32),
            new ObjectInitializerAssignment(node, name, BumpTemporary(), f.Int32, member: member),
        ], [f.Int32]);
        using var plan = LifetimeLowering.Enter(LifetimePlan.Empty);
        using var constructors = InitializerConstructors.Enter(new DiagnosticBag());

        var emitted = Emitted(HandBuiltModel.Block(Declare(f.Local("result", product), creation)));

        Assert.Equal(complete, InitializerConstructors.Used);
        if(complete)
        {
            var allocation = emitted.IndexOf("MistInitializerConstructors.", StringComparison.Ordinal);
            var call = emitted.IndexOf("_new();", StringComparison.Ordinal);
            var acquired = emitted.IndexOf("Lease __e", StringComparison.Ordinal);
            Assert.True(allocation >= 0 && allocation < call && call < acquired, emitted);

            var helpers = new CSharpWriter();
            InitializerConstructors.Emit(helpers);
            var declaration = helpers.ToString();
            if(callerInfo)
            {
                Assert.Contains("[System.Runtime.CompilerServices.CallerMemberName]", declaration, StringComparison.Ordinal);
                Assert.Contains(" marker = \"fallback\"", declaration, StringComparison.Ordinal);
            }
            else
            {
                Assert.Contains(generic ? "T marker = default" : "int marker = (int)(90)", declaration, StringComparison.Ordinal);
            }
        }
        else
        {
            Assert.Contains("new Box()", emitted, StringComparison.Ordinal);
        }
    }

    private InvocationExpression BumpTemporary()
    {
        var make = new Method("MakeLease", f.Lease, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var bump = new Method("Bump", f.Int32, [], default) { DeclaringType = f.Lease };
        var receiver = new MemberAccessExpression(HandBuiltModel.Node(), f.Call(make), bump.Name, f.Int32);
        return new InvocationExpression(HandBuiltModel.Node(), receiver, [], f.Int32, bump, []);
    }

    [Fact]
    public void AReadonlyArgumentToALocalInitializerEndsBeforeTheFollowingStatement()
    {
        var read = new Method("Read", f.Int32, [new Parameter("token", f.Token,
            new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.In))], default);
        var local = f.Local("n", f.Int32);
        using var plan = LifetimeLowering.Enter(LifetimePlan.Empty);
        var text = Emitted(HandBuiltModel.Block(Declare(local, f.Call(read, f.New(1))), Run(f.Call(f.Risky))));

        var call = text.IndexOf("Read(", StringComparison.Ordinal);
        Assert.True(call >= 0, text);
        var cleared = text.IndexOf(" = false;", call, StringComparison.Ordinal);
        Assert.True(cleared >= 0, text);
        var released = text.IndexOf(".Drop();", cleared, StringComparison.Ordinal);
        var following = text.IndexOf("Risky()", StringComparison.Ordinal);
        Assert.True(cleared >= 0 && cleared < released && released < following, text);
        Assert.Contains("finally", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ALocalTransferReleasesOnlyTheDestination()
    {
        var t = f.Local("t");
        var r = f.Local("r");

        Assert.Equal(
            """
            Token t = new Token(1);
            Token r = t;
            try
            {
            }
            finally
            {
                r.Drop();
            }
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(Declare(t, f.New(1)), Declare(r, Ref(t)))));
    }

    [Fact]
    public void ADropOnOneBranchClearsTheFlagThatGuardsTheRelease()
    {
        var t = f.Local("t");

        Assert.Equal(
            """
            Token t = new Token(1);
            var __e1 = true;
            try
            {
                if (flag)
                {
                    MistOwnership.Handed(t, ref __e1).Drop();
                }
            }
            finally
            {
                if (__e1)
                {
                    t.Drop();
                }
            }
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(Declare(t, f.New(1)), f.If(HandBuiltModel.Block(Run(Drop(t)))))));
    }

    [Fact]
    public void AReturnOnOneBranchHandsTheValueOnAndTheOtherPathReleasesIt()
    {
        var t = f.Local("t");

        Assert.Equal(
            """
            Token t = new Token(1);
            var __e1 = true;
            try
            {
                if (flag)
                {
                    return MistOwnership.Handed(t, ref __e1);
                }
                return new Token(2);
            }
            finally
            {
                if (__e1)
                {
                    t.Drop();
                }
            }
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(Declare(t, f.New(1)), f.If(HandBuiltModel.Block(Return(Ref(t)))), Return(f.New(2)))));
    }

    /// <summary>
    /// The flag is set only once the assignment has stored the value: a throw from the initializer
    /// finds it still clear, the first value already gone and the second never made.
    /// </summary>
    [Fact]
    public void AConsumedBindingTakesItsFreshValueAfterTheAssignment()
    {
        var t = f.Local("t");

        Assert.Equal(
            """
            Token t = new Token(1);
            var __e1 = true;
            try
            {
                MistOwnership.Handed(t, ref __e1).Drop();
                MistOwnership.Taken(t = new Token(2), ref __e1);
            }
            finally
            {
                if (__e1)
                {
                    t.Drop();
                }
            }
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(Declare(t, f.New(1)), Run(Drop(t)), Run(Assign(t, f.New(2))))));
    }

    [Fact]
    public void ADestinationDeclaredWithoutAValueStartsUnowned()
    {
        var r = f.Local("r");
        var t = f.Local("t");

        Assert.Equal(
            """
            Token r = default!;
            var __e1 = false;
            try
            {
                {
                    Token t = new Token(1);
                    MistOwnership.Taken(r = t, ref __e1);
                }
                Sink.Risky();
            }
            finally
            {
                if (__e1)
                {
                    r.Drop();
                }
            }
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(
                Declare(r, null),
                HandBuiltModel.Block(Declare(t, f.New(1)), Run(Assign(r, Ref(t)))),
                Run(f.Call(f.Risky)))));
    }

    /// <summary>
    /// The value is handed on once the argument after it that may still throw has been evaluated, so a
    /// throw from that argument finds it the caller's to release.
    /// </summary>
    [Fact]
    public void AnArgumentIsHandedOnAfterTheLastArgumentThatMayThrow()
    {
        var t = f.Local("t");

        Assert.Equal(
            """
            Token t = new Token(1);
            var __e1 = true;
            try
            {
                Sink.Pair(t, MistOwnership.Handed<int>(Sink.Risky(), ref __e1));
            }
            finally
            {
                if (__e1)
                {
                    t.Drop();
                }
            }
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(Declare(t, f.New(1)), Run(f.Call(f.Pair, Ref(t), f.Call(f.Risky))))));
    }

    [Theory]
    [InlineData(ByRefDirection.Ref, "ref", "HandedRef")]
    [InlineData(ByRefDirection.In, "in", "HandedIn")]
    [InlineData(ByRefDirection.Out, "out", "HandedOut")]
    public void ADelayedHandoffPreservesTheArgumentLocation(ByRefDirection direction, string keyword, string helper)
    {
        var token = f.Local("t");
        var declaration = Declare(token, f.New(1));
        var array = f.Model.Interner.GetOrCreateConstructedType(f.Model.Type("Array<,>"), [f.Int32]);
        var location = new IndexExpression(HandBuiltModel.Node(), Ref(f.Local("items", array)), f.Call(f.Risky), f.Int32);
        var parameter = new Parameter("n", f.Int32, new ParameterModifier(direction == ByRefDirection.In, true, OwnershipKind.Unrestricted, direction));
        var pair = new Method("Pair", f.Void, [Owned("t", f.Token), parameter], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement> { [token] = declaration });
        plan.Owe(token);
        plan.Mark(location, token, owned: false, atArgument: true);

        using var active = LifetimeLowering.Enter(plan);
        var text = Emitted(HandBuiltModel.Block(declaration, Run(f.Call(pair, Ref(token), location))));

        Assert.Contains($"Sink.Pair(t, {keyword} MistOwnership.{helper}({keyword} items[Sink.Risky()], ref __e1));", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ADelayedValueHandoffCarriesTheTargetTypeAcrossTheSwitch()
    {
        var token = f.Local("t");
        var declaration = Declare(token, f.New(1));
        var node = HandBuiltModel.Node();
        var later = new SwitchExpression(node, f.Condition(),
            [new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, f.Call(f.Risky))], f.Int32);
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement> { [token] = declaration });
        plan.Owe(token);
        plan.Mark(later, token, owned: false, atArgument: true);

        using var active = LifetimeLowering.Enter(plan);
        var text = Emitted(HandBuiltModel.Block(declaration, Run(f.Call(f.Pair, Ref(token), later))));

        Assert.Contains("Sink.Pair(t, MistOwnership.Handed<int>(flag switch", text, StringComparison.Ordinal);
        Assert.Contains("=> Sink.Risky() }, ref __e1));", text, StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyTheSelectedGuardClearsAfterTheLaterArgument()
    {
        var first = f.Local("first");
        var second = f.Local("second");
        var firstDeclaration = Declare(first, f.New(1));
        var secondDeclaration = Declare(second, f.New(2));
        var left = Ref(first);
        var right = Ref(second);
        var node = HandBuiltModel.Node();
        var choice = new SwitchExpression(node, f.Condition(),
            [new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), f.Condition(), left),
                new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, right)], f.Token);
        var later = f.Call(f.Risky);
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement> { [first] = firstDeclaration, [second] = secondDeclaration });
        var selection = new ArgumentSelection(later, [left, right]);
        plan.DeferSelection(selection, left, first, null);
        plan.DeferSelection(selection, right, second, null);

        using var active = LifetimeLowering.Enter(plan);
        var text = Emitted(HandBuiltModel.Block(firstDeclaration, secondDeclaration, Run(f.Call(f.Pair, choice, later))));

        Assert.Contains("var __e2 = 0;", text, StringComparison.Ordinal);
        Assert.Contains("=> MistOwnership.Selected(first, ref __e2, 1), var _ => MistOwnership.Selected(second, ref __e2, 2) }", text, StringComparison.Ordinal);
        Assert.Contains("MistOwnership.Handed<int>(MistOwnership.Handed<int>(Sink.Risky(), ref __e3, __e2 == 2), ref __e1, __e2 == 1)", text, StringComparison.Ordinal);
    }

    [Fact]
    public void AValueHandedOnBeforeAnythingCanThrowNeedsNoRelease()
    {
        var t = f.Local("t");

        Assert.Equal(
            """
            Token t = new Token(1);
            Sink.Take(t);
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(Declare(t, f.New(1)), Run(f.Call(f.Take, Ref(t))))));
    }

    /// <summary>
    /// Each release sits inside the try of every binding declared before it, guarded or not, so the last
    /// declared is the first released.
    /// </summary>
    [Fact]
    public void ReleasesStayInReverseDeclarationOrder()
    {
        var first = f.Local("first");
        var second = f.Local("second");
        var third = f.Local("third");

        Assert.Equal(
            """
            Token first = new Token(1);
            try
            {
                Token second = new Token(2);
                var __e1 = true;
                try
                {
                    Token third = new Token(3);
                    try
                    {
                        if (flag)
                        {
                            MistOwnership.Handed(second, ref __e1).Drop();
                        }
                    }
                    finally
                    {
                        third.Drop();
                    }
                }
                finally
                {
                    if (__e1)
                    {
                        second.Drop();
                    }
                }
            }
            finally
            {
                first.Drop();
            }
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(
                Declare(first, f.New(1)),
                Declare(second, f.New(2)),
                Declare(third, f.New(3)),
                f.If(HandBuiltModel.Block(Run(Drop(second)))))));
    }

    [Fact]
    public void ALoopLocalIsReleasedPerIterationAndOnBreak()
    {
        var t = f.Local("t");

        Assert.Equal(
            """
            while (flag)
            {
                Token t = new Token(1);
                var __e1 = true;
                try
                {
                    if (flag)
                    {
                        break;
                    }
                    Sink.Take(MistOwnership.Handed(t, ref __e1));
                }
                finally
                {
                    if (__e1)
                    {
                        t.Drop();
                    }
                }
            }
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(f.While(HandBuiltModel.Block(
                Declare(t, f.New(1)),
                f.If(HandBuiltModel.Block(new BreakStatement())),
                Run(f.Call(f.Take, Ref(t))))))));
    }

    [Fact]
    public void LendingKeepsAnUnconditionalRelease()
    {
        var t = f.Local("t");

        Assert.Equal(
            """
            Token t = new Token(1);
            try
            {
                Sink.Lend(t);
                Sink.Risky();
            }
            finally
            {
                t.Drop();
            }
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(Declare(t, f.New(1)), Run(f.Call(f.Lend, Ref(t))), Run(f.Call(f.Risky)))));
    }

    [Fact]
    public void ALeaseReleasesNothingAndItsLenderReleasesOnce()
    {
        var t = f.Local("t");
        var v = f.Local("v", ownership: OwnershipKind.Frozen);

        Assert.Equal(
            """
            Token t = new Token(1);
            try
            {
                Token v = t;
                Sink.Risky();
            }
            finally
            {
                t.Drop();
            }
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(Declare(t, f.New(1)), Declare(v, Ref(t)), Run(f.Call(f.Risky)))));
    }

    /// <summary>
    /// Relevant is aliasable and dropped through every reference; affine and unrestricted are never
    /// dropped at scope exit. None of the three has its obligation moved by a local transfer.
    /// </summary>
    [Fact]
    public void OtherDisciplinesKeepTheirScopeExitRules()
    {
        var s = f.Local("s", f.Shared);
        var alias = f.Local("alias", f.Shared);
        var once = f.Local("once", f.Once);
        var plain = f.Local("plain", f.Plain);

        Assert.Equal(
            """
            Shared s = new Shared(1);
            try
            {
                Shared alias = s;
                try
                {
                    Once once = new Once(2);
                    Plain plain = new Plain(3);
                }
                finally
                {
                    alias.Drop();
                }
            }
            finally
            {
                s.Drop();
            }
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(
                Declare(s, f.New(1, f.Shared)),
                Declare(alias, Ref(s)),
                Declare(once, f.New(2, f.Once)),
                Declare(plain, f.New(3, f.Plain)))));
    }

    /// <summary>
    /// A task keeps the obligation its promotion reads: a Task or ValueTask held to the end is awaited
    /// unconditionally beside a guarded linear local, one awaited by its own Drop is not awaited again,
    /// and every one owing something at its end is among the bindings a promotion reads.
    /// </summary>
    [Fact]
    public void TasksBesideAGuardedLinearLocalKeepTheirCompletion()
    {
        var task = Task("Task<>", SubstructuralDiscipline.Relevant);
        var valueTask = Task("ValueTask<>", SubstructuralDiscipline.Linear);
        var pending = f.Local("pending", task);
        var joined = f.Local("joined", valueTask);
        var awaited = f.Local("awaited", valueTask);
        var t = f.Local("t");
        var body = HandBuiltModel.Block(
            Declare(pending, f.Call(Producer(task))),
            Declare(joined, f.Call(Producer(valueTask))),
            Declare(awaited, f.Call(Producer(valueTask))),
            Declare(t, f.New(1)),
            Run(Drop(awaited)),
            f.If(HandBuiltModel.Block(Run(Drop(t)))));

        var emitted = Emitted(body);

        Assert.Equal(
            ["await awaited;", "if (__e1)", "t.Drop();", "await joined;", "await pending;"],
            emitted.Split('\n')
                .Select(line => line.Trim())
                .Where(line => line.StartsWith("await ", StringComparison.Ordinal) || line is "if (__e1)" or "t.Drop();"));
        Assert.Equal(["pending", "joined", "t"], DropInsertion.ReleasedBindings(body).Select(declaration => declaration.Local.Name));
    }

    private IMistType Task(string definition, SubstructuralDiscipline discipline)
    {
        var type = f.Model.Type(definition);
        type.Modifiers = new() { Discipline = discipline, IsIntrinsic = true };

        if(!type.MethodsList.Exists(method => method.Name == "Drop"))
        {
            type.MethodsList.Add(new Method("Drop", f.Int32, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = type });
        }

        return f.Model.Interner.GetOrCreateConstructedType(type, [f.Int32]);
    }

    private Method Producer(IMistType returns)
    {
        var method = new Method("Produce", returns, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        return method;
    }
}