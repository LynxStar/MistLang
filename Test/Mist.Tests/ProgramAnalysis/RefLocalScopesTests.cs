using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Content;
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

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class RefLocalScopesTests
{
    private readonly FrameFragments frames = new();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EmptyPackDoesNotHideAnEscapingRefReturn(bool nested)
    {
        var inner = FrameFragments.Local("value", frames.Integer);
        var alias = FrameFragments.Local("alias", frames.Integer, isRef: true);
        var declaration = FrameFragments.Declare(inner, HandBuiltModel.Literal(frames.Integer, 1L));
        var pack = new Parameter("unused", new TupleType([])) { IsFlattened = true };
        var suffix = new Parameter("last", frames.Integer, new ParameterModifier(false, true, default, ByRefDirection.Ref));
        var method = new Method("Pick", frames.Integer, [pack, suffix], new MemberModifiers { IsRef = true, IsStatic = true });
        var rebind = Rebind(alias, FrameFragments.Call(method, null, 0, FrameFragments.Ref(inner)));
        var body = nested
            ? HandBuiltModel.Block(AliasOfCallerStorage(alias), HandBuiltModel.Block(declaration, rebind))
            : HandBuiltModel.Block(AliasOfCallerStorage(alias), declaration, rebind);

        Assert.Same(nested ? rebind : null, RefLocalScopes.EscapingRebind(body, new FlowGraphs()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARefSuffixAfterAnExpandedPackRetainsTheScopeOfItsActual(bool nested)
    {
        var inner = FrameFragments.Local("value", frames.Integer);
        var alias = FrameFragments.Local("alias", frames.Integer, isRef: true);
        var declaration = FrameFragments.Declare(inner, HandBuiltModel.Literal(frames.Integer, 1L));
        var actual = FrameFragments.Ref(inner);
        var rebind = Rebind(alias, actual);
        var body = nested
            ? HandBuiltModel.Block(AliasOfCallerStorage(alias), HandBuiltModel.Block(declaration, rebind))
            : HandBuiltModel.Block(AliasOfCallerStorage(alias), declaration, rebind);
        var formal = new Parameter("end", frames.Integer, new ParameterModifier(false, true, default, ByRefDirection.Ref));
        var input = new BoundInput(InputRole.Argument, 3, actual, formal, 1, null, frames.Integer, true, InputMode.Writable);

        Assert.Equal(nested, RefLocalScopes.Of(body).OutlivesInput(rebind, input));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAliasOfAForeachVariableIsScopedWhenItLaterNamesABodyLocal(bool startsFromVariable)
    {
        var variable = FrameFragments.Local("v", frames.Integer);
        var inner = FrameFragments.Local("y", frames.Integer);
        var alias = FrameFragments.Local("a", frames.Integer, isRef: true);
        var (first, second) = startsFromVariable ? (variable, inner) : (inner, variable);
        var rebind = Rebind(alias, FrameFragments.Ref(second));
        var loop = new ForEachStatement(variable, FrameFragments.Ref(FrameFragments.Parameter("xs", frames.Array)), HandBuiltModel.Block(
            FrameFragments.Declare(inner, HandBuiltModel.Literal(frames.Integer, 1L)),
            FrameFragments.Declare(alias, FrameFragments.Ref(first)),
            rebind));

        var scopes = RefLocalScopes.Of(HandBuiltModel.Block(loop));

        Assert.False(scopes.OutlivesSource(rebind));
        Assert.Equal(startsFromVariable, scopes.RequiresScoped(alias));
    }

    [Theory]
    [InlineData("parameter", false, false)]
    [InlineData("outer stack", true, false)]
    [InlineData("inner stack", true, true)]
    public void AnElementOfASliceLivesAsLongAsTheSlicedSpan(string backing, bool scoped, bool outlives)
    {
        var parameter = FrameFragments.Parameter("d", frames.Span);
        var stack = FrameFragments.Local("s", frames.Span);
        var slice = FrameFragments.Local("t", frames.Span);
        var sliced = backing == "parameter" ? parameter : stack;
        var allocation = FrameFragments.Declare(stack, frames.Stackalloc());
        var alias = FrameFragments.Local("a", frames.Integer, isRef: true);
        var rebind = Rebind(alias, frames.Element(FrameFragments.Ref(slice)));
        var view = FrameFragments.Declare(slice, Slice(FrameFragments.Ref(sliced)));
        var declaration = AliasOfCallerStorage(alias);
        var body = backing == "inner stack"
            ? HandBuiltModel.Block(declaration, HandBuiltModel.Block(allocation, view, rebind))
            : HandBuiltModel.Block(declaration, allocation, HandBuiltModel.Block(view, rebind));

        var scopes = RefLocalScopes.Of(body);

        Assert.Equal(outlives, scopes.OutlivesSource(rebind));
        Assert.Equal(scoped && !outlives, scopes.RequiresScoped(alias));
    }

    [Theory]
    [InlineData("field of new")]
    [InlineData("field of a call")]
    [InlineData("ref method of new")]
    [InlineData("ref property of new")]
    [InlineData("ref indexer of new")]
    [InlineData("cast")]
    public void AnElementReachedThroughATemporaryLivesAsLongAsTheStorageItWasBuiltFrom(string form)
    {
        var alias = FrameFragments.Local("a", frames.Integer, isRef: true);
        var stack = FrameFragments.Local("s", frames.Span);
        var allocation = FrameFragments.Declare(stack, frames.Stackalloc());
        var rebind = Rebind(alias, Reach(form, FrameFragments.Ref(stack)));

        var shared = RefLocalScopes.Of(HandBuiltModel.Block(AliasOfCallerStorage(alias), allocation, rebind));
        var nested = RefLocalScopes.Of(HandBuiltModel.Block(AliasOfCallerStorage(alias), HandBuiltModel.Block(allocation, rebind)));

        Assert.False(shared.OutlivesSource(rebind));
        Assert.True(shared.RequiresScoped(alias));
        Assert.True(nested.OutlivesSource(rebind));
    }

    [Theory]
    [InlineData("initialized")]
    [InlineData("assigned later")]
    [InlineData("pattern")]
    [InlineData("ref local")]
    public void ATemporaryBuiltFromAnInnerLocalKeepsTheScopeOfWhatThatLocalHolds(string introduction)
    {
        var alias = FrameFragments.Local("a", frames.Integer, isRef: true);
        var held = FrameFragments.Local("h", frames.Holder);
        var through = FrameFragments.Local("r", frames.Holder, isRef: true);
        var created = frames.NewHolder(FrameFragments.Ref(FrameFragments.Parameter("d", frames.Span)));
        var rebind = Rebind(alias, Lent(FrameFragments.Call(Copy(), null, 0, FrameFragments.Ref(introduction == "ref local" ? through : held))));
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), frames.Holder, held);
        Statement[] inner = introduction switch
        {
            "initialized" => [FrameFragments.Declare(held, created), rebind],
            "assigned later" => [FrameFragments.Declare(held, null), FrameFragments.Run(FrameFragments.Assign(FrameFragments.Ref(held), created)), rebind],
            "pattern" => [new IfStatement(new IsPatternExpression(HandBuiltModel.Node(), created, pattern, frames.Model.Type("Boolean")), HandBuiltModel.Block(rebind), null)],
            _ => [FrameFragments.Declare(held, created), FrameFragments.Declare(through, FrameFragments.Ref(held)), rebind],
        };

        var scopes = RefLocalScopes.Of(HandBuiltModel.Block(AliasOfCallerStorage(alias), HandBuiltModel.Block(inner)));

        Assert.False(scopes.OutlivesSource(rebind));
        Assert.False(scopes.RequiresScoped(alias));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReferenceLivesAsLongAsTheArgumentsItMayReferTo(bool isScoped)
    {
        var alias = FrameFragments.Local("a", frames.Integer, isRef: true);
        var inner = FrameFragments.Local("y", frames.Integer);
        var given = new Parameter("c", frames.Integer, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref, isScoped));
        var rebind = Rebind(alias, FrameFragments.Call(frames.RefReturning("Other", given), null, 0, FrameFragments.Ref(inner)));
        var body = HandBuiltModel.Block(AliasOfCallerStorage(alias), HandBuiltModel.Block(
            FrameFragments.Declare(inner, HandBuiltModel.Literal(frames.Integer, 1L)), rebind));

        Assert.Equal(!isScoped, RefLocalScopes.Of(body).OutlivesSource(rebind));
    }

    private LocalDeclarationStatement AliasOfCallerStorage(LocalVariable alias)
    {
        return FrameFragments.Declare(alias, FrameFragments.Ref(FrameFragments.Parameter("p", frames.Integer, byRef: true)));
    }

    private IndexExpression Slice(Expression span)
    {
        var range = new RangeExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(frames.Integer, 0L), HandBuiltModel.Literal(frames.Integer, 1L), frames.Integer);
        return new IndexExpression(HandBuiltModel.Node(), span, range, frames.Span);
    }

    private Expression Reach(string form, Expression span)
    {
        var byRef = new MemberModifiers { IsRef = true };
        var created = frames.NewHolder(span);
        return form switch
        {
            "field of new" => Lent(created),
            "field of a call" => Lent(FrameFragments.Call(Copy(), null, 0, created)),
            "ref method of new" => FrameFragments.Call(new Method("First", frames.Integer, [], byRef) { DeclaringType = frames.Holder }, created, 0),
            "ref property of new" => new MemberAccessExpression(HandBuiltModel.Node(), created, "Head", frames.Integer,
                member: new PropertyResult(new Property("Head", frames.Integer, byRef) { DeclaringType = frames.Holder }, frames.Holder, [])),
            "ref indexer of new" => new IndexExpression(HandBuiltModel.Node(), created, HandBuiltModel.Literal(frames.Integer, 0L), frames.Integer)
            {
                Indexer = new Indexer(frames.Integer, [new Parameter("i", frames.Integer)], byRef) { DeclaringType = frames.Holder },
            },
            _ => frames.Element(new CastExpression(HandBuiltModel.Node(), span, frames.Span, [], frames.Span)),
        };
    }

    private IndexExpression Lent(Expression holder)
    {
        return frames.Element(FrameFragments.Member(holder, frames.Data));
    }

    private Method Copy()
    {
        return new Method("Copy", frames.Holder, [new Parameter("h", frames.Holder)], new MemberModifiers { IsStatic = true });
    }

    private static RefRebindStatement Rebind(LocalVariable alias, Expression source)
    {
        return new RefRebindStatement(HandBuiltModel.Node(), FrameFragments.Ref(alias), source);
    }
}