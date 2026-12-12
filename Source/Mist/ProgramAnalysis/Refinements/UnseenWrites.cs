using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Refinements;

/// <summary>
/// Captured writes, a ref-like value a call builds from what it is handed by reference, and refs to storage
/// <see cref="BodyHolders"/> cannot name can invalidate facts outside this body's flow. Proofs have no runtime
/// guard, so these holders and aliases retain only declared types, which still constrain every write.
/// </summary>
internal static class UnseenWrites
{
    public static readonly IReadOnlySet<object> None = new HashSet<object>();

    public static IReadOnlySet<object> Of(object root, IReadOnlySet<object>? reached = null)
    {
        var unseen = new HashSet<object>(ReferenceEqualityComparer.Instance);

        foreach(var node in BodyWalker.DescendantsAndSelf(root))
        {
            switch(node)
            {
                case LambdaExpression lambda:
                    AddCapturedWrites(unseen, lambda.Parameters, Captures.Inside(lambda), reached);
                    break;

                case LocalFunctionStatement function:
                    AddCapturedWrites(unseen, function.Parameters, Captures.Inside(function), reached);
                    break;

                case AsyncBlockExpression block:
                    AddCapturedWrites(unseen, [], BodyWalker.DescendantsAndSelf(block.Body).ToList(), reached);
                    break;

                case Expression { Type: var type } built and (InvocationExpression or NewExpression) when RefStructs.Is(type):
                    unseen.UnionWith(BodyHolders.Places(built).Select(Referenced).OfType<object>());
                    break;

                case InvocationExpression call:
                    AddByRef(unseen, call.Arguments, call.Parameters);
                    break;

                case NewExpression creation:
                    AddByRef(unseen, creation.Arguments, creation.Constructor?.ParametersList);
                    break;

                case LocalDeclarationStatement { Local: { IsRef: true } alias, Initializer: var aliased } when BodyHolders.Named(aliased) is null:
                    if(aliased is not null && BodyHolders.ReturnsRef(aliased))
                    {
                        unseen.UnionWith(BodyHolders.Places(aliased).Where(place => BodyHolders.Named(place) is null).Select(Referenced).OfType<object>());
                        break;
                    }

                    _ = unseen.Add(alias);
                    if(Referenced(aliased) is { } target)
                    {
                        _ = unseen.Add(target);
                    }

                    break;
            }
        }

        return unseen;
    }

    private static void AddCapturedWrites(HashSet<object> unseen, IEnumerable<LocalVariable> parameters, IReadOnlyList<object> inside, IReadOnlySet<object>? reached)
    {
        unseen.UnionWith(CapturedWrites(Captures.OwnNames(parameters, inside), inside, reached));
    }

    public static IEnumerable<object> CapturedWrites(HashSet<LocalVariable> own, IReadOnlyList<object> inside, IReadOnlySet<object>? reached = null)
    {
        var targets = inside.Where(node => reached is null || reached.Contains(node)).SelectMany(node => Written(node, reached is not null));

        return targets.Select(Referenced).OfType<object>().Where(written => written is not LocalVariable local || !own.Contains(local));
    }

    private static IEnumerable<Expression> Written(object node, bool voidOnly)
    {
        return node switch
        {
            AssignmentExpression assignment => Deconstructions.Pairs(assignment)
                .Where(store => !voidOnly || FactFlow.MayBeVoid(store.Value)).Select(store => store.Target),
            CompoundAssignmentExpression compound when !voidOnly || FactFlow.MayBeVoid(CompoundAssignments.LongForm(compound).Value) => [compound.Target],
            SwapExpression or ReplaceExpression => Exchanges.Stores(node)
                .Where(store => !voidOnly || FactFlow.MayBeVoid(store.Value)).Select(store => store.Target),
            LocalDeclarationStatement { Local.IsRef: true, Initializer: { } initializer } => [initializer],
            Expression expression => ByRef(expression),
            _ => [],
        };
    }

    private static IEnumerable<Expression> ByRef(Expression node)
    {
        if(BodyHolders.ReturnsRef(node) || RefStructs.Is(node.Type))
        {
            return BodyHolders.Places(node);
        }

        var (arguments, parameters) = BodyHolders.Arguments(node);
        return (arguments ?? []).Where((_, i) => parameters is not null && i < parameters.Count && parameters[i].Modifier.Direction is ByRefDirection.Ref or ByRefDirection.Out);
    }

    private static void AddByRef(HashSet<object> unseen, IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters)
    {
        for(var i = 0; parameters is not null && i < arguments.Count && i < parameters.Count; i++)
        {
            if(parameters[i].Modifier.Direction is ByRefDirection.Ref or ByRefDirection.Out && BodyHolders.Named(arguments[i]) is null && Referenced(arguments[i]) is { } passed)
            {
                _ = unseen.Add(passed);
            }
        }
    }

    private static object? Referenced(Expression? expression)
    {
        return expression switch
        {
            LocalReferenceExpression local => local.Local,
            FieldReferenceExpression field => field.Field,
            MemberAccessExpression { Member: FieldResult field } => field.Field,
            _ => null,
        };
    }
}