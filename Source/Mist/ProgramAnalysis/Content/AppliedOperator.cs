using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Content;

internal readonly record struct AppliedOperator(Expression Site, Method Method, TypeSubstitution Closing)
{
    public static AppliedOperator? Of(object? site)
    {
        return site switch
        {
            BinaryExpression { Operator: { } method } binary => new(binary, method, binary.OperatorClosing),
            UnaryExpression { Operator: { } method } unary => new(unary, method, unary.OperatorClosing),
            CompoundAssignmentExpression { Operator: { } method } compound => new(compound, method, compound.OperatorClosing),
            CastExpression { Operator: { } method } cast => new(cast, method, cast.OperatorClosing),
            ImplicitConversionExpression { Operator: { } method } conversion => new(conversion, method, conversion.OperatorClosing),
            _ => null,
        };
    }

    public static AppliedOperator? Dispatch(object? site)
    {
        return Of(site) is { Method.Modifiers.IsIntrinsic: false } applied ? applied : null;
    }

    public IReadOnlyList<Expression> Operands => Site switch
    {
        BinaryExpression binary => [binary.Left, binary.Right],
        UnaryExpression unary => [unary.Operand],
        CompoundAssignmentExpression compound => [compound.Target, compound.Value],
        CastExpression cast => [cast.Operand],
        ImplicitConversionExpression conversion => [conversion.Operand],
        _ => throw new InvalidOperationException(),
    };

    public IReadOnlyList<Expression> Inputs => Site is CompoundAssignmentExpression compound
        ? Method.ParametersList.Count == 1 ? [compound.TargetRead] : [compound.TargetRead, compound.Value]
        : Operands;

    public IReadOnlyList<IMistType>? Targets => Site switch
    {
        BinaryExpression binary => binary.ParameterTypes,
        UnaryExpression unary => unary.ParameterTypes,
        CompoundAssignmentExpression compound => compound.ParameterTypes,
        CastExpression { ParameterType: { } slot } => [slot],
        ImplicitConversionExpression { ParameterType: { } slot } => [slot],
        _ => null,
    };
}