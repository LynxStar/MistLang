using System.Collections.Immutable;
using Mist.ProgramModel.Construction.Resolution;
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

    private Dictionary<(object Member, StorageAccess Side), HashSet<TypeParameter>>? computed;

    private bool computing;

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
        if(computing)
        {
            writes = None;
            return false;
        }

        computed ??= Compute(context);
        var canonical = Canonical(member);
        var direction = member is Method || !side.HasFlag(StorageAccess.Write) ? StorageAccess.Read : StorageAccess.Write;

        writes = computed.TryGetValue((canonical, direction), out var summarized) ? summarized : FromSignature(canonical, direction);
        return true;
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

    private Dictionary<(object, StorageAccess), HashSet<TypeParameter>> Compute(BuilderContext context)
    {
        computing = true;

        try
        {
            return Solve(StorageWriteRoots.Gather(context, complete), context);
        }
        finally
        {
            computing = false;
        }
    }

    internal static Dictionary<(object, StorageAccess), HashSet<TypeParameter>> Solve(IReadOnlyList<StorageWriteRoot> roots, BuilderContext context)
    {
        var interner = context.ProgramModel.TypeInterner;
        var effects = new Dictionary<(object, StorageAccess), StorageEffect>();
        var scopes = new Dictionary<(object, StorageAccess), HashSet<TypeParameter>>();
        var reader = new StorageEffects(context.ProgramModel);

        foreach(var root in roots)
        {
            var key = (Canonical(root.Member), root.Side);

            if(!effects.TryGetValue(key, out var effect))
            {
                effect = new StorageEffect();
                effects[key] = effect;
                scopes[key] = root.Scope;

                if(key.Item1 is Constructor constructor)
                {
                    effect.Direct.UnionWith(FromSignature(constructor, StorageAccess.Read));
                }
            }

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

        var writes = effects.ToDictionary(
            pair => pair.Key,
            pair => new HashSet<TypeParameter>(pair.Value.Direct.Where(scopes[pair.Key].Contains), ReferenceEqualityComparer.Instance));

        CloseParameters(effects, reader, interner);
        var changed = true;

        while(changed)
        {
            changed = false;

            foreach(var (key, effect) in effects)
            {
                var own = writes[key];
                var scope = scopes[key];

                foreach(var edge in effect.Edges)
                {
                    var calleeKey = (Canonical(edge.Callee), edge.Side);
                    var calleeWrites = writes.TryGetValue(calleeKey, out var summarized) ? summarized : FromSignature(calleeKey.Item1, edge.Side);

                    foreach(var written in ReferenceEquals(calleeWrites, own) ? [.. own] : calleeWrites)
                    {
                        foreach(var parameter in TypeParameterOccurrences.In(edge.Substitution.Apply(written, interner)))
                        {
                            changed |= scope.Contains(parameter) && own.Add(parameter);
                        }
                    }
                }
            }
        }

        return writes;
    }

    /// <summary>
    /// Gives a caller the default or the construction its type argument chooses in a callee that takes the default of a
    /// parameter or constructs one. It ends: either adds an edge only for a construction the argument spells, and that
    /// edge's own arguments are parts of that construction.
    /// </summary>
    private static void CloseParameters(Dictionary<(object, StorageAccess), StorageEffect> effects, StorageEffects reader, TypeInterner interner)
    {
        var closed = new HashSet<(StorageEffect Caller, int Edge, TypeParameter Parameter, bool IsConstructed)>();
        var changed = true;

        while(changed)
        {
            changed = false;

            foreach(var effect in effects.Values)
            {
                for(var i = 0; i < effect.Edges.Count; i++)
                {
                    var edge = effect.Edges[i];

                    if(!effects.TryGetValue((Canonical(edge.Callee), edge.Side), out var callee))
                    {
                        continue;
                    }

                    foreach(var parameter in callee.Defaulted.ToList())
                    {
                        if(closed.Add((effect, i, parameter, false)))
                        {
                            reader.DefaultOf(edge.Substitution.Apply(parameter, interner), effect);
                            changed = true;
                        }
                    }

                    foreach(var parameter in callee.Constructed.ToList())
                    {
                        if(closed.Add((effect, i, parameter, true)))
                        {
                            reader.ConstructionOf(edge.Substitution.Apply(parameter, interner), effect);
                            changed = true;
                        }
                    }
                }
            }
        }
    }
}