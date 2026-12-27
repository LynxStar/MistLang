using System.Collections.Immutable;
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
    public static readonly IReadOnlySet<object> None = ImmutableHashSet<object>.Empty;

    public static IReadOnlySet<object> Of(object root, CompoundAssignments compounds, IReadOnlyDictionary<object, HashSet<Expression>>? writes = null)
    {
        var unseen = new HashSet<object>(ReferenceEqualityComparer.Instance);

        foreach(var node in BodyWalker.DescendantsAndSelf(root))
        {
            switch(node)
            {
                case LambdaExpression lambda:
                    AddCapturedWrites(unseen, lambda.Parameters, Captures.Inside(lambda), compounds, writes);
                    break;

                case LocalFunctionStatement function:
                    AddCapturedWrites(unseen, function.Parameters, Captures.Inside(function), compounds, writes);
                    break;

                case AsyncBlockExpression block:
                    AddCapturedWrites(unseen, [], BodyWalker.DescendantsAndSelf(block.Body).ToList(), compounds, writes);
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

                case RefRebindStatement { Local: { } local } rebind:
                    _ = unseen.Add(local);
                    var locations = BodyHolders.ReturnsRef(rebind.Source) ? BodyHolders.Places(rebind.Source) : [rebind.Source];
                    unseen.UnionWith(locations.Select(Referenced).OfType<object>());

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

    private static void AddCapturedWrites(
        HashSet<object> unseen, IEnumerable<LocalVariable> parameters, IReadOnlyList<object> inside, CompoundAssignments compounds, IReadOnlyDictionary<object, HashSet<Expression>>? writes)
    {
        unseen.UnionWith(CapturedWrites(Captures.OwnNames(parameters, inside), inside, compounds, writes));
    }

    public static IEnumerable<object> CapturedWrites(HashSet<LocalVariable> own, IReadOnlyList<object> inside, CompoundAssignments compounds, IReadOnlyDictionary<object, HashSet<Expression>>? writes = null)
    {
        var targets = writes is null
            ? inside.SelectMany(node => Stores(node, compounds).Select(store => store.Target))
            : inside.SelectMany(node => writes.GetValueOrDefault(node) ?? []);

        return targets.Select(Referenced).OfType<object>().Where(written => written is not LocalVariable local || !own.Contains(local));
    }

    public static IEnumerable<(Expression Target, Expression? Value)> Stores(object node, CompoundAssignments compounds)
    {
        return node switch
        {
            AssignmentExpression assignment => Deconstructions.Pairs(assignment).Select(store => (store.Target, (Expression?)store.Value)),
            CompoundAssignmentExpression compound => [(compound.Target, compounds.LongForm(compound).Value)],
            SwapExpression or ReplaceExpression => Exchanges.Stores(node).Select(store => (store.Target, (Expression?)store.Value)),
            LocalDeclarationStatement { Local.IsRef: true, Initializer: { } initializer } => [(initializer, null)],
            RefRebindStatement { Local: not null } rebind => [(rebind.Source, null)],
            Expression expression => ByRef(expression).Select(target => (target, (Expression?)null)),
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
            MemberAccessExpression { Member: FieldResult field, Receiver: var receiver } => TupleStorage.PositionalField(receiver.Type, field.Field),
            _ => null,
        };
    }
}