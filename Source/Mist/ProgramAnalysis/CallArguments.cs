using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis;

internal readonly record struct CallArgument(Expression Argument, Parameter Parameter, ParameterModifier Taken)
{
    public bool Converted { get; init; }

    public void Deconstruct(out Expression argument, out Parameter parameter)
    {
        argument = Argument;
        parameter = Parameter;
    }
}

/// <summary>
/// Each argument of a call paired with the Mist or .NET parameter it fills, and the tier the argument is
/// <see cref="CallArgument.Taken"/> at: the declared one, except that an owned value passed to a .NET parameter is
/// moved into it (<see cref="ForeignMembers.Taken"/>). An operator, a user-declared cast and a .NET indexer's get or set
/// are calls like a method's, so their parameters move and lend what is passed, and a conversion into a clone newtype that copies an Owned_Value
/// without cloning it takes its operand, which would otherwise be dropped beside its copy. A parameter whose declared tier
/// <see cref="DeclarationTiers"/> refuses is left out, so the refusal at the declaration is the only one.
/// </summary>
internal static class CallArguments
{
    public static IReadOnlyList<CallArgument>? Of(object node, CloneDerivation clones)
    {
        return node switch
        {
            InvocationExpression invocation => Paired(invocation.Arguments, invocation.Parameters, invocation.Signature, invocation.Method, clones, invocation.WrittenRef),
            NewExpression creation => Paired(creation.Arguments, creation.Constructor?.ParametersList, creation.Constructor, creation.Constructor, clones, creation.WrittenRef),
            ObjectInitializerAssignment { IsTargetFailed: false, Add: { } add } entry => Paired([entry.Value], add.ParametersList, add, add, clones),
            BinaryExpression { Operator: { } called } binary => Paired([binary.Left, binary.Right], called.ParametersList, called, called, clones),
            UnaryExpression { Operator: { } called } unary => Paired([unary.Operand], called.ParametersList, called, called, clones),
            CompoundAssignmentExpression { Operator: { } called } compound => Paired([compound.Target, compound.Value], called.ParametersList, called, called, clones),
            CastExpression { Operator: { } called } cast => Paired([cast.Operand], called.ParametersList, called, called, clones),
            ImplicitConversionExpression { Operator: { } called } conversion => Paired([conversion.Operand], called.ParametersList, called, called, clones),
            IndexExpression { Indexer: { } indexer } index when ForeignMembers.Is(indexer) => Paired([index.Index], indexer.ParametersList, owner: null, indexer, clones),
            _ => null,
        };
    }

    public static IReadOnlyList<CallArgument> WithContext(object node, CloneDerivation clones)
    {
        var implicitly = FlowGraphs.Shared.Reads.ArgumentsOf(node);
        return Of(node, clones) is { } written ? implicitly.Count == 0 ? written : [.. written, .. implicitly] : implicitly;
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

    public static bool IsOperatorCall(object node)
    {
        return node is BinaryExpression { Operator: not null } or UnaryExpression { Operator: not null } or CompoundAssignmentExpression { Operator: not null }
            or CastExpression { Operator: not null } or ImplicitConversionExpression { Operator: not null }
            || (node is IndexExpression { Indexer: { } indexer } && ForeignMembers.Is(indexer));
    }

    public static Parameter? ParameterAt(IReadOnlyList<Parameter> parameters, int index)
    {
        return index < parameters.Count ? parameters[index] : parameters is [.., { IsFlattened: true } last] ? last : null;
    }

    private static bool Copies(object? callee, Expression operand, CloneDerivation clones)
    {
        return callee is CastOperator { CopiesClone: true, ClonesThrough: null } conversion && OwnedTypes.IsOwnedValue(operand.Type, clones)
            && !(conversion.CopiesDerivedClone && ResultTransfers.Discipline(operand.Type) == SubstructuralDiscipline.None && clones.Judge(operand.Type).Kind == CloneKind.Derived);
    }

    private static List<CallArgument> Paired(
        IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, Method? owner, object? callee, CloneDerivation clones, IReadOnlyList<bool>? writtenRef = null)
    {
        var pairs = new List<CallArgument>();

        for(var i = 0; parameters is not null && i < arguments.Count; i++)
        {
            if(ParameterAt(parameters, i) is { } parameter && !DeclarationTiers.Refuses(parameter, owner, clones))
            {
                pairs.Add(Copies(callee, arguments[i], clones)
                    ? new CallArgument(arguments[i], parameter, parameter.Modifier with { Ownership = OwnershipKind.Owned }) { Converted = true }
                    : new CallArgument(arguments[i], parameter, ForeignMembers.Taken(parameter, callee, arguments[i], clones, writtenRef is not null && i < writtenRef.Count && writtenRef[i])));
            }
        }

        return pairs;
    }
}