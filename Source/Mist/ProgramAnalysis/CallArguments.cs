using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Each argument of a call paired with the Mist or .NET parameter it fills. An operator or a user-declared cast
/// is a call like a method's, so its tiered parameters move and lend what is passed. A parameter whose declared
/// tier <see cref="DeclarationTiers"/> refuses is left out, so the refusal at the declaration is the only one.
/// </summary>
internal static class CallArguments
{
    public static IReadOnlyList<(Expression Argument, Parameter Parameter)>? Of(object node, CloneDerivation clones)
    {
        return node switch
        {
            InvocationExpression invocation => Paired(invocation.Arguments, invocation.Parameters, invocation.Signature, clones),
            NewExpression creation => Paired(creation.Arguments, creation.Constructor?.ParametersList, creation.Constructor, clones),
            ObjectInitializerAssignment { IsTargetFailed: false, Add: { } add } entry => Paired([entry.Value], add.ParametersList, add, clones),
            BinaryExpression { Operator: { } called } binary => Paired([binary.Left, binary.Right], called.ParametersList, called, clones),
            UnaryExpression { Operator: { } called } unary => Paired([unary.Operand], called.ParametersList, called, clones),
            CompoundAssignmentExpression { Operator: { } called } compound => Paired([compound.Target, compound.Value], called.ParametersList, called, clones),
            CastExpression { Operator: { } called } cast => Paired([cast.Operand], called.ParametersList, called, clones),
            ImplicitConversionExpression { Operator: { } called } conversion => Paired([conversion.Operand], called.ParametersList, called, clones),
            _ => null,
        };
    }

    public static bool IsOperatorCall(object node)
    {
        return node is BinaryExpression { Operator: not null } or UnaryExpression { Operator: not null } or CompoundAssignmentExpression { Operator: not null }
            or CastExpression { Operator: not null } or ImplicitConversionExpression { Operator: not null };
    }

    public static Parameter? ParameterAt(IReadOnlyList<Parameter> parameters, int index)
    {
        return index < parameters.Count ? parameters[index] : parameters is [.., { IsFlattened: true } last] ? last : null;
    }

    private static List<(Expression Argument, Parameter Parameter)> Paired(
        IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, Method? owner, CloneDerivation clones)
    {
        var pairs = new List<(Expression Argument, Parameter Parameter)>();

        for(var i = 0; parameters is not null && i < arguments.Count; i++)
        {
            if(ParameterAt(parameters, i) is { } parameter && !DeclarationTiers.Refuses(parameter, owner, clones))
            {
                pairs.Add((arguments[i], parameter));
            }
        }

        return pairs;
    }
}