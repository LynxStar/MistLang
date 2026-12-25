using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class RefRebindAnalysisTests
{
    private readonly HandBuiltModel model = new();

    [Theory]
    [InlineData(false, false, false, "MIST0656")]
    [InlineData(true, false, true, "MIST0207")]
    [InlineData(true, true, true, null)]
    [InlineData(true, false, false, null)]
    public void RebindingRequiresARefLocalAndPreservesQualification(bool byRef, bool readOnly, bool readonlySource, string? number)
    {
        var type = model.Type("Int32");
        var alias = new LocalVariable("alias", type) { IsRef = byRef, IsReadonly = readOnly };
        var source = new LocalVariable("source", type) { IsReadonly = readonlySource };
        var diagnostics = model.Analyze(new PositionAnalyzer(), Rebind(alias, Ref(source, 25)));
        if(number is null)
        {
            Assert.Empty(diagnostics);
            return;
        }

        var refusal = Assert.Single(diagnostics);
        Assert.Equal(number, refusal.Number.Value);
        Assert.Equal(byRef ? 26 : 21, refusal.Position().Start.Column);
    }

    [Fact]
    public void RebindingARefToATemporaryIsRefused()
    {
        var type = model.Type("Int32");
        var rebind = Rebind(new LocalVariable("alias", type) { IsRef = true }, HandBuiltModel.Literal(type, 4L, 25));

        var refusal = Assert.Single(model.Analyze(new PositionAnalyzer(), rebind));

        Assert.Equal("MIST0209", refusal.Number.Value);
        Assert.Equal(26, refusal.Position().Start.Column);
    }

    [Fact]
    public void AConversionBetweenStorageTypesDoesNotSuffice()
    {
        var alias = new LocalVariable("alias", model.Type("Int64")) { IsRef = true };
        var source = new LocalVariable("source", model.Type("Int32"));

        var refusal = Assert.Single(model.Analyze(new AssignabilityAnalyzer(), Rebind(alias, Ref(source, 25))));

        Assert.Equal("MIST0157", refusal.Number.Value);
        Assert.Equal(26, refusal.Position().Start.Column);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StorageMustOutliveTheAliasAndMayBeUsedFromAnInnerBlock(bool inner)
    {
        var integer = model.Type("Int32");
        var original = new LocalVariable("original", integer);
        var alias = new LocalVariable("alias", integer) { IsRef = true };
        var source = new LocalVariable("source", integer);
        var declaration = new LocalDeclarationStatement(source, HandBuiltModel.Literal(integer, 7L));
        var aliasDeclaration = new LocalDeclarationStatement(alias, Ref(original, 10));
        var rebind = Rebind(alias, Ref(source, 25));
        var body = inner
            ? HandBuiltModel.Block(aliasDeclaration, HandBuiltModel.Block(declaration, rebind))
            : HandBuiltModel.Block(aliasDeclaration, declaration, HandBuiltModel.Block(rebind));

        var diagnostics = model.Analyze(new EscapeAnalyzer(), body);

        if(inner)
        {
            var refusal = Assert.Single(diagnostics);
            Assert.Equal("MIST0657", refusal.Number.Value);
            Assert.Equal(26, refusal.Position().Start.Column);
        }
        else
        {
            Assert.Empty(diagnostics);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void SpanElementLifetimeFollowsItsBackingStorage(bool stack, bool copy)
    {
        var frames = new FrameFragments();
        var span = new LocalVariable("span", frames.Span);
        var alias = new LocalVariable("alias", frames.Integer) { IsRef = true };
        var data = new LocalVariable("data", frames.Array);
        var constructor = new Constructor("Span", frames.SpanDefinition, [new Parameter("array", frames.Array)], default)
        {
            DeclaringType = frames.SpanDefinition,
        };
        Expression initializer = stack ? frames.Stackalloc() : new NewExpression(HandBuiltModel.Node(), frames.Span,
            [Ref(data, 10)], constructor, [], [frames.Array]);
        var view = new LocalDeclarationStatement(span, initializer);
        var aliasDeclaration = new LocalDeclarationStatement(alias, Ref(new LocalVariable("original", frames.Integer), 12));
        var copied = new LocalVariable("copy", frames.Span);
        var rebind = Rebind(alias, frames.Element(Ref(copy ? copied : span, 23), 25));
        var inner = copy ? HandBuiltModel.Block(view, new LocalDeclarationStatement(copied, Ref(span, 21)), rebind)
            : HandBuiltModel.Block(view, rebind);

        var diagnostics = frames.Model.Analyze(new EscapeAnalyzer(), HandBuiltModel.Block(aliasDeclaration, inner));

        if(stack)
        {
            var refusal = Assert.Single(diagnostics);
            Assert.Equal("MIST0657", refusal.Number.Value);
            Assert.Equal(26, refusal.Position().Start.Column);
        }
        else
        {
            Assert.Empty(diagnostics);
        }
    }

    [Fact]
    public void ArrayBackedSpanReturnedByAHelperCanLendAnElementPastTheView()
    {
        var frames = new FrameFragments();
        var alias = new LocalVariable("alias", frames.Integer) { IsRef = true };
        var original = new LocalVariable("original", frames.Integer);
        var data = new LocalVariable("data", frames.Array);
        var span = new LocalVariable("span", frames.Span);
        var view = new Method("View", frames.Span, [new Parameter("data", frames.Array)], new MemberModifiers { IsStatic = true });
        var call = FrameFragments.Call(view, null, 15, Ref(data, 17));
        var body = HandBuiltModel.Block(
            new LocalDeclarationStatement(alias, Ref(original, 12)),
            HandBuiltModel.Block(new LocalDeclarationStatement(span, call), Rebind(alias, frames.Element(Ref(span, 23), 25))));

        Assert.Empty(frames.Model.Analyze(new EscapeAnalyzer(), body));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void SwitchSelectedSpanInheritsItsNarrowestBackingLifetime(bool? stackArm, bool aliasInViewScope)
    {
        var frames = new FrameFragments();
        var alias = new LocalVariable("alias", frames.Integer) { IsRef = true };
        var original = new LocalVariable("original", frames.Integer);
        var data = FrameFragments.Parameter("data", frames.Array);
        var span = new LocalVariable("span", frames.Span);
        var boolean = frames.Model.Type("Boolean");
        var condition = FrameFragments.Parameter("condition", boolean);
        var constructor = new Constructor("Span", frames.SpanDefinition, [new Parameter("array", frames.Array)], default)
        {
            DeclaringType = frames.SpanDefinition,
        };
        var choice = new SwitchExpression(HandBuiltModel.Node(), Ref(condition, 18),
            [arm(true), arm(false)], frames.Span);
        var originalDeclaration = new LocalDeclarationStatement(original, HandBuiltModel.Literal(frames.Integer, 3L));
        var aliasDeclaration = new LocalDeclarationStatement(alias, Ref(original, 12));
        var view = new LocalDeclarationStatement(span, choice);
        var rebind = Rebind(alias, frames.Element(Ref(span, 23), 25));
        var body = aliasInViewScope
            ? HandBuiltModel.Block(originalDeclaration, HandBuiltModel.Block(aliasDeclaration, view, rebind))
            : HandBuiltModel.Block(originalDeclaration, aliasDeclaration, HandBuiltModel.Block(view, rebind));

        var diagnostics = frames.Model.Analyze(new EscapeAnalyzer(), body);

        if(stackArm is null || aliasInViewScope)
        {
            Assert.Empty(diagnostics);
        }
        else
        {
            var refusal = Assert.Single(diagnostics);
            Assert.Equal("MIST0657", refusal.Number.Value);
            Assert.Equal(26, refusal.Position().Start.Column);
        }

        SwitchArm arm(bool matches)
        {
            var pattern = new ComparisonPattern(HandBuiltModel.Node(), boolean, ComparisonKind.Equal, HandBuiltModel.Literal(boolean, matches));
            Expression result = stackArm == matches ? frames.Stackalloc()
                : new NewExpression(HandBuiltModel.Node(), frames.Span, [Ref(data, 20)], constructor, [], [frames.Array]);
            return new SwitchArm(HandBuiltModel.Node(), pattern, null, result);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void RefReturningHelperInheritsTheBackingLifetimeOfItsSpanArgument(bool stack, bool forwarded)
    {
        var frames = new FrameFragments();
        var alias = new LocalVariable("alias", frames.Integer) { IsRef = true };
        var original = new LocalVariable("original", frames.Integer);
        var span = new LocalVariable("span", frames.Span);
        var data = new LocalVariable("data", frames.Array);
        var constructor = new Constructor("Span", frames.SpanDefinition, [new Parameter("array", frames.Array)], default)
        {
            DeclaringType = frames.SpanDefinition,
        };
        Expression initializer = stack ? frames.Stackalloc() : new NewExpression(
            HandBuiltModel.Node(), frames.Span, [Ref(data, 10)], constructor, [], [frames.Array]);
        var parameter = new Parameter("input", frames.Span);
        var view = new Method("View", frames.Span, [parameter], new MemberModifiers { IsStatic = true });
        var pick = frames.RefReturning("Pick", parameter);
        var argument = forwarded ? FrameFragments.Call(view, null, 27, Ref(span, 30)) : (Expression)Ref(span, 27);
        var body = HandBuiltModel.Block(
            new LocalDeclarationStatement(alias, Ref(original, 12)),
            HandBuiltModel.Block(new LocalDeclarationStatement(span, initializer), Rebind(alias, FrameFragments.Call(pick, null, 25, argument))));

        var diagnostics = frames.Model.Analyze(new EscapeAnalyzer(), body);

        if(stack)
        {
            var refusal = Assert.Single(diagnostics);
            Assert.Equal("MIST0657", refusal.Number.Value);
            Assert.Equal(26, refusal.Position().Start.Column);
        }
        else
        {
            Assert.Empty(diagnostics);
        }
    }

    [Theory]
    [InlineData(ByRefDirection.Ref, "local", true)]
    [InlineData(ByRefDirection.Ref, "selection", true)]
    [InlineData(ByRefDirection.Ref, "outer-local", false)]
    [InlineData(ByRefDirection.In, "local", true)]
    [InlineData(ByRefDirection.In, "temporary", true)]
    [InlineData(ByRefDirection.None, "local", false)]
    [InlineData(ByRefDirection.None, "temporary", false)]
    [InlineData(ByRefDirection.None, "selection", false)]
    public void AClrExtensionLendsTheLifetimeOfAReceiverItTakesByReference(ByRefDirection direction, string shape, bool refused)
    {
        var frames = new FrameFragments();
        var alias = new LocalVariable("alias", frames.Integer) { IsRef = true };
        var original = new LocalVariable("original", frames.Integer);
        var inner = new LocalVariable("inner", frames.Point);
        var make = new Method("Make", frames.Point, [], new MemberModifiers { IsStatic = true });
        var outer = new LocalVariable("outer", frames.Point);
        Expression receiver = shape switch
        {
            "temporary" => FrameFragments.Call(make, null, 27),
            "selection" => FrameFragments.Select(Ref(outer, 27)),
            "outer-local" => Ref(outer, 27),
            _ => Ref(inner, 27),
        };
        var body = HandBuiltModel.Block(
            new LocalDeclarationStatement(outer, FrameFragments.Call(make, null, 10)),
            new LocalDeclarationStatement(alias, Ref(original, 12)),
            HandBuiltModel.Block(
                new LocalDeclarationStatement(inner, FrameFragments.Call(make, null, 15)),
                Rebind(alias, FrameFragments.Call(frames.ClrExtension(direction), receiver, 25))));

        var diagnostics = frames.Model.Analyze(new EscapeAnalyzer(), body);

        Assert.Equal(refused ? ["MIST0657"] : [], diagnostics.Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AnElementOfAClrExtensionsSpanEndsWithTheReceiverTheSpanRefersTo(bool isScoped, bool refused)
    {
        var frames = new FrameFragments();
        var alias = new LocalVariable("alias", frames.Integer) { IsRef = true };
        var original = new LocalVariable("original", frames.Integer);
        var inner = new LocalVariable("inner", frames.Point);
        var view = new Method("View", frames.Span, [], new MemberModifiers { IsClrProjected = true })
        {
            ClrReceiver = frames.ClrExtension(ByRefDirection.Ref).ClrReceiver!.Value with { IsScoped = isScoped },
        };
        var body = HandBuiltModel.Block(
            new LocalDeclarationStatement(alias, Ref(original, 12)),
            HandBuiltModel.Block(
                new LocalDeclarationStatement(inner, FrameFragments.Call(new Method("Make", frames.Point, [], new MemberModifiers { IsStatic = true }), null, 15)),
                Rebind(alias, frames.Element(FrameFragments.Call(view, Ref(inner, 27), 25)))));

        var diagnostics = frames.Model.Analyze(new EscapeAnalyzer(), body);

        Assert.Equal(refused ? ["MIST0657"] : [], diagnostics.Select(diagnostic => diagnostic.Number.Value));
    }

    private static RefRebindStatement Rebind(LocalVariable alias, Expression source)
    {
        return new RefRebindStatement(HandBuiltModel.Node(16), Ref(alias, 20), source);
    }

    private static LocalReferenceExpression Ref(LocalVariable local, int offset)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(offset), local);
    }
}