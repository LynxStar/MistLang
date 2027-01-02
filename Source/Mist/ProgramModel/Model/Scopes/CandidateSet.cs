using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Model.Scopes;

/// <summary>
/// The matches found for a name within one unit of lookup -- a scope, or a type together with its
/// bases -- before deciding between them. Collecting first is what lets a genuine conflict be
/// reported instead of resolving to whichever store happened to be probed first.
/// <para>
/// Candidates carry the depth they were found at: 0 for the type itself, 1 for its immediate bases,
/// and so on. Depth decides shadowing, and the two kinds of member shadow differently. A field,
/// property or type name is answered by the nearest of its kind, and a name answered at one depth is
/// not in conflict with another kind's at a greater one. Methods do not shadow by name at all -- they
/// accumulate into one overload set spanning every depth, and only an identical signature resolves to
/// a single declaration, the one <see cref="MethodGroups.Merge"/> keeps.
/// </para>
/// </summary>
internal sealed class CandidateSet(bool closesSignatures = false)
{
    private readonly MethodGroups groups = new();
    private readonly NearestCandidates others = new();

    public bool IsEmpty => groups.Count == 0 && others.Count == 0;

    public void Add(LookupResult candidate)
    {
        Add(candidate, depth: 0);
    }

    public void Add(LookupResult candidate, int depth)
    {
        if(candidate is MethodGroupResult group)
        {
            AddMethods(group, depth);
            return;
        }

        others.Add(candidate, depth);
    }

    /// <summary>
    /// Neither a nested type nor a type parameter is instance or static state, so member visibility
    /// does not apply.
    /// </summary>
    public void AddTypeNames(Dictionary<string, IMistType> table, LookupRequest request)
    {
        if(table.TryGetValue(request.Name, out var type))
        {
            Add(new TypeResult(type));
        }
    }

    /// <summary>
    /// Ambiguity is per unit, not global: an inner scope's single answer beats an outer scope's
    /// conflict, because the outer scope is never asked.
    /// </summary>
    public LookupResult Resolve(IMistType? receiver = null, TypeInterner? nativeSlotInterner = null)
    {
        if(groups.Count == 0)
        {
            return others.Decide(methods: null, methodDepth: 0);
        }

        var facts = new MethodGroupFacts(receiver, nativeSlotInterner);
        var merged = groups.Merge(facts, facts.Receiver, closesSignatures, readsNativeSlots: nativeSlotInterner is not null);
        return others.Decide(merged.Count > 0 ? Group(merged) : null, groups.NearestDepth);
    }

    private void AddMethods(MethodGroupResult group, int depth)
    {
        var placed = groups.Open(depth);
        foreach(var method in group.Methods)
        {
            placed.Add(method, method.DeclaringType, group.Paths?.GetValueOrDefault(method), hasBody: method.Body is not null,
                isDeclared: method.DeclarationNode is not null, method.IsDerivedClone,
                hasNativeSlot: method.SlotKind != NativeSlotKind.None, hasConstraintName: method.ConstraintOverloadName is not null);
        }
    }

    private static MethodGroupResult Group(IReadOnlyList<MergedMethod> merged)
    {
        var methods = new List<Method>(merged.Count);
        var paths = new Dictionary<Method, IReadOnlyList<ConstructedType>>(ReferenceEqualityComparer.Instance);
        foreach(var kept in merged)
        {
            var method = (Method)kept.Method;
            methods.Add(method);
            if(kept.Path is not null)
            {
                paths[method] = (IReadOnlyList<ConstructedType>)kept.Path;
            }
        }

        return new MethodGroupResult(methods, paths.Count == 0 ? null : paths);
    }
}