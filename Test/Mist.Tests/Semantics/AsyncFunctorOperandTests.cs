using Mist.Generated;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class AsyncFunctorOperandTests
{
    private readonly BindingFragments f = new();

    [Theory]
    [InlineData("Task", false)]
    [InlineData("Task", true)]
    [InlineData("ValueTask", false)]
    [InlineData("ValueTask", true)]
    public void ACallTypedAsTheTaskAliasIsYieldedAsTheTaskItNames(string name, bool inAsync)
    {
        var task = TaskOf(name, "Void");
        var alias = new TypeAlias(name, "Standard", new Scope(null), null, DeclarationFragments.At<TypeAliasDeclarationNode>()) { AliasedType = task };

        var functor = Bind(alias, inAsync);

        Assert.False(functor.IsLift);
        Assert.Same(task, functor.Type);
        AssertStartedOnceAndNotDropped(functor, alias);
    }

    [Theory]
    [InlineData("Task")]
    [InlineData("ValueTask")]
    public void ACallReturningATaskOfAResultKeepsItsType(string name)
    {
        var task = TaskOf(name, "Int32");

        var functor = Bind(task, inAsync: false);

        Assert.False(functor.IsLift);
        Assert.Same(task, functor.Type);
        AssertStartedOnceAndNotDropped(functor, task);
    }

    [Fact]
    public void AConditionalClrTaskCallLiftsTheOptionalTaskConstruction()
    {
        var task = TaskOf("Task", "Void");
        var alias = new TypeAlias("Task", "Standard", new Scope(null), null, DeclarationFragments.At<TypeAliasDeclarationNode>()) { AliasedType = task };
        var call = BindingFragments.At<OptionalMethodCallSuffixPostfixSuffixNode>();
        call.Name = BindingFragments.Token("Start");

        var functor = Bind(alias, inAsync: false, call);

        Assert.True(functor.IsLift);
        var held = Assert.IsType<UnionType>(TaskResult.Of(functor.Type));
        Assert.Same(task, OptionalUnion.InnerType(held));
        AssertStartedOnceAndNotDropped(functor, f.Built.Interner.GetOrCreateUnionType([alias, f.Built.Type("Void")]));
    }

    [Fact]
    public void ACallReturningAPlainValueIsLiftedIntoATaskOfIt()
    {
        var lifted = TaskOf("Task", "Int32");
        var integer = f.Built.Type("Int32");

        var functor = Bind(integer, inAsync: false);

        Assert.True(functor.IsLift);
        Assert.Same(lifted, functor.Type);
        AssertStartedOnceAndNotDropped(functor, integer);
    }

    private void AssertStartedOnceAndNotDropped(AsyncExpression functor, IMistType returned)
    {
        var started = Assert.IsType<InvocationExpression>(functor.Operand);
        Assert.Null(TaskResult.Dropped(started));
        Assert.Same(returned, started.Type);
        _ = Assert.IsType<LocalReferenceExpression>(Assert.IsType<MemberAccessExpression>(started.Receiver).Receiver);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    private ConstructedType TaskOf(string name, string result)
    {
        var task = f.Built.Type($"{name}<>");
        var parameter = new TypeParameter("T", 0, task.Scope, task);
        task.TypeParametersList.Add(parameter);
        task.MethodsList.Add(new Method("Drop", parameter, [], DeclarationFragments.Public with { IsIntrinsic = true }) { DeclaringType = task, Scope = task.Scope });
        f.Register(task);
        return Assert.IsType<ConstructedType>(f.Built.Interner.GetOrCreateConstructedType(task, [f.Built.Type(result)]));
    }

    private AsyncExpression Bind(IMistType returned, bool inAsync, OptionalMethodCallSuffixPostfixSuffixNode? conditional = null)
    {
        var source = HandBuiltModel.Class("Source");
        _ = BindingFragments.Member(source, "Start", returned);
        PostfixSuffixNode call;
        if(conditional is null)
        {
            _ = f.Local("source", source);
            var direct = BindingFragments.At<MethodCallSuffixPostfixSuffixNode>();
            direct.Name = BindingFragments.Token("Start");
            call = direct;
        }
        else
        {
            _ = f.Local("source", f.Built.Interner.GetOrCreateUnionType([source, f.Built.Type("Void")]));
            call = conditional;
        }

        var operand = BindingFragments.At<PostfixExpressionUnaryNode>();
        operand.Primary = new PostfixNode { Target = BindingFragments.Identifier("source"), Suffix = [call] };
        var syntax = BindingFragments.At<AsyncExpressionUnaryNode>();
        syntax.Operand = operand;
        f.Binding.IsAsyncContext = inAsync;

        return Assert.IsType<AsyncExpression>(ExpressionBinder.BindExpression(BindingFragments.Expression(syntax), f.Binding, f.Builder));
    }
}