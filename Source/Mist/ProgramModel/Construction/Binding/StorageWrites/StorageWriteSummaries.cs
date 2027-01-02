using System.Collections.Immutable;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.StorageWrites;

/// <summary>
/// For every member whose body a type parameter is in scope of, the parameters whose storage reaching
/// it may write, per direction (unknown-type Requirement 9). Computed once, on the first receiver closed
/// with <c>unknown</c> that asks, from the bodies of every such member -- those not yet bound by then
/// are bound in a discarded trial, so the answer depends on the program and not on which declaration
/// the binder happened to reach first. Bodiless members answer from their signatures: a value flows in
/// through a parameter, so a parameter's type is what such a member may store.
/// </summary>
internal sealed class StorageWriteSummaries
{
    private static readonly IReadOnlySet<TypeParameter> None = ImmutableHashSet<TypeParameter>.Empty;

    private readonly HashSet<object> complete = new(ReferenceEqualityComparer.Instance);

    private readonly StorageWriteLedger ledger = new();

    /// <summary>
    /// The trial reads a complete member's final trees instead of binding it again.
    /// </summary>
    public void MarkComplete(object member)
    {
        _ = complete.Add(member);
    }

    public bool IsComplete(object member)
    {
        return complete.Contains(member);
    }

    /// <summary>
    /// False while the summaries are being computed, when the trial binding is in progress and every
    /// site admits what it finds; the real binding of those bodies asks again and is answered.
    /// </summary>
    public bool TryWrites(object member, StorageAccess side, BuilderContext context, out IReadOnlySet<TypeParameter> writes)
    {
        if(ledger.Begin())
        {
            try
            {
                ledger.Settle(Propagate(StorageWriteRoots.Gather(context, complete), context));
            }
            finally
            {
                ledger.End();
            }
        }

        var answer = ledger.Read((IStorageWriteMember)Canonical(member), side.HasFlag(StorageAccess.Write));
        writes = answer.Writes is { Count: > 0 } known ? Parameters(known) : None;
        return !answer.IsDeferred;
    }

    public static object Canonical(object member)
    {
        return member is Method method ? method.SourceDeclaration ?? (LendsClosingStorage(method) ? null : method.DefaultDeclaration) ?? method : member;
    }

    // A location of type `unknown` cannot be lent as the concrete one the object's closing takes, so such a copy keeps its signature's answer.
    private static bool LendsClosingStorage(Method method)
    {
        return method.DefaultDeclaration is not null
            && method.ParametersList.Exists(parameter => LendingConvention.PassesLocation(parameter)
                && TypeParameterOccurrences.In(parameter.Type).Any(mentioned => ReferenceEquals(mentioned.DeclaringType, method.DeclaringType)));
    }

    /// <summary>
    /// An <c>out</c> parameter carries nothing in, so it is left out; a setter's value is an input of its
    /// own.
    /// </summary>
    public static HashSet<TypeParameter> FromSignature(object member, StorageAccess side)
    {
        var writes = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);

        switch(member)
        {
            case Method method:
                CollectParameters(method.ParametersList, writes);
                break;

            case Field field when side.HasFlag(StorageAccess.Write):
                TypeParameterOccurrences.Collect(field.Type, writes);
                break;

            case Property property when side.HasFlag(StorageAccess.Write):
                TypeParameterOccurrences.Collect(property.Type, writes);
                break;

            case Indexer indexer:
                CollectParameters(indexer.ParametersList, writes);

                if(side.HasFlag(StorageAccess.Write))
                {
                    TypeParameterOccurrences.Collect(indexer.Type, writes);
                }

                break;
        }

        return writes;
    }

    private static void CollectParameters(IReadOnlyList<Parameter> parameters, HashSet<TypeParameter> into)
    {
        foreach(var parameter in parameters)
        {
            if(parameter.Modifier.Direction != ByRefDirection.Out)
            {
                TypeParameterOccurrences.Collect(parameter.Type, into);
            }
        }
    }

    internal static Dictionary<(object, StorageAccess), HashSet<TypeParameter>> Solve(IReadOnlyList<StorageWriteRoot> roots, BuilderContext context)
    {
        return Propagate(roots, context).Summaries.ToDictionary(
            summary => ((object)summary.Member, summary.IsStore ? StorageAccess.Write : StorageAccess.Read),
            summary => Parameters(summary.Writes));
    }

    private static StorageWriteSolution Propagate(IReadOnlyList<StorageWriteRoot> roots, BuilderContext context)
    {
        var interner = context.ProgramModel.TypeInterner;
        var reader = new StorageEffects(context.ProgramModel);
        var solution = new StorageWriteSolution(StorageWriteSignatures.Instance);

        foreach(var root in roots)
        {
            var member = (IStorageWriteMember)Canonical(root.Member);
            var isStore = root.Side.HasFlag(StorageAccess.Write);

            if(solution.Find(member, isStore)?.Body is not StorageWriteBody collected)
            {
                collected = new StorageWriteBody(root.Scope, reader, interner);
                solution.Add(member, isStore, collected);
            }

            var effect = collected.Effect;

            if(((root.Chained as Constructor)?.DeclaringType ?? root.Chained) is MemberType chained && root.Owner is { } owner)
            {
                effect.Edges.Add(new StorageEdge(
                    root.Chained!, StorageAccess.Read, Ancestry.SubstitutionTo(owner, chained, interner) ?? TypeSubstitution.Empty));
            }

            if(root.Defaulted is { } defaulted)
            {
                reader.DefaultOf(defaulted, effect);
            }

            if(root.Root is { } body)
            {
                reader.Collect(body, root.Owner, effect);
            }
        }

        solution.Solve();
        return solution;
    }

    private static HashSet<TypeParameter> Parameters(IReadOnlyCollection<ITypeParameter> written)
    {
        return written as HashSet<TypeParameter>
            ?? new HashSet<TypeParameter>(written.Cast<TypeParameter>(), ReferenceEqualityComparer.Instance);
    }
}