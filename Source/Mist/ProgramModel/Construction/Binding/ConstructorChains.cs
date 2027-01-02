using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Binding;

internal static class ConstructorChains
{
    public static BoundChain Bind(Constructor constructor, ConstructorChainNode node, BodyScope scope, BuilderContext context)
    {
        var steps = new ChainSteps(node, scope, context);
        var result = ConstructorChainBinding.Bind(WrittenChain.Read(node), constructor.DeclaringType, steps);
        return new BoundChain(
            steps.Arguments, (Constructor?)result.Selected, result.ParameterTypes, result.ContextTypes, steps.WrittenRef, steps.Form);
    }

    private sealed class ChainSteps(ConstructorChainNode node, BodyScope scope, BuilderContext context) : IChainSteps
    {
        private readonly BindingContext binding = new(scope, returnType: null) { IsOutsideBody = true };
        private OverloadChoice<Constructor>? choice;

        public IReadOnlyList<Expression> Arguments { get; private set; } = [];

        public IReadOnlyList<bool> WrittenRef { get; private set; } = [];

        public CallForm? Form => choice?.Form;

        public IConstructor? Selected => choice?.Selected;

        public bool HasFailure => choice?.FailureExpression is not null;

        public void BindUntyped(ArgumentListNode? arguments)
        {
            Arguments = ArgumentBinder.Bind(arguments, binding, context);
        }

        public void Select(IMistType target, ArgumentListNode? arguments)
        {
            ((Arguments, WrittenRef, _), choice) = ExpressionBinder.BindConstructorCall(target, arguments, node, binding, context);
        }

        public IMistType Close(IMistType type)
        {
            return choice!.Substitution.Apply(type, context.ProgramModel.TypeInterner);
        }

        public void KeepFailure()
        {
            Arguments = [choice!.FailureExpression!];
        }

        public void Convert()
        {
            Arguments = ImplicitConversions.AtParameters(Arguments, choice!.Form, context.ProgramModel.TypeInterner, (scope, context));
        }

        public void SettleOwnership()
        {
            Arguments = OwnedProvenance.AtParameters(context.ProgramModel.Clones, Arguments, choice!.Selected?.ParametersList);
        }
    }
}