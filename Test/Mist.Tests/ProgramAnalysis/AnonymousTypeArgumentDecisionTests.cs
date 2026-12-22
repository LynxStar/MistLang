using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class AnonymousTypeArgumentDecisionTests
{
    private readonly HandBuiltModel built = new();
    private readonly AnonymousType anonymous;

    public AnonymousTypeArgumentDecisionTests()
    {
        anonymous = built.Interner.GetOrCreateAnonymousType(["X"], [built.Type("Int32")]);
    }

    [Fact]
    public void AnAnonymousTypeHasNoNameWhereverTheArgumentHoldsIt()
    {
        var integer = built.Type("Int32");
        var list = HandBuiltModel.Class("List<>");

        Assert.All<IMistType>(
            [
                anonymous,
                new ConstructedType(list, [anonymous]),
                new TupleType([integer, anonymous]),
                new UnionType([anonymous, integer]),
                new FunctionType([], anonymous),
                new FunctionType([anonymous], integer),
                new LiftedType(integer, new TypePackValue([integer, anonymous])),
                new LiftedType(integer, new TypePackValue([new SpreadType(new TupleType([anonymous]))])),
            ],
            argument => Assert.True(AnonymousTypeArguments.HasNoName(argument)));
    }

    [Fact]
    public void EveryOtherArgumentHasAName()
    {
        var integer = built.Type("Int32");
        var list = HandBuiltModel.Class("List<>");

        Assert.All<IMistType>(
            [
                integer,
                UnknownType.Instance,
                ErrorType.Instance,
                new TypeParameter("T", 0, list.Scope, list),
                new ConstructedType(list, [integer]),
                new TupleType([integer, integer]),
                new LiftedType(integer, 3L),
            ],
            argument => Assert.False(AnonymousTypeArguments.HasNoName(argument)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACallIsRefusedByTheTypeArgumentsOfItsCalleeAndNotByItsValues(bool throughReceiver)
    {
        var generic = Generic();
        var receiver = HandBuiltModel.Literal(built.Type("Int32"));

        Assert.Equal((generic.TypeParametersList[0], anonymous), AnonymousTypeArguments.Refused(Call(generic, anonymous, throughReceiver ? receiver : null)));
        Assert.Null(AnonymousTypeArguments.Refused(Call(generic, UnknownType.Instance, throughReceiver ? receiver : null)));
    }

    [Fact]
    public void AMethodReferenceIsRefusedAsACallIs()
    {
        var generic = Generic();
        var type = new FunctionType([], anonymous);

        _ = Assert.NotNull(AnonymousTypeArguments.Refused(
            new FunctionReferenceExpression(HandBuiltModel.Node(), null, generic, type) { TypeArguments = [anonymous] }));
        Assert.Null(AnonymousTypeArguments.Refused(new FunctionReferenceExpression(HandBuiltModel.Node(), null, generic, type)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnExtensionBlockClosedByItsReceiverIsRefusedForAMethodAndAProperty(bool property)
    {
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null);
        var parameter = new TypeParameter("T", 0, block.Scope, null);
        block.TypeParametersList.Add(parameter);
        var closing = TypeSubstitution.ForParameters([parameter], [anonymous]);
        var receiver = HandBuiltModel.Literal(anonymous);
        var integer = built.Type("Int32");
        var method = new Method("Tag", integer, [], new MemberModifiers()) { ClosedBlock = block, BlockClosing = closing };

        Assert.Equal((parameter, anonymous), AnonymousTypeArguments.Refused(property
            ? new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), receiver, new Property("Size", integer, new MemberModifiers()), "Carrier", integer)
            {
                Block = block,
                BlockClosing = closing,
            }
            : new InvocationExpression(HandBuiltModel.Node(), receiver, [], integer, method, [])));
    }

    [Fact]
    public void AnAsyncValueIsRefusedByTheResultOfTheTaskItBuilds()
    {
        var task = HandBuiltModel.Class("Task<>");
        task.TypeParametersList.Add(new TypeParameter("TResult", 0, task.Scope, task));

        Assert.All(Async(new ConstructedType(task, [anonymous])), value => Assert.NotNull(AnonymousTypeArguments.Refused(value)));
        Assert.All(Async(new ConstructedType(task, [UnknownType.Instance])), value => Assert.Null(AnonymousTypeArguments.Refused(value)));
    }

    [Fact]
    public void ALambdaThatOnlyReturnsAnAnonymousValueClosesNothing()
    {
        Assert.Null(AnonymousTypeArguments.Refused(
            new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(), isStatic: false, new FunctionType([], anonymous))));
    }

    private static Expression[] Async(ConstructedType task)
    {
        return
        [
            new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(), isStatic: false, new FunctionType([], task)) { IsAsync = true },
            new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(), task, isValueTask: false),
            new AsyncExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(task.TypeArguments[0]), task, isLift: true),
        ];
    }

    private Method Generic()
    {
        var method = new Method("Id", built.Type("Int32"), [], new MemberModifiers());
        method.TypeParametersList.Add(new TypeParameter("T", 0, new Scope(null), null));
        return method;
    }

    private static InvocationExpression Call(Method method, IMistType argument, Expression? receiver)
    {
        Expression callee = receiver is null
            ? new MethodReferenceExpression(HandBuiltModel.Node(), method, [argument])
            : new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, argument, [argument]);
        return new InvocationExpression(HandBuiltModel.Node(), callee, [HandBuiltModel.Literal(argument)], argument, method, [argument]);
    }
}