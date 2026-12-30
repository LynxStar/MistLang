using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CallFragments;

namespace Mist.Tests.Semantics;

public sealed class InferenceThroughOptionalsTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Int32", false)]
    [InlineData("String", false)]
    [InlineData("String", true)]
    public void AnArgumentInAnOptionalSlotInfersFromThePresentConstituent(string name, bool nested)
    {
        var h = new HandBuiltModel();
        var (method, box) = OptionalMethod(h, nested);
        var present = h.Type(name);
        IMistType actual = nested ? new ConstructedType(box, [present]) : present;

        Assert.Same(present, Infer(h, method, actual));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Api.Bare(3)", "int | void", false)]
    [InlineData("Api.Nested(new Box<string>(\"w\"))", "Box<string> | void", true)]
    public void TheArgumentStillBindsAgainstTheWholeOptional(string text, string expected, bool nested)
    {
        var f = new CallFragments();
        var (method, box) = OptionalMethod(f.Built, nested);
        f.Fragment.Register(method.DeclaringType!);
        f.Fragment.Register(box);

        var call = Assert.IsType<InvocationExpression>(f.BindPostfix(text));

        Assert.Equal(expected, TypeDisplay.Mist(Assert.Single(call.ParameterTypes!)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnOptionalArgumentInfersItsOwnPresentConstituent()
    {
        var h = new HandBuiltModel();
        var (method, _) = OptionalMethod(h, nested: false);
        var present = h.Type("Int32");

        Assert.Same(present, Infer(h, method, new UnionType([present, h.Type("Void")])));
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

    private static IMistType? Infer(HandBuiltModel h, Method method, IMistType actual)
    {
        var inferred = TypeArgumentInference.Infer(method, [HandBuiltModel.Literal(actual)], TypeSubstitution.Empty, h.Interner, null, out var conflict);
        Assert.Null(conflict);
        return Assert.Single(inferred);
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