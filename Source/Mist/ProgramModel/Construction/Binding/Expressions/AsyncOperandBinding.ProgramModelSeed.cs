using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal interface IAsyncOperandSteps
{
    IMistType? Target();
    object BindBody(BlockNode body, bool isAsync, IMistType? returnType, IMistType? exitCode);
    IMistType? Infer(object body, UnaryNode node);
    IMistType VoidType();
    IMistType Construct(IMistType result, bool valueTask);
    bool Identity(IMistType target, IMistType task);
    IFailureValue MakeBlock(UnaryNode node, object body, IMistType task, bool valueTask, bool targeted);
    IFailureValue BindInput(UnaryNode node, IMistType? target);
    bool ImplicitInvocation(IFailureValue value);
    IFailureValue? Dropped(IFailureValue value);
    IMistType Unaliased(IMistType subject);
    bool IsTask(IMistType subject);
    IMistType? OptionalInner(IMistType subject);
    IMistType LiftOptional(IMistType subject);
    IFailureValue MakeFunctor(UnaryNode node, IFailureValue value, IMistType task, bool lift, bool targeted);
    IFailureValue BindDrop(UnaryNode node, IFailureValue value, bool isImplicit);
    bool Failed(IFailureValue value);
    bool NeedsAnalysis(IFailureValue value);
    IFailureValue Error(UnaryNode node, IFailureValue value);
    IFailureValue DeferredError(UnaryNode node, IFailureValue value);
    void Report(UnaryNode node, IFailureValue value);
    IFailureValue Unresolved(UnaryNode node);
}

internal static class AsyncOperandBinding
{
    public static IFailureValue Bind(UnaryNode node, IAsyncOperandSteps steps)
    {
        if(node is AsyncBlockExpressionUnaryNode plain)
        {
            return Block(node, plain.Body, false, steps);
        }

        if(node is AsyncHintBlockExpressionUnaryNode hinted)
        {
            return Block(node, hinted.Body, hinted.Hint.Lexeme == "valuetask", steps);
        }

        if(node is AsyncExpressionUnaryNode functor)
        {
            return Functor(node, functor.Operand, steps);
        }

        if(node is AwaitExpressionUnaryNode awaiting)
        {
            return AwaitOperand(node, awaiting.Operand, steps);
        }

        return steps.Unresolved(node);
    }

    private static IFailureValue Block(UnaryNode node, BlockNode body, bool valueTask, IAsyncOperandSteps steps)
    {
        var target = steps.Target();
        var bound = steps.BindBody(body, true, null, null);
        var result = steps.Infer(bound, node) ?? steps.VoidType();
        var task = steps.Construct(result, valueTask);
        return steps.MakeBlock(node, bound, task, valueTask, Gives(target, task, steps));
    }

    private static bool Gives(IMistType? target, IMistType task, IAsyncOperandSteps steps)
    {
        if(target is IMistType expected)
        {
            return ReferenceEquals(expected, task) || steps.Identity(expected, task);
        }

        return false;
    }

    private static IFailureValue Operand(UnaryNode node, IAsyncOperandSteps steps)
    {
        var value = steps.BindInput(node, null);
        if(steps.ImplicitInvocation(value))
        {
            return steps.Dropped(value) ?? value;
        }

        return value;
    }

    private static IFailureValue Functor(UnaryNode node, UnaryNode input, IAsyncOperandSteps steps)
    {
        var target = steps.Target();
        var value = Operand(input, steps);
        var task = steps.Unaliased(value.Type);
        if(steps.IsTask(task))
        {
            return steps.MakeFunctor(node, value, task, false, false);
        }

        var held = value.Type;
        if(steps.OptionalInner(held) is ITypeAlias alias && steps.Unaliased(alias) is IConstructedType inner && steps.IsTask(inner))
        {
            held = steps.LiftOptional(inner);
        }

        var lifted = steps.Construct(held, false);
        return steps.MakeFunctor(node, value, lifted, true, Gives(target, lifted, steps));
    }

    private static IFailureValue AwaitOperand(UnaryNode node, UnaryNode input, IAsyncOperandSteps steps)
    {
        var value = Operand(input, steps);
        if(steps.IsTask(steps.Unaliased(value.Type)))
        {
            return steps.BindDrop(node, value, false);
        }

        if(steps.Failed(value))
        {
            return steps.Error(node, value);
        }

        if(steps.NeedsAnalysis(value))
        {
            return steps.DeferredError(node, value);
        }

        steps.Report(node, value);
        return steps.Error(node, value);
    }
}