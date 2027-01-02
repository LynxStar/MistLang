using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Members;

internal sealed class AttributeValues(Scope scope, BuilderContext context) : IAttributeValues
{
    public List<Expression> Positional { get; } = [];

    public List<(string Name, Expression Value)> Named { get; } = [];

    public IFailureValue Bind(ExpressionNode written, IEnumType? expected)
    {
        var ctx = new BindingContext(new BodyScope(new InitializerScope(scope)), returnType: null);

        using(ctx.PushTargetType(expected))
        {
            return ExpressionBinder.BindExpression(written, ctx, context);
        }
    }

    public IFailureValue BindTypeLiteral(GenericTypeLiteralExpressionAttributeExpressionNode written)
    {
        var referenced = context.Resolver.ResolveNamed(written.Name, written.TypeArgs, scope, written);

        return referenced is ErrorType
            ? new ErrorExpression(written)
            : TypeNameValues.Literal(written, referenced, scope, context);
    }

    public IFailureValue Unbindable(AttributeExpressionNode written)
    {
        return new ErrorExpression(written);
    }

    public bool IsArrayLiteral(ExpressionNode written)
    {
        return FlagsBinder.Literal(written) is not null;
    }

    public void AddNamed(string name, IFailureValue value)
    {
        Named.Add((name, (Expression)value));
    }

    public void AddPositional(IFailureValue value)
    {
        Positional.Add((Expression)value);
    }
}