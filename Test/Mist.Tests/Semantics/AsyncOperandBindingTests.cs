using Mist.Generated;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class AsyncOperandBindingTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, true, true, "bind drop")]
    [InlineData(false, true, true, "bind failed error")]
    [InlineData(false, false, true, "bind failed needs defer")]
    [InlineData(false, false, false, "bind failed needs report error")]
    public void AwaitChecksOnlyTheNecessaryFactsOnce(bool task, bool failed, bool dependent, string expected)
    {
        var node = MistAstGenerator.ExtractUnary(ParsedSyntax.Expression("await value"));
        var steps = new AwaitSteps(task, failed, dependent);

        _ = AsyncOperandBinding.Bind(node, steps);

        Assert.Equal(expected, string.Join(" ", steps.Calls));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("valuetask", true, false)]
    [InlineData("ValueTask", false, true)]
    [InlineData("other", false, false)]
    public void HintedBlockHasItsOwnVoidResultAndRestoresTheEnclosingContext(string hint, bool valueTask, bool enclosingAsync)
    {
        var f = new BindingFragments();
        var definition = f.Built.Type(valueTask ? "ValueTask<>" : "Task<>");
        _ = CallFragments.Parameter(definition, "T");
        f.Register(definition);
        var returns = f.Built.Type("String");
        var exit = f.Built.Type("Int32");
        f.Binding.IsAsyncContext = enclosingAsync;
        f.Binding.ReturnType = returns;
        f.Binding.ExitCodeType = exit;
        var syntax = ParsedSyntax.Expression($"async {hint} {{ }}");

        var block = Assert.IsType<AsyncBlockExpression>(ExpressionBinder.BindExpression(syntax, f.Binding, f.Builder));

        Assert.Same(MistAstGenerator.ExtractUnary(syntax), block.Node);
        Assert.Equal(valueTask, block.IsValueTask);
        Assert.Same(f.Built.Interner.GetOrCreateConstructedType(definition, [f.Built.Type("Void")]), block.Type);
        Assert.Equal(enclosingAsync, f.Binding.IsAsyncContext);
        Assert.Same(returns, f.Binding.ReturnType);
        Assert.Same(exit, f.Binding.ExitCodeType);
        Assert.Empty(f.Diagnostics.Admitted);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void WrittenDropSurvivesEvenWhenTheLiftRecreatesTheSameTaskType()
    {
        var f = new BindingFragments();
        var definition = f.Built.Type("Task<>");
        var result = CallFragments.Parameter(definition, "T");
        definition.MethodsList.Add(new Method("Drop", result, [], DeclarationFragments.Public with { IsIntrinsic = true })
        {
            DeclaringType = definition,
            Scope = definition.Scope,
        });
        f.Register(definition);
        var task = f.Built.Interner.GetOrCreateConstructedType(definition, [f.Built.Type("Int32")]);
        _ = f.Local("pending", task);
        var syntax = ParsedSyntax.Expression("async pending.Drop()");

        var bound = Assert.IsType<AsyncExpression>(ExpressionBinder.BindExpression(syntax, f.Binding, f.Builder));

        Assert.True(bound.IsLift);
        Assert.Same(task, bound.Type);
        var call = Assert.IsType<InvocationExpression>(bound.Operand);
        Assert.False(call.IsImplicit);
        Assert.Same(task, TaskResult.Dropped(call)!.Type);
        Assert.Empty(f.Diagnostics.Admitted);
    }

    private sealed class AwaitSteps(bool task, bool failed, bool dependent) : IAsyncOperandSteps, IFailureValue
    {
        public List<string> Calls { get; } = [];
        public IMistType Type { get; } = HandBuiltModel.Class("Input");

        public IFailureValue BindInput(UnaryNode node, IMistType? target)
        {
            Assert.Null(target);
            Calls.Add("bind");
            return this;
        }

        public bool ImplicitInvocation(IFailureValue value)
        {
            return false;
        }

        public IMistType Unaliased(IMistType type)
        {
            return type;
        }

        public bool IsTask(IMistType type)
        {
            return task;
        }

        public IFailureValue BindDrop(UnaryNode node, IFailureValue value, bool isImplicit)
        {
            Assert.False(isImplicit);
            Calls.Add("drop");
            return value;
        }

        public bool Failed(IFailureValue value)
        {
            Calls.Add("failed");
            return failed;
        }

        public bool NeedsAnalysis(IFailureValue value)
        {
            Calls.Add("needs");
            return dependent;
        }

        public IFailureValue Error(UnaryNode node, IFailureValue value)
        {
            Calls.Add("error");
            return value;
        }

        public IFailureValue DeferredError(UnaryNode node, IFailureValue value)
        {
            Calls.Add("defer");
            return value;
        }

        public void Report(UnaryNode node, IFailureValue value)
        {
            Calls.Add("report");
        }

        public IMistType? Target()
        {
            throw new NotSupportedException();
        }

        public object BindBody(BlockNode body, bool isAsync, IMistType? returnType, IMistType? exitCode)
        {
            throw new NotSupportedException();
        }

        public IMistType? Infer(object body, UnaryNode node)
        {
            throw new NotSupportedException();
        }

        public IMistType VoidType()
        {
            throw new NotSupportedException();
        }

        public IMistType Construct(IMistType result, bool valueTask)
        {
            throw new NotSupportedException();
        }

        public bool Identity(IMistType target, IMistType task)
        {
            throw new NotSupportedException();
        }

        public IFailureValue MakeBlock(UnaryNode node, object body, IMistType task, bool valueTask, bool targeted)
        {
            throw new NotSupportedException();
        }

        public IFailureValue? Dropped(IFailureValue value)
        {
            throw new NotSupportedException();
        }

        public IMistType? OptionalInner(IMistType type)
        {
            throw new NotSupportedException();
        }

        public IMistType LiftOptional(IMistType type)
        {
            throw new NotSupportedException();
        }

        public IFailureValue MakeFunctor(UnaryNode node, IFailureValue value, IMistType task, bool lift, bool targeted)
        {
            throw new NotSupportedException();
        }

        public IFailureValue Unresolved(UnaryNode node)
        {
            throw new NotSupportedException();
        }
    }
}