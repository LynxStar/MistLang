using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis;

internal readonly record struct CallArgument(Expression Argument, Parameter Parameter, ParameterModifier Taken)
{
    public void Deconstruct(out Expression argument, out Parameter parameter)
    {
        argument = Argument;
        parameter = Parameter;
    }
}

/// <summary>
/// Each argument of a call paired with the Mist or .NET parameter it fills, and the tier the argument is
/// <see cref="CallArgument.Taken"/> at: the declared one, except that an owned value passed to a .NET parameter is
/// moved into it (<see cref="ForeignMembers.Taken"/>). An operator or a user-declared cast is a call like a method's,
/// so its tiered parameters move and lend what is passed; an intrinsic one is the emitter's own arithmetic on the values
/// it reads, so nothing is passed to .NET there. A parameter whose declared tier
/// <see cref="DeclarationTiers"/> refuses is left out, so the refusal at the declaration is the only one.
/// </summary>
internal static class CallArguments
{
    public static IReadOnlyList<CallArgument>? Of(object node, CloneDerivation clones)
    {
        return node switch
        {
            InvocationExpression invocation => Paired(invocation.Arguments, invocation.Parameters, invocation.Signature, invocation.Method, clones),
            NewExpression creation => Paired(creation.Arguments, creation.Constructor?.ParametersList, creation.Constructor, creation.Constructor, clones),
            ObjectInitializerAssignment { IsTargetFailed: false, Add: { } add } entry => Paired([entry.Value], add.ParametersList, add, add, clones),
            BinaryExpression { Operator: { } called } binary => Paired([binary.Left, binary.Right], called.ParametersList, called, Declared(called), clones),
            UnaryExpression { Operator: { } called } unary => Paired([unary.Operand], called.ParametersList, called, Declared(called), clones),
            CompoundAssignmentExpression { Operator: { } called } compound => Paired([compound.Target, compound.Value], called.ParametersList, called, Declared(called), clones),
            CastExpression { Operator: { } called } cast => Paired([cast.Operand], called.ParametersList, called, Declared(called), clones),
            ImplicitConversionExpression { Operator: { } called } conversion => Paired([conversion.Operand], called.ParametersList, called, Declared(called), clones),
            _ => null,
        };
    }

    public static Method? Callee(object node)
    {
        return node switch
        {
            InvocationExpression invocation => invocation.Method,
            NewExpression creation => creation.Constructor,
            ObjectInitializerAssignment entry => entry.Add,
            BinaryExpression binary => binary.Operator,
            UnaryExpression unary => unary.Operator,
            CompoundAssignmentExpression compound => compound.Operator,
            CastExpression cast => cast.Operator,
            ImplicitConversionExpression conversion => conversion.Operator,
            _ => null,
        };
    }

    private static Method? Declared(Method called)
    {
        return called.Modifiers.IsIntrinsic ? null : called;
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

    private static List<CallArgument> Paired(
        IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, Method? owner, Method? callee, CloneDerivation clones)
    {
        var pairs = new List<CallArgument>();

        for(var i = 0; parameters is not null && i < arguments.Count; i++)
        {
            if(ParameterAt(parameters, i) is { } parameter && !DeclarationTiers.Refuses(parameter, owner, clones))
            {
                pairs.Add(new CallArgument(arguments[i], parameter, ForeignMembers.Taken(parameter, callee, arguments[i], clones)));
            }
        }

        return pairs;
    }
}