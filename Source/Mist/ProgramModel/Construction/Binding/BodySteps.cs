using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramModel.Construction.Binding;

internal class ConditionSteps(BuilderContext context) : IConditionSteps
{
    protected BuilderContext Context { get; } = context;

    public IMistType BooleanType()
    {
        return Context.Resolver.LookupWellKnown(WellKnownTypes.Boolean);
    }

    public IFailureValue ConvertDeclared(IFailureValue value, IMistType target, IClosingScope scope)
    {
        return ImplicitConversions.DeclaredAt((Expression)value, target, Context.ProgramModel.TypeInterner, ((Scope)scope, Context));
    }
}

internal abstract class BodySteps(BindingContext ctx, BuilderContext context) : ConditionSteps(context), IBodySteps
{
    protected BindingContext Ctx { get; } = ctx;

    public IClosingScope CurrentScope()
    {
        return Ctx.Scope;
    }

    public void EnterScope(IClosingScope scope)
    {
        Ctx.Scope = (BodyScope)scope;
    }

    public IClosingScope NestedScope(IClosingScope parent)
    {
        return new BodyScope((Scope)parent);
    }

    public IFailureValue BindValue(ExpressionNode node)
    {
        return ExpressionBinder.BindExpression(node, Ctx, Context);
    }

    public IBoundStatement BindBlock(BlockNode node, IClosingScope scope)
    {
        var block = new Block(node);
        BodyBinder.BindNestedBlock(block, (BodyScope)scope, Ctx, Context);
        return block;
    }
}