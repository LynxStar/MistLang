using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class FreshReceiverTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("made", true)]
    [InlineData("returned", true)]
    [InlineData("propagated", true)]
    [InlineData("array", true)]
    [InlineData("viewed as an interface", true)]
    [InlineData("named", false)]
    [InlineData("linear", false)]
    [InlineData("unrestricted", false)]
    public void OnlyAFreshRelevantReceiverIsOwedToItsScope(string made, bool owed)
    {
        var shapes = new ResultModel();
        var fresh = f.New(1, f.Shared);
        Expression receiver = made switch
        {
            "returned" => f.Call(new Method("Share", f.Shared, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink }),
            "propagated" => shapes.Propagate(f.Call(new Method("Try", shapes.Result(f.Shared, shapes.Text), [], new MemberModifiers { IsStatic = true })
            { DeclaringType = f.Sink }), shapes.Result(shapes.Integer, shapes.Text)),
            "array" => new ArrayLiteralExpression(HandBuiltModel.Node(), f.Shared, [fresh], new ConstructedType(f.Model.Type("Array<,>"), [f.Shared])),
            "viewed as an interface" => new ImplicitConversionExpression(HandBuiltModel.Node(), fresh, new AbstractType("ILook", "Probe", null, null, null), []),
            "named" => Ref(f.Local("shared", f.Shared)),
            "linear" => f.New(1),
            "unrestricted" => f.New(1, f.Plain),
            _ => fresh,
        };

        var found = FreshReceivers.In(new FlowGraphs(), Run(Count(receiver)));

        Assert.Equal(!owed ? [] : made == "viewed as an interface" ? [fresh] : [receiver], found);
    }

    [Fact]
    public void ReceiversAreFoundInTheOrderTheyAreMadeAndOnlyInTheirOwnScope()
    {
        var first = f.New(1, f.Shared);
        var second = f.New(2, f.Shared);
        var deferred = f.New(3, f.Shared);
        var nested = f.New(4, f.Shared);
        var sum = new BinaryExpression(HandBuiltModel.Node(), Count(first, Count(second)), BinaryOperatorKind.Add, HandBuiltModel.Literal(f.Int32, 1), f.Int32);

        Assert.Equal([first, second], FreshReceivers.In(new FlowGraphs(), Run(sum)));
        Assert.Empty(FreshReceivers.In(new FlowGraphs(), Run(f.Lambda(HandBuiltModel.Block(Run(Count(deferred)))))));
        Assert.Equal([first], FreshReceivers.In(new FlowGraphs(), new IfStatement(Count(first), HandBuiltModel.Block(Run(Count(nested))), null)));
    }

    [Fact]
    public void AnIndexersReceiverIsOwedBeforeWhatItsIndexMakes()
    {
        var inner = f.New(1, f.Shared);
        var argument = f.New(2, f.Shared);
        var receiver = Call(inner, new Method("Self", f.Shared, [], default) { DeclaringType = f.Shared });
        var outer = f.New(3, f.Shared);
        var last = f.New(4, f.Shared);

        Assert.Equal([inner, receiver, argument], FreshReceivers.In(new FlowGraphs(), Run(At(receiver, Count(argument)))));
        Assert.Equal([outer, inner, last], FreshReceivers.In(new FlowGraphs(), Run(At(outer, At(inner, Count(last))))));
    }

    [Fact]
    public void ThePayloadAPatternReadsIsNoReceiverButAWrittenValueIs()
    {
        var shapes = new ResultModel();
        var type = shapes.Result(f.Shared, shapes.Text);
        var made = f.Call(new Method("Try", type, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink });
        var property = ResultTypes.Of(type)!.ValueProperty;
        var matched = new MemberAccessExpression(made.Node, made, property.Name, f.Shared, member: new PropertyResult(property, type, []));

        Assert.Empty(FreshReceivers.At(new FlowGraphs(), matched));
        Assert.Equal(LocalLifetimes.IsRelevant(new FlowGraphs(), type) ? [made] : [], FreshReceivers.At(new FlowGraphs(), shapes.Value(made)));
    }

    [Fact]
    public void ExitAnalysisSeesTheReleaseOfAFreshReceiverOnce()
    {
        var made = f.New(1, f.Shared);

        var exit = Assert.Single(PurityJudge.ExitDrops(new FlowGraphs(), HandBuiltModel.Block(Run(Count(made))), member: null));

        Assert.Same(f.Shared.MethodsList.Single(method => method.Name == "Drop"), exit.Drop);
        Assert.Same(made.Node, exit.At);
        Assert.Empty(PurityJudge.ExitDrops(new FlowGraphs(), HandBuiltModel.Block(Run(Count(Ref(f.Local("shared", f.Shared))))), member: null));
    }

    private InvocationExpression Count(Expression receiver, params Expression[] arguments)
    {
        var count = new Method("Count", f.Int32, [.. arguments.Select((_, index) => new Parameter($"n{index}", f.Int32))], default) { DeclaringType = f.Shared };
        return Call(receiver, count, arguments);
    }

    private IndexExpression At(Expression receiver, Expression index)
    {
        var indexer = new Indexer(f.Int32, [new Parameter("i", f.Int32)], default) { DeclaringType = f.Shared, Getter = new PropertyAccessor() };
        return new IndexExpression(HandBuiltModel.Node(), receiver, index, f.Int32) { Indexer = indexer };
    }

    private static InvocationExpression Call(Expression receiver, Method method, params Expression[] arguments)
    {
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, method.ReturnType);
        return new InvocationExpression(HandBuiltModel.Node(), callee, arguments, method.ReturnType, method, [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }
}