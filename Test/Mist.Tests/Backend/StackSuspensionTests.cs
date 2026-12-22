using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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
    public void ASpanThatMustSurviveAnImplicitAwaitIsRefusedAtTheUse(string shape, string reason)
    {
        Statement[] use = shape switch
        {
            "read after the await" => [Run(Slow()), Run(Ref(span, 37))],
            "held as an earlier argument" => [Run(Call(both, null, 0, Ref(span, 37), Slow()))],
            "target of the awaited value" => [Run(Assign(f.Element(Ref(span, 37)), Slow()))],
            "iterated by a loop that awaits" =>
                [new ForEachStatement(Local("x", f.Integer), Ref(span, 37), HandBuiltModel.Block(Run(Slow())))],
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
    public void ASpanNoAwaitSeparatesFromItsUseIsAdmitted(string shape)
    {
        Statement[] body = shape switch
        {
            "finished before the await" => [Declare(span, f.Stackalloc()), Run(Ref(span)), Run(Slow())],
            "assigned again after the await" =>
                [Declare(span, f.Stackalloc()), Run(Slow()), Run(Assign(Ref(span), f.Stackalloc())), Run(Ref(span))],
            "evaluated after the await and never before" => [Run(Slow()), Declare(span, f.Stackalloc()), Run(Ref(span))],
            _ => [Declare(span, f.Stackalloc()), new ForEachStatement(Local("x", f.Integer), Ref(span), HandBuiltModel.Block(Return(Slow())))],
        };

        Assert.Empty(Judge(body));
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
        var at = HandBuiltModel.Node(37);
        var conformer = new StructType("Runner", "Probe", new ProgramModel.Model.Scopes.Scope(null), null, new BodyTypeTypeDeclarationNode { Span = at.Span, Origin = at.Origin })
        {
            Modifiers = new MemberModifiers { IsRef = isRef },
        };
        conformer.BaseAbstractTypes.Add(shape);
        var unit = new CompilationUnit { SourcePath = "conformer.mist" };
        unit.Types.Add(conformer);
        f.Model.Model.AddSelfAssembly("conformers").CompilationUnits.Add(unit);

        var found = Judge(Return(HandBuiltModel.Literal(f.Integer, 1)));

        Assert.Equal(expected, found.Count);
        Assert.All(found, diagnostic => Assert.Contains("keep 'Runner' across an await: it is the receiver of the default 'Go'", diagnostic.Message, StringComparison.Ordinal));
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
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

    private InvocationExpression Slow()
    {
        return Call(slow, null, 0);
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