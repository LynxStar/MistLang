// Tier 1: which call and creation forms carry a sequence's known length, each beside the nearest form that must not.

using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class SequenceLengthFormDecisionTests
{
    [Theory]
    [InlineData("a-bare-to-char-array", true)]
    [InlineData("another-bare-string-method", false)]
    [InlineData("a-range-overload", false)]
    [InlineData("a-defaulted-overload-called-bare", false)]
    public void OnlyABareIntrinsicToCharArrayIsAsLongAsItsString(string form, bool preserved)
    {
        var h = new HandBuiltRefinements();
        var text = IntrinsicString(h);
        var receiver = h.Literal(" ab ");
        var call = form switch
        {
            "a-bare-to-char-array" => Call(receiver, Intrinsic("ToCharArray", h.Sequence("Array"), text)),
            "another-bare-string-method" => Call(receiver, Intrinsic("Trim", text, text)),
            "a-range-overload" => Call(receiver, Intrinsic("ToCharArray", h.Sequence("Array"), text, h.Int, h.Int), h.Literal(1L), h.Literal(2L)),
            _ => Call(receiver, new Method("ToCharArray", h.Sequence("Array"), [new Parameter("startIndex", h.Int) { HasNativeDefault = true }], new MemberModifiers { IsIntrinsic = true })
            {
                DeclaringType = text,
            }),
        };

        Assert.Equal(preserved ? SequenceLengthOperation.Preserved : SequenceLengthOperation.None, SequenceLengths.Of(call).Operation);
        Assert.Equal(preserved ? Admitted.Exactly(4) : null, Lengths.Of(call, Tracked));
    }

    [Fact]
    public void AStaticNameCallSeesThroughEveryOperatorlessConversionAroundItsSequence()
    {
        var h = new HandBuiltRefinements();
        var values = Values(h);
        var list = new ImplicitConversionExpression(HandBuiltModel.Node(), values, HandBuiltModel.Class("IReadOnlyList"), []);
        var enumerable = new ImplicitConversionExpression(HandBuiltModel.Node(), list, HandBuiltModel.Class("IEnumerable"), []);
        var call = Projected("ToArray", h.Sequence("Array"), isStatic: true, receiver: null, enumerable);

        Assert.Same(values, SequenceLengths.Of(call).Source);
        Assert.Equal(Admitted.Exactly(3), Lengths.Of(call, Tracked));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyAStaticNameCallTakesItsOneArgumentAsTheSequence(bool isStatic)
    {
        var h = new HandBuiltRefinements();
        var values = Values(h);
        var five = FiveElements(h);
        var call = Projected("Copy", h.Sequence("Array"), isStatic, receiver: isStatic ? null : values, five);

        Assert.Same(isStatic ? five : values, SequenceLengths.Of(call).Source);
        Assert.Equal(isStatic ? Admitted.Exactly(5) : null, Lengths.Of(call, Tracked));
    }

    [Theory]
    [InlineData("an-array", true)]
    [InlineData("an-aliased-array", true)]
    [InlineData("a-span-of-the-same-element", false)]
    public void AnIntrinsicSpanCopiesTheLengthOnlyOfAnArray(string source, bool copies)
    {
        var h = new HandBuiltRefinements();
        var type = source switch
        {
            "an-array" => h.Sequence("Array"),
            "an-aliased-array" => new TypeAlias("Values", "Standard", null, null, null!) { AliasedType = h.Sequence("Array") },
            _ => h.Sequence("Span"),
        };
        var creation = SpanOver(h, HandBuiltRefinements.Local(type, "values"));

        Assert.Equal(copies, SequenceLengths.CopiesArray(creation));
        Assert.Equal(copies ? Admitted.Exactly(3) : null, Lengths.Of(creation, Tracked));
    }

    private static Admitted? Tracked(Expression expression)
    {
        return expression is LocalReferenceExpression { Local.Name: "values" } ? Admitted.Exactly(3) : null;
    }

    private static LocalReferenceExpression Values(HandBuiltRefinements h)
    {
        return HandBuiltRefinements.Local(h.Sequence("Array"), "values");
    }

    private static ArrayLiteralExpression FiveElements(HandBuiltRefinements h)
    {
        return new ArrayLiteralExpression(
            HandBuiltModel.Node(), h.Int, [.. Enumerable.Range(1, 5).Select(i => (Expression)h.Literal((long)i))], h.Sequence("Array", 5));
    }

    private static ClassType IntrinsicString(HandBuiltRefinements h)
    {
        var text = (ClassType)h.String;
        text.Modifiers = text.Modifiers with { IsIntrinsic = true };
        return text;
    }

    private static Method Intrinsic(string name, IMistType returns, MemberType host, params IMistType[] parameters)
    {
        return new Method(
            name, returns, parameters.Select((type, i) => new Parameter($"p{i}", type)).ToList(),
            new MemberModifiers { IsIntrinsic = true })
        {
            DeclaringType = host,
        };
    }

    private static InvocationExpression Projected(string name, IMistType returns, bool isStatic, Expression? receiver, Expression argument)
    {
        var method = new Method(name, returns, [new Parameter("source", argument.Type)], new MemberModifiers { IsStatic = isStatic, IsClrProjected = true })
        {
            SequenceLengthOperation = SequenceLengthOperation.Preserved,
        };

        return receiver is null
            ? new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), [argument], returns, method, [argument.Type])
            : Call(receiver, method, argument);
    }

    private static NewExpression SpanOver(HandBuiltRefinements h, Expression source)
    {
        var span = (ConstructedType)h.Sequence("Span");
        var definition = (ClassType)span.Definition;
        definition.Modifiers = definition.Modifiers with { IsIntrinsic = true };
        var constructor = new Constructor("Span", span, [new Parameter("array", source.Type)], new MemberModifiers { IsIntrinsic = true })
        {
            DeclaringType = definition,
        };
        return new NewExpression(HandBuiltModel.Node(), span, [source], constructor, [], [source.Type]);
    }

    private static InvocationExpression Call(Expression receiver, Method method, params Expression[] arguments)
    {
        var access = new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, method.ReturnType, member: new MethodGroupResult([method]));
        return new InvocationExpression(HandBuiltModel.Node(), access, arguments, method.ReturnType, method, method.ParametersList.ConvertAll(parameter => parameter.Type));
    }
}