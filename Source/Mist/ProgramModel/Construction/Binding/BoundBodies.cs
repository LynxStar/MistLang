using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramModel.Construction.Binding;

internal readonly record struct BoundDelegate(Block Body, BoundChain? Chain)
{
    internal static BoundDelegate Installed(Method method)
    {
        var chain = method is Constructor constructor
            ? new BoundChain(constructor.ChainArgumentsList, constructor.ChainedConstructor, constructor.ChainParameterTypes,
                constructor.ChainContextTypes, constructor.ChainWrittenRef, constructor.ChainForm)
            : null;
        return new BoundDelegate(method.Body!, chain);
    }

    internal void Install(Method method)
    {
        method.Body!.Statements = Body.Statements;
        if(method is Constructor constructor && Chain is { } chain)
        {
            constructor.ChainArgumentsList.AddRange(chain.Arguments);
            constructor.ChainedConstructor = chain.Target;
            constructor.ChainParameterTypes = chain.ParameterTypes;
            constructor.ChainContextTypes = chain.ContextTypes;
            constructor.ChainWrittenRef = chain.WrittenRef;
            constructor.ChainForm = chain.Form;
        }
    }
}

internal sealed record BoundChain(
    IReadOnlyList<Expression> Arguments,
    Constructor? Target,
    IReadOnlyList<IMistType>? ParameterTypes,
    IReadOnlyList<IMistType>? ContextTypes,
    IReadOnlyList<bool> WrittenRef,
    CallForm? Form = null);

internal readonly record struct BoundAccessor(Block? Body, Expression? ExpressionBody, LocalVariable? ValueParameter)
{
    internal static BoundAccessor? Installed(PropertyAccessor? accessor)
    {
        return accessor is { IsAuto: false }
            ? new BoundAccessor(accessor.Body, accessor.ExpressionBody, accessor.ValueParameter)
            : null;
    }

    internal void Install(PropertyAccessor accessor)
    {
        if(Body is not null)
        {
            accessor.Body!.Statements = Body.Statements;
        }
        else
        {
            accessor.ExpressionBody = ExpressionBody;
        }

        accessor.ValueParameter = ValueParameter;
    }
}