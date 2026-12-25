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
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.FrameFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class StackSuspensionTests
{
    private readonly FrameFragments f = new();
    private readonly Method slow;
    private readonly Method both;
    private readonly LocalVariable span;

    public StackSuspensionTests()
    {
        slow = new Method("Slow", f.Integer, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Box };
        both = new Method("Both", f.Integer, [new Parameter("s", f.Span), new Parameter("n", f.Integer)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Box };
        span = Local("s", f.Span);
        f.SpanDefinition.FieldsList.Add(new Field("length", f.Integer, OwnershipKind.Unrestricted, default) { DeclaringType = f.SpanDefinition });
    }

    [Theory]
    [InlineData("read after the await", "read after the await")]
    [InlineData("held as an earlier argument", "evaluated before the await")]
    [InlineData("target of the awaited value", "evaluated before the await")]
    [InlineData("iterated by a loop that awaits", "loop that iterates it")]
    [InlineData("read in the next round", "read after the await")]
    [InlineData("swapped with an awaited element", "evaluated before the await")]
    [InlineData("replaced at an awaited index", "evaluated before the await")]
    public void ASpanThatMustSurviveAnImplicitAwaitIsRefusedAtTheUse(string shape, string reason)
    {
        Statement[] use = shape switch
        {
            "read after the await" => [Run(Slow()), Run(Ref(span, 37))],
            "held as an earlier argument" => [Run(Call(both, null, 0, Ref(span, 37), Slow()))],
            "target of the awaited value" => [Run(Assign(f.Element(Ref(span, 37)), Slow()))],
            "iterated by a loop that awaits" =>
                [new ForEachStatement(Local("x", f.Integer), Ref(span, 37), HandBuiltModel.Block(Run(Slow())))],
            "swapped with an awaited element" => [Run(Swap(f.Element(Ref(span, 37)), AwaitedElement(Ref(Local("a", f.Array)))))],
            "replaced at an awaited index" =>
                [Run(new ReplaceExpression(HandBuiltModel.Node(), AwaitedElement(Ref(span, 37)), HandBuiltModel.Literal(f.Integer, 5L), f.Integer))],
            _ => [new WhileStatement(HandBuiltModel.Literal(f.Model.Type("Boolean")), HandBuiltModel.Block(Run(Ref(span, 37)), Run(Slow())))],
        };

        var diagnostic = Assert.Single(Judge([Declare(span, f.Stackalloc()), .. use]));

        Assert.Equal(BackendDiagnostics.StackValueAcrossAwait.Number, diagnostic.Number);
        Assert.Contains("keep 's' across an await", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains(reason, diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Theory]
    [InlineData("finished before the await")]
    [InlineData("assigned again after the await")]
    [InlineData("evaluated after the await and never before")]
    [InlineData("left by the round that awaits")]
    [InlineData("swapped after the await")]
    public void ASpanNoAwaitSeparatesFromItsUseIsAdmitted(string shape)
    {
        Statement[] body = shape switch
        {
            "finished before the await" => [Declare(span, f.Stackalloc()), Run(Ref(span)), Run(Slow())],
            "assigned again after the await" =>
                [Declare(span, f.Stackalloc()), Run(Slow()), Run(Assign(Ref(span), f.Stackalloc())), Run(Ref(span))],
            "evaluated after the await and never before" => [Run(Slow()), Declare(span, f.Stackalloc()), Run(Ref(span))],
            "swapped after the await" => [Run(Slow()), Declare(span, f.Stackalloc()), Run(Swap(f.Element(Ref(span)), f.Element(Ref(Local("a", f.Array)))))],
            _ => [Declare(span, f.Stackalloc()), new ForEachStatement(Local("x", f.Integer), Ref(span), HandBuiltModel.Block(Return(Slow())))],
        };

        Assert.Empty(Judge(body));
    }

    [Theory]
    [InlineData(true, true, 1)]
    [InlineData(true, false, 0)]
    [InlineData(false, true, 0)]
    public void ARefStructEnumeratorIsRefusedWhereTheLoopAwaitsWithNoOtherStackValue(bool awaits, bool isRef, int expected)
    {
        var walk = HandBuiltModel.Struct("Walk");
        walk.Modifiers = new MemberModifiers { IsRef = isRef };
        var loop = new ForEachStatement(Local("x", f.Integer), Ref(Local("q", f.Box), 37), HandBuiltModel.Block(awaits ? [Run(Slow())] : []))
        {
            GetEnumerator = new Method("GetEnumerator", walk, [], default) { DeclaringType = f.Box },
        };

        var found = Judge([Run(Slow()), loop]);

        Assert.Equal(expected, found.Count);
        Assert.All(found, diagnostic => Assert.Contains("keep 'q' across an await: the loop that iterates it awaits", diagnostic.Message, StringComparison.Ordinal));
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [InlineData("leaves the loop", 1)]
    [InlineData("leaves the method", 1)]
    [InlineData("leaves from a branch", 1)]
    [InlineData("leaves a loop nested in it", 0)]
    [InlineData("leaves whatever the branch does", 0)]
    [InlineData("leaves before the task starts", 0)]
    [InlineData("leaves after awaiting in place", 0)]
    public void AnEnumeratorIsRefusedWhereCSharpHasAPendingTasksExitRunOnIntoTheNextRound(string shape, int expected)
    {
        var walk = HandBuiltModel.Struct("Walk");
        walk.Modifiers = new MemberModifiers { IsRef = true };
        var pending = Call(new Method("Later", f.Model.Interner.GetOrCreateConstructedType(f.Model.Type("Task<>"), [f.Integer]), [],
            new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Box }, null, 0);
        var condition = HandBuiltModel.Literal(f.Model.Type("Boolean"));
        Statement leave = new BreakStatement();
        Statement[] body = shape switch
        {
            "leaves the loop" => [Run(pending), leave],
            "leaves the method" => [Run(pending), Return(HandBuiltModel.Literal(f.Integer, 1))],
            "leaves from a branch" => [new IfStatement(condition, HandBuiltModel.Block(Run(pending), leave), null)],
            "leaves a loop nested in it" => [new WhileStatement(condition, HandBuiltModel.Block(Run(pending), leave)), leave],
            "leaves whatever the branch does" => [new IfStatement(condition, HandBuiltModel.Block(Run(pending), leave), null), leave],
            "leaves before the task starts" => [new IfStatement(condition, HandBuiltModel.Block(leave), null), HandBuiltModel.Block(Run(pending)), leave],
            _ => [Run(Slow()), leave],
        };
        var loop = new ForEachStatement(Local("x", f.Integer), Ref(Local("q", f.Box), 37), HandBuiltModel.Block(body))
        {
            GetEnumerator = new Method("GetEnumerator", walk, [], default) { DeclaringType = f.Box },
        };

        var found = Judge([Run(Slow()), loop]);

        Assert.Equal(expected, found.Count);
        Assert.All(found, diagnostic => Assert.Contains("keep 'q' across an await: the loop that iterates it awaits", diagnostic.Message, StringComparison.Ordinal));
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [InlineData("before the await", "it ends with the expression that makes it, after the await")]
    [InlineData("after the await", null)]
    [InlineData("on the path that does not await", null)]
    [InlineData("in the round before the await", null)]
    [InlineData("after the await, for a value that may keep it", "'c' may keep it until its scope ends")]
    public void ALentTemporaryIsRefusedWhereItsDeclarationHoldsItOverAnAwait(string made, string? reason)
    {
        var lease = HandBuiltModel.Struct("Lease");
        lease.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear, IsRef = true };
        lease.MethodsList.Add(new Method("Drop", f.Model.Type("Void"), [], default) { DeclaringType = lease });
        var keeps = made.EndsWith("may keep it", StringComparison.Ordinal);
        var peek = Static("Peek", keeps ? f.Holder : f.Integer, new Parameter("n", f.Integer),
            new Parameter("t", lease, new ParameterModifier(IsReadonly: false, IsRef: false, OwnershipKind.Frozen)));
        var pair = Static("Pair", f.Integer, new Parameter("a", f.Integer), new Parameter("b", f.Integer));
        var one = HandBuiltModel.Literal(f.Integer, 1);
        var temporary = Call(Static("MakeLease", lease), null, 37);
        Expression initializer = made switch
        {
            "before the await" => Call(pair, null, 0, Call(peek, HandBuiltModel.Literal(f.Box), 0, one, temporary), Slow()),
            "after the await" => Call(pair, null, 0, Slow(), Call(peek, HandBuiltModel.Literal(f.Box), 0, one, temporary)),
            _ when keeps => Call(peek, HandBuiltModel.Literal(f.Box), 0, Slow(), temporary),
            _ => new SwitchExpression(HandBuiltModel.Node(), one,
                [
                    new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Integer, null), HandBuiltModel.Literal(f.Model.Type("Boolean")), Call(peek, HandBuiltModel.Literal(f.Box), 0, one, temporary)),
                    new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Integer, null), null, Slow()),
                ], f.Integer),
        };
        Statement declaration = Declare(Local("c", initializer.Type), initializer);
        var found = Judge(made.StartsWith("in the round", StringComparison.Ordinal)
            ? [new WhileStatement(HandBuiltModel.Literal(f.Model.Type("Boolean")), HandBuiltModel.Block(declaration))]
            : [declaration]);

        Assert.Equal(reason is null ? 0 : 1, found.Count);
        Assert.All(found, diagnostic => Assert.Contains(" across an await: ", diagnostic.Message, StringComparison.Ordinal));
        Assert.All(found, diagnostic => Assert.Contains(reason!, diagnostic.Message, StringComparison.Ordinal));
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [InlineData("read after the await", 1)]
    [InlineData("finished before the await", 0)]
    [InlineData("in a lambda that blocks instead", 0)]
    [InlineData("in a lambda that returns a task", 1)]
    public void ASpanOwnedByAnAsyncBlockCannotCrossAnAwaitOfTheBlock(string shape, int expected)
    {
        var task = f.Model.Interner.GetOrCreateConstructedType(f.Model.Type("Task<>"), [f.Integer]);
        Statement[] rest = shape == "finished before the await" ? [Run(Ref(span, 37)), Return(Slow())] : [Run(Slow()), Return(Ref(span, 37))];
        Expression root = new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block([Declare(span, f.Stackalloc()), .. rest]), task, isValueTask: false);
        if(shape.StartsWith("in a lambda", StringComparison.Ordinal))
        {
            var returns = shape.EndsWith("a task", StringComparison.Ordinal) ? task : f.Integer;
            root = new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(Run(root)), false, f.Model.Interner.GetOrCreateFunctionType([], returns));
        }

        var found = Judge(Run(root));

        Assert.Equal(expected, found.Count);
        Assert.All(found, diagnostic => Assert.Contains("keep 's' across an await: it is read after the await", diagnostic.Message, StringComparison.Ordinal));
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyTheFieldsReadAfterTheAwaitNeedAssigningAgain(bool assigned)
    {
        var holder = Local("h", f.Holder);
        Statement[] rewrite = assigned ? [Run(Assign(Member(Ref(holder), f.Data), f.Stackalloc()))] : [];
        var found = Judge([Declare(holder, f.NewHolder(f.Stackalloc())), Run(Slow()), .. rewrite, Run(Member(Ref(holder), f.Data, 37))]);

        Assert.Equal(assigned ? 0 : 1, found.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARefStructWithNoFieldsIsHeldWhole(bool assigned)
    {
        var empty = HandBuiltModel.Struct("Marker");
        empty.Modifiers = new MemberModifiers { IsRef = true };
        var marker = Local("m", empty);
        var fresh = HandBuiltModel.Literal(empty);
        Statement[] rewrite = assigned ? [Run(Assign(Ref(marker), fresh))] : [];

        Assert.Equal(assigned ? 0 : 1, Judge([Declare(marker, fresh), Run(Slow()), .. rewrite, Run(Ref(marker, 37))]).Count);
    }

    [Theory]
    [InlineData(true, false, 1)]
    [InlineData(false, false, 0)]
    [InlineData(true, true, 0)]
    public void ASpanParameterIsRefusedOnlyWhereTheMethodAwaits(bool awaits, bool byRef, int expected)
    {
        var parameter = new Parameter("s", f.Span, new ParameterModifier(IsReadonly: false, IsRef: byRef, OwnershipKind.Unrestricted));
        var found = Judge(Use([parameter], f.Integer, Return(awaits ? Slow() : HandBuiltModel.Literal(f.Integer, 1))));

        Assert.Equal(expected, found.Count);
        Assert.All(found, diagnostic => Assert.Contains("keep 's' across an await: it is a parameter of 'Use'", diagnostic.Message, StringComparison.Ordinal));
        Assert.All(found, diagnostic => Assert.Equal(21, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARefStructResultIsRefusedOnlyWhereTheMethodAwaits(bool awaits)
    {
        Statement[] body = [.. awaits ? [Run(Slow())] : (Statement[])[], Return(f.Stackalloc())];
        var found = Judge(Use([], f.Span, body));

        Assert.Equal(awaits ? 1 : 0, found.Count);
        Assert.All(found, diagnostic => Assert.Contains("the result of 'Use'", diagnostic.Message, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAsyncLambdaCannotTakeOrReturnASpan(bool takes)
    {
        var task = f.Model.Interner.GetOrCreateConstructedType(f.Model.Type("Task<>"), [takes ? f.Integer : f.Span]);
        var parameters = takes ? new[] { Local("z", f.Span) } : [];
        var lambda = new LambdaExpression(HandBuiltModel.Node(37), parameters, HandBuiltModel.Literal(f.Integer, 1), null, false,
            f.Model.Interner.GetOrCreateFunctionType([.. parameters.Select(parameter => parameter.Type)], task))
        { IsAsync = true };

        var diagnostic = Assert.Single(Judge(Run(lambda)));

        Assert.Contains(takes ? "'z' across an await" : "the result of this lambda", diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Fact]
    public void ASpanReceiverOfAnExtensionMethodThatAwaitsIsRefused()
    {
        var block = new ExtensionBlock("self", "Probe", new ProgramModel.Model.Scopes.Scope(null), null) { ResolvedReceiverType = f.Span };
        var method = new Method("Use", f.Integer, [], default) { DeclaringBlock = block, Body = HandBuiltModel.Block(Return(Slow())), DeclarationNode = HandBuiltModel.Node(21) };
        block.MethodsList.Add(method);

        Assert.Contains("keep 'self' across an await: it is the receiver of 'Use'", Assert.Single(Judge(method, block)).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false, false, 1)]
    [InlineData(true, false, false, 1)]
    [InlineData(false, true, false, 0)]
    [InlineData(false, false, true, 0)]
    public void ARefStructsOwnMethodThatAwaitsIsRefusedOnce(bool markedAsync, bool isStatic, bool reachesThis, int expected)
    {
        var use = new Method("Use", f.Integer, [], new MemberModifiers { IsStatic = isStatic, IsAsync = markedAsync })
        {
            DeclaringType = f.Holder,
            Body = HandBuiltModel.Block([.. reachesThis ? [Run(new FieldReferenceExpression(HandBuiltModel.Node(), f.Data))] : (Statement[])[], Return(Slow())]),
            DeclarationNode = HandBuiltModel.Node(21),
        };

        var found = Judge(use);

        Assert.Equal(expected, found.Count(diagnostic => diagnostic.Message.Contains("keep 'this' across an await: it is the receiver of 'Use'", StringComparison.Ordinal)));
        Assert.Equal(expected, found.Count);
        Assert.All(found, diagnostic => Assert.Equal(21, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [InlineData(true, true, 1)]
    [InlineData(true, false, 0)]
    [InlineData(false, true, 0)]
    public void ADefaultThatAwaitsIsRefusedAtTheRefStructThatInheritsIt(bool awaits, bool isRef, int expected)
    {
        var shape = new AbstractType("Goes", "Probe", new ProgramModel.Model.Scopes.Scope(null), null, null);
        shape.MethodsList.Add(new Method("Go", f.Integer, [], new MemberModifiers { IsAsync = awaits })
        {
            DeclaringType = shape,
            Body = HandBuiltModel.Block(Return(HandBuiltModel.Literal(f.Integer, 1))),
        });
        var conformer = Runner(isRef);
        conformer.BaseAbstractTypes.Add(shape);

        var found = JudgeTypes(conformer);

        Assert.Equal(expected, found.Count);
        Assert.All(found, diagnostic => Assert.Contains("keep 'Runner' across an await: it is the receiver of the default 'Go'", diagnostic.Message, StringComparison.Ordinal));
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [InlineData("method", true, 1)]
    [InlineData("method marked async", true, 1)]
    [InlineData("getter", true, 1)]
    [InlineData("setter", true, 1)]
    [InlineData("method", false, 0)]
    [InlineData("getter", false, 0)]
    [InlineData("static method", true, 0)]
    [InlineData("static getter", true, 0)]
    [InlineData("method that does not await", true, 0)]
    [InlineData("getter that does not await", true, 0)]
    [InlineData("method that reaches this", true, 0)]
    public void AMemberThatAwaitsIsRefusedAtTheRefStructThatAbsorbsIt(string member, bool isRef, int expected)
    {
        var runner = Runner(isRef);
        var ancestor = Ancestor(member);
        runner.BaseType = ancestor;
        var found = JudgeTypes(ancestor, runner);

        Assert.Equal(expected, found.Count);
        Assert.All(found, diagnostic => Assert.Equal(BackendDiagnostics.StackValueAcrossAwait.Number, diagnostic.Number));
        Assert.All(found, diagnostic => Assert.Contains(
            $"keep 'Runner' across an await: it is the receiver of the inherited {(member.StartsWith("method", StringComparison.Ordinal) ? "method" : "property")} 'Go'",
            diagnostic.Message, StringComparison.Ordinal));
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [InlineData(false, "Runner")]
    [InlineData(true, "Middle")]
    public void AMemberAbsorbedThroughAChainIsRefusedAtTheFirstRefStruct(bool middleIsRef, string refused)
    {
        var middle = Runner(middleIsRef, "Middle");
        var ancestor = Ancestor("method");
        middle.BaseType = ancestor;
        var runner = Runner(isRef: true);
        runner.BaseType = middle;

        Assert.Contains($"keep '{refused}' across an await", Assert.Single(JudgeTypes(ancestor, middle, runner)).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void ARefReturnIsRefusedAtTheAwaitItCannotCross(bool awaits, bool isReadonly)
    {
        var use = new Method("Use", f.Integer, [], new MemberModifiers { IsRef = true, IsReadonly = isReadonly })
        {
            DeclaringType = f.Box,
            Body = HandBuiltModel.Block([.. awaits ? [Run(Call(slow, null, 37))] : (Statement[])[], Return(new FieldReferenceExpression(HandBuiltModel.Node(), f.Value), isRef: true)]),
            DeclarationNode = HandBuiltModel.Node(21),
        };

        var found = Judge(use);

        Assert.Equal(awaits ? 1 : 0, found.Count);
        Assert.All(found, diagnostic => Assert.Equal(BackendDiagnostics.AsyncMemberPosition.Number, diagnostic.Number));
        Assert.All(found, diagnostic => Assert.Contains("a method that returns by reference", diagnostic.Message, StringComparison.Ordinal));
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [InlineData("public", "break after the await", 1)]
    [InlineData("public", "return after the await", 1)]
    [InlineData("internal", "break after the await", 1)]
    [InlineData("interface", "break after the await", 1)]
    [InlineData("none", "break after the await", 0)]
    [InlineData("private", "break after the await", 0)]
    [InlineData("static", "break after the await", 0)]
    [InlineData("with a result", "break after the await", 0)]
    [InlineData("with a parameter", "break after the await", 0)]
    [InlineData("public", "break before the await", 0)]
    public void ARefStructEnumeratorIsKeptAcrossTheAwaitOfABodyThatLeavesOnlyToBeDisposed(string dispose, string body, int expected)
    {
        var walk = HandBuiltModel.Struct("Walk");
        walk.Modifiers = new MemberModifiers { IsRef = true };
        if(dispose == "interface")
        {
            walk.BaseAbstractTypes.Add(new AbstractType("IDisposable", "System", new ProgramModel.Model.Scopes.Scope(null), null, null));
        }
        else if(dispose != "none")
        {
            var accessibility = dispose switch
            {
                "private" => Accessibility.Private,
                "internal" => Accessibility.Internal,
                _ => Accessibility.Public,
            };
            walk.MethodsList.Add(new Method("Dispose", dispose == "with a result" ? f.Integer : f.Model.Type("Void"),
                dispose == "with a parameter" ? [new Parameter("n", f.Integer)] : [],
                new MemberModifiers { Accessibility = accessibility, IsStatic = dispose == "static" })
            { DeclaringType = walk });
        }

        Statement[] statements = body switch
        {
            "break after the await" => [Run(Slow()), new BreakStatement()],
            "return after the await" => [Run(Slow()), Return(HandBuiltModel.Literal(f.Integer, 1L))],
            _ => [new BreakStatement()],
        };
        var loop = new ForEachStatement(Local("x", f.Integer), Ref(Local("q", f.Box), 37), HandBuiltModel.Block(statements))
        {
            GetEnumerator = new Method("GetEnumerator", walk, [], default) { DeclaringType = f.Box },
        };

        var found = Judge([loop, Run(Slow())]);

        Assert.Equal(expected, found.Count);
        Assert.All(found, diagnostic => Assert.Contains("keep 'q' across an await: the loop that iterates it awaits", diagnostic.Message, StringComparison.Ordinal));
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [InlineData("read before the await", 1)]
    [InlineData("lent before the await", 1)]
    [InlineData("read for the awaited argument", 1)]
    [InlineData("read before the await of a return", 1)]
    [InlineData("read before the await of a condition", 1)]
    [InlineData("read before the await of a loop condition", 1)]
    [InlineData("read before the await of a field's lambda", 1)]
    [InlineData("read after the await", 0)]
    [InlineData("read after the await of a field's lambda", 0)]
    [InlineData("read where only another branch awaits", 0)]
    [InlineData("read by a condition whose body awaits", 0)]
    [InlineData("read by a loop condition whose body awaits", 0)]
    public void ATemporaryThatEndsAfterAnAwaitOfItsOwnExpressionIsRefusedWhereItIsMade(string shape, int expected)
    {
        var lease = HandBuiltModel.Struct("Lease");
        lease.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear, IsRef = true };
        lease.MethodsList.Add(new Method("Drop", f.Model.Type("Void"), [], default) { DeclaringType = lease });
        var isStatic = new MemberModifiers { IsStatic = true };
        var make = new Method("Make", lease, [], isStatic) { DeclaringType = f.Box };
        var look = new Method("Look", f.Integer, [new Parameter("l", lease, new ParameterModifier(IsReadonly: false, IsRef: false, OwnershipKind.Frozen))], isStatic) { DeclaringType = f.Box };
        var later = new Method("Later", f.Integer, [new Parameter("n", f.Integer)], isStatic) { DeclaringType = f.Box };
        var read = Call(new Method("Count", f.Integer, [], default) { DeclaringType = lease }, Call(make, null, 37), 0);
        var enters = new BinaryExpression(HandBuiltModel.Node(), read, BinaryOperatorKind.Equal, HandBuiltModel.Literal(f.Integer, 1L), f.Model.Type("Boolean"));
        var suspends = new BinaryExpression(HandBuiltModel.Node(), read, BinaryOperatorKind.Equal, Slow(), f.Model.Type("Boolean"));
        var choice = new SwitchExpression(HandBuiltModel.Node(), Ref(Local("k", f.Integer)),
        [
            new SwitchArm(HandBuiltModel.Node(), new ComparisonPattern(HandBuiltModel.Node(), f.Integer, ComparisonKind.Equal, HandBuiltModel.Literal(f.Integer, 1L)), null, read),
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Integer, null), null, Slow()),
        ], f.Integer);
        var idle = HandBuiltModel.Block();
        var body = HandBuiltModel.Block(Run(Slow()));
        var statement = shape switch
        {
            "read before the await" => Declare(Local("x", f.Integer), Sum(read, Slow())),
            "lent before the await" => Run(Sum(Call(look, null, 0, Call(make, null, 37)), Slow())),
            "read for the awaited argument" => Declare(Local("x", f.Integer), Call(later, null, 0, read)),
            "read before the await of a return" => Return(Sum(read, Slow())),
            "read before the await of a condition" => new IfStatement(suspends, idle, null),
            "read before the await of a loop condition" => new WhileStatement(suspends, idle),
            "read after the await" => Return(Sum(Slow(), read)),
            "read before the await of a field's lambda" => Kept(Sum(read, Slow())),
            "read after the await of a field's lambda" => Kept(Sum(Slow(), read)),
            "read where only another branch awaits" => Return(choice),
            "read by a condition whose body awaits" => new IfStatement(enters, body, null),
            _ => new WhileStatement(enters, body),
        };
        f.Box.MethodsList.Add(later);
        f.Model.Model.TaskDrops.RecordDrop(later);

        var found = Judge(statement);

        Assert.Equal(expected, found.Count);
        Assert.All(found, diagnostic => Assert.Contains("keep this 'Lease' across an await: it ends with the expression that makes it", diagnostic.Message, StringComparison.Ordinal));
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [InlineData("while", "owned", true, 1)]
    [InlineData("for", "owned", true, 1)]
    [InlineData("while", "owned", false, 0)]
    [InlineData("while", "copyable", true, 0)]
    public void ALoopThatMustHoldItsTestedTemporaryAcrossAnAwaitIsRefusedWhereItIsMade(string loop, string bound, bool awaits, int expected)
    {
        var lease = HandBuiltModel.Struct("Lease");
        lease.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear, IsRef = true };
        lease.MethodsList.Add(new Method("Drop", f.Model.Type("Void"), [], default) { DeclaringType = lease });
        var make = new Method("Make", lease, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Box };
        var type = bound == "owned" ? HandBuiltModel.OwnedStruct("Seal") : f.Integer;
        var read = Call(new Method("Read", type, [], default) { DeclaringType = lease }, Call(make, null, 37), 0);
        var condition = new IsPatternExpression(HandBuiltModel.Node(), read, new TypeTestPattern(HandBuiltModel.Node(), type, Local("t", type)), f.Model.Type("Boolean"));
        var body = awaits ? HandBuiltModel.Block(Run(Slow())) : HandBuiltModel.Block();

        var found = Judge(loop == "while" ? new WhileStatement(condition, body, conditionBinds: true) : new ForStatement(null, condition, null, body), Run(Slow()));

        Assert.Equal(expected, found.Count);
        Assert.All(found, diagnostic => Assert.Contains("keep this 'Lease' across an await: the loop that tests it awaits", diagnostic.Message, StringComparison.Ordinal));
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [InlineData("scope", true, "its scope releases it after the await")]
    [InlineData("scope", false, null)]
    [InlineData("while", true, null)]
    [InlineData("for", true, null)]
    public void AFreshRelevantReceiverIsRefusedOnlyWhereItsOwnScopeAwaits(string scope, bool awaits, string? reason)
    {
        var view = HandBuiltModel.Struct("View");
        view.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant, IsRef = true };
        view.MethodsList.Add(new Method("Drop", f.Model.Type("Void"), [], default) { DeclaringType = view });
        var boolean = f.Model.Type("Boolean");
        var read = Call(new Method("Read", scope == "scope" ? f.Integer : boolean, [], default) { DeclaringType = view }, Call(Static("Make", view), null, 37), 0);
        var body = HandBuiltModel.Block(Run(Slow()));

        var found = Judge(scope switch
        {
            "while" => [new WhileStatement(read, body)],
            "for" => [new ForStatement(null, read, null, body)],
            _ => awaits ? [Run(read), Run(Slow())] : [Run(Slow()), Run(read)],
        });

        Assert.Equal(reason is null ? 0 : 1, found.Count);
        Assert.All(found, diagnostic => Assert.Contains($"keep this 'View' across an await: {reason}", diagnostic.Message, StringComparison.Ordinal));
    }

    private Statement Kept(Expression result)
    {
        var task = f.Model.Interner.GetOrCreateConstructedType(f.Model.Type("Task<>"), [f.Integer]);
        var function = f.Model.Interner.GetOrCreateFunctionType([], task);
        f.Box.FieldsList.Add(new Field("make", function, OwnershipKind.Unrestricted, default)
        {
            DeclaringType = f.Box,
            Initializer = new LambdaExpression(HandBuiltModel.Node(), [], result, null, false, function) { IsAsync = true },
        });
        return Return(HandBuiltModel.Literal(f.Integer, 1));
    }

    private BinaryExpression Sum(Expression left, Expression right)
    {
        return new BinaryExpression(HandBuiltModel.Node(), left, BinaryOperatorKind.Add, right, f.Integer);
    }

    private InvocationExpression Slow()
    {
        return Call(slow, null, 0);
    }

    private SwapExpression Swap(Expression left, Expression right)
    {
        return new SwapExpression(HandBuiltModel.Node(), left, right, f.Model.Type("Void"));
    }

    private IndexExpression AwaitedElement(Expression receiver)
    {
        return new IndexExpression(HandBuiltModel.Node(), receiver, Slow(), f.Integer);
    }

    private Method Use(List<Parameter> parameters, IMistType returns, params Statement[] body)
    {
        return new Method("Use", returns, parameters, new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Box,
            Body = HandBuiltModel.Block(body),
            DeclarationNode = HandBuiltModel.Node(21),
        };
    }

    private static StructType Runner(bool isRef, string name = "Runner")
    {
        var at = HandBuiltModel.Node(37);
        return new StructType(name, "Probe", new ProgramModel.Model.Scopes.Scope(null), null, new BodyTypeTypeDeclarationNode { Span = at.Span, Origin = at.Origin })
        {
            Modifiers = new MemberModifiers { IsRef = isRef },
        };
    }

    private StructType Ancestor(string member)
    {
        var ancestor = HandBuiltModel.Struct("Ancestor");
        var state = new Field("state", f.Integer, OwnershipKind.Unrestricted, default) { DeclaringType = ancestor };
        ancestor.FieldsList.Add(state);
        AddGo(ancestor, member, member.EndsWith("not await", StringComparison.Ordinal) ? HandBuiltModel.Literal(f.Integer, 1) : Slow(),
            member.EndsWith("reaches this", StringComparison.Ordinal) ? [Run(new FieldReferenceExpression(HandBuiltModel.Node(), state))] : []);
        return ancestor;
    }

    private void AddGo(StructType owner, string member, Expression result, params Statement[] before)
    {
        var modifiers = new MemberModifiers { IsStatic = member.StartsWith("static", StringComparison.Ordinal), IsAsync = member.EndsWith("async", StringComparison.Ordinal) };
        var body = HandBuiltModel.Block([.. before, Return(result)]);
        if(member.Contains("method", StringComparison.Ordinal))
        {
            owner.MethodsList.Add(new Method("Go", f.Integer, [], modifiers) { DeclaringType = owner, Body = body });
            return;
        }

        var constant = new PropertyAccessor { Body = HandBuiltModel.Block(Return(HandBuiltModel.Literal(f.Integer, 1))) };
        owner.PropertiesList.Add(new Property("Go", f.Integer, modifiers)
        {
            DeclaringType = owner,
            Getter = member == "setter" ? constant : new PropertyAccessor { Body = body },
            Setter = member == "setter" ? new PropertyAccessor { Body = HandBuiltModel.Block(Run(result)) } : null,
        });
    }

    private IReadOnlyList<Diagnostic> JudgeTypes(params StructType[] types)
    {
        var unit = new CompilationUnit { SourcePath = "structs.mist" };
        unit.Types.AddRange(types);
        f.Model.Model.AddSelfAssembly("structs").CompilationUnits.Add(unit);
        return Judge(Return(HandBuiltModel.Literal(f.Integer, 1)));
    }

    private Method Static(string name, IMistType returns, params Parameter[] parameters)
    {
        return new Method(name, returns, [.. parameters], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Box };
    }

    private IReadOnlyList<Diagnostic> Judge(params Statement[] body)
    {
        return Judge(Use([], f.Integer, body));
    }

    private IReadOnlyList<Diagnostic> Judge(Method use, ExtensionBlock? block = null)
    {
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        f.Box.MethodsList.AddRange([slow, both]);
        if(block is null)
        {
            f.Box.MethodsList.Add(use);
        }
        else
        {
            unit.Extensions.Add(block);
        }

        unit.Types.Add(f.Box);
        f.Model.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        f.Model.Model.TaskDrops.RecordDrop(slow);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        var diagnostics = new DiagnosticBag();

        Assert.Equal(StackSuspensions.Refused(f.Model.Model, diagnostics), diagnostics.HasErrors);
        return diagnostics.ToImmutableArray();
    }
}