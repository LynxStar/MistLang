using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CallFragments;

namespace Mist.Tests.Semantics;

public sealed class InferenceThroughOptionalsTests
{
    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Api.Bare(3)", "int", false)]
    [InlineData("Api.Bare(\"w\")", "string", false)]
    [InlineData("Api.Nested(new Box<string>(\"w\"))", "string", true)]
    public void AnArgumentInAnOptionalSlotInfersFromThePresentConstituent(string text, string expected, bool nested)
    {
        var f = new CallFragments();

        var call = BindOptionalCall(f, text, nested);

        Assert.Equal(expected, TypeDisplay.Mist(call.Type));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Api.Bare(3)", "int | void", false)]
    [InlineData("Api.Nested(new Box<string>(\"w\"))", "Box<string> | void", true)]
    public void TheArgumentStillBindsAgainstTheWholeOptional(string text, string expected, bool nested)
    {
        var f = new CallFragments();
        var call = BindOptionalCall(f, text, nested);

        Assert.Equal(expected, TypeDisplay.Mist(Assert.Single(call.ParameterTypes!)));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnOptionalArgumentInfersItsOwnPresentConstituent()
    {
        var f = new CallFragments();
        f.Local("maybe", f.Optional(f.Int));

        var call = BindOptionalCall(f, "Api.Bare(maybe)", nested: false);

        Assert.Equal("int", TypeDisplay.Mist(call.Type));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Api.Bare(void)", false)]
    [InlineData("Api.Mixed(3)", true)]
    public void VoidAndGeneralUnionsLeaveTheSlotUninferred(string text, bool mixed)
    {
        var f = new CallFragments();
        if(mixed)
        {
            var api = f.Class("Api");
            _ = Generic(api, "Mixed", true, ["T"], _ => f.Int, p => [new UnionType([p[0], f.Int])]);
        }
        else
        {
            var (method, _) = OptionalMethod(f.Built, nested: false);
            f.Fragment.Register(method.DeclaringType!);
        }

        _ = f.BindPostfix(text);

        _ = Assert.Single(f.Errors("MIST0391"));
    }

    private static InvocationExpression BindOptionalCall(CallFragments f, string text, bool nested)
    {
        var (method, box) = OptionalMethod(f.Built, nested);
        f.Fragment.Register(method.DeclaringType!);
        f.Fragment.Register(box);
        return Assert.IsType<InvocationExpression>(f.BindPostfix(text));
    }

    private static (Method Method, ClassType Box) OptionalMethod(HandBuiltModel h, bool nested)
    {
        var api = HandBuiltModel.Class("Api");
        var box = HandBuiltModel.Class("Box<>");
        _ = Constructor(box, Parameter(box, "T"));
        var method = Generic(api, nested ? "Nested" : "Bare", true, ["T"], p => p[0],
            p => [new UnionType([nested ? new ConstructedType(box, p) : p[0], h.Type("Void")])]);
        return (method, box);
    }
}