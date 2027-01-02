using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Model.Scopes;

internal sealed class MethodGroups
{
    private readonly List<MethodCandidateGroup> groups = [];

    public int Count => groups.Count;

    public int NearestDepth => groups.Count == 0 ? int.MaxValue : groups.Min(group => group.Depth);

    public MethodCandidateGroup Open(int depth)
    {
        var group = new MethodCandidateGroup(depth);
        groups.Add(group);
        return group;
    }

    public IReadOnlyList<MergedMethod> Merge(IMethodGroupFacts facts, LookupReceiverKind receiver, bool closesSignatures, bool readsNativeSlots)
    {
        groups.Sort((left, right) => left.Depth.CompareTo(right.Depth));
        var candidates = groups.SelectMany(group => group.Candidates).ToList();
        return new MethodGroupMerge(candidates, facts, receiver, closesSignatures, readsNativeSlots).Run();
    }
}

internal sealed record DefaultOrigin(IMistType Closing, int? Index);

internal sealed class StandingMethod(int? closing, string? alternate, IMethod method, MethodCandidate origin)
{
    public IMethod Method { get; private set; } = method;

    public MethodCandidate Origin { get; private set; } = origin;

    public bool Has(int? closingIndex, string? alternateSignature)
    {
        return closing == closingIndex && alternate == alternateSignature;
    }

    public void Replace(IMethod method, MethodCandidate origin)
    {
        Method = method;
        Origin = origin;
    }
}

internal sealed class MethodGroupMerge(
    List<MethodCandidate> candidates, IMethodGroupFacts facts, LookupReceiverKind receiver, bool closesSignatures, bool readsNativeSlots)
{
    private readonly bool competes = !readsNativeSlots && receiver == LookupReceiverKind.Open;
    private readonly Dictionary<string, List<StandingMethod>> standing = [];
    private readonly List<StandingMethod> order = [];
    private readonly Dictionary<IMethod, HashSet<string>> reachedSignatures = [];
    private int unresolved;

    public IReadOnlyList<MergedMethod> Run()
    {
        if(readsNativeSlots && candidates.Exists(candidate => candidate.HasNativeSlot))
        {
            DropSupersededSlots();
        }

        var fills = FilledSignatures();
        var defaults = DefaultClosings(fills);
        foreach(var candidate in candidates)
        {
            if(!IsFilled(candidate, fills))
            {
                Place(candidate, defaults?.GetValueOrDefault(candidate));
            }
        }

        return Merged();
    }

    private bool IsFilled(MethodCandidate candidate, HashSet<string> fills)
    {
        return fills.Count > 0 && candidate.IsAbstractInstance
            && facts.ClosedSignatureOf(candidate) is { } closed && fills.Contains(closed);
    }

    private void Place(MethodCandidate candidate, DefaultOrigin? origin)
    {
        var signature = GroupOf(candidate);
        var method = candidate.Method;
        int? closing = null;
        string? alternate = null;
        if(origin is not null)
        {
            closing = origin.Index;
            method = facts.AtClosing(method, origin.Closing);
        }
        else if(closesSignatures && candidate.Path is { Count: > 0 })
        {
            if(!reachedSignatures.TryGetValue(method, out var reached))
            {
                reached = [];
                reachedSignatures[method] = reached;
            }

            var closed = facts.PathSignatureOf(candidate);
            if(reached.Add(closed ?? ""))
            {
                alternate = reached.Count == 1 ? null : closed ?? Unmatched();
            }
            else if(competes && IsConditioned(candidate))
            {
                alternate = Unmatched();
            }
            else
            {
                return;
            }
        }

        if(!standing.TryGetValue(signature, out var alike))
        {
            alike = [];
            standing[signature] = alike;
        }

        var kept = alike.Find(other => other.Has(closing, alternate));
        if(competes && kept is not null && alike.TrueForAll(other => Competes(other.Origin, candidate)))
        {
            alternate = Unmatched();
            kept = null;
        }

        if(kept is not null)
        {
            if(Outlasts(candidate, kept.Origin))
            {
                kept.Replace(method, candidate);
            }

            return;
        }

        var placed = new StandingMethod(closing, alternate, method, candidate);
        alike.Add(placed);
        order.Add(placed);
    }

    private string GroupOf(MethodCandidate candidate)
    {
        var signature = facts.SignatureOf(candidate) ?? Unmatched();
        if(candidates.Exists(other => facts.AreSetApart(candidate, other) && facts.SignatureOf(other) == signature))
        {
            return signature + string.Join("|", facts.ConditionsAlongPath(candidate));
        }

        return candidate.HasConstraintName ? signature + string.Join("|", facts.ConditionsOf(candidate)) : signature;
    }

    private static bool Outlasts(MethodCandidate farther, MethodCandidate kept)
    {
        return farther.Depth > kept.Depth && farther.Owner is not IAbstractType && kept.Owner is not IAbstractType
            && !(farther.IsDerivedClone && (kept.IsDerivedClone || kept.Owner is IStructType));
    }

    private List<MergedMethod> Merged()
    {
        var merged = new List<MergedMethod>(order.Count);
        var seen = new HashSet<IMethod>();
        foreach(var stands in order)
        {
            var method = seen.Add(stands.Method) ? stands.Method : facts.ForConstraintPath(stands.Method);
            merged.Add(new MergedMethod(method, stands.Origin.Path));
        }

        return merged;
    }

    private void DropSupersededSlots()
    {
        var slots = NativeSlotsByFiller();
        var superseded = slots.Values.ToHashSet();
        foreach(var candidate in candidates)
        {
            superseded.UnionWith(facts.HiddenBy(candidate));
            if(facts.OverriddenBy(candidate) is { } overridden)
            {
                _ = superseded.Add(overridden);
            }
        }

        var keptSlots = new HashSet<IMethod>();
        _ = candidates.RemoveAll(candidate => superseded.Contains(candidate.Method)
            || (slots.TryGetValue(candidate.Method, out var slot) && !keptSlots.Add(slot)));
    }

    private Dictionary<IMethod, IMethod> NativeSlotsByFiller()
    {
        var visible = candidates.Select(candidate => candidate.Method).ToHashSet();
        return candidates.Where(candidate => candidate is { IsDeclared: true, Owner: IConcreteType })
            .DistinctBy(candidate => candidate.Owner)
            .SelectMany(facts.NativeFillsOf)
            .Where(fill => visible.Contains(fill.Filler))
            .ToDictionary(fill => fill.Filler, fill => fill.Slot);
    }

    private HashSet<string> FilledSignatures()
    {
        var fills = new HashSet<string>();
        if(receiver == LookupReceiverKind.None || !candidates.Exists(candidate => candidate.Owner is IConcreteType))
        {
            return fills;
        }

        var abstracts = candidates.Where(candidate => candidate.IsAbstractInstance)
            .Select(facts.ClosedSignatureOf).OfType<string>().ToHashSet();
        if(abstracts.Count == 0)
        {
            return fills;
        }

        foreach(var candidate in candidates)
        {
            if(candidate.Owner is IConcreteType && facts.ClosedSignatureOf(candidate) is { } signature
                && abstracts.Contains(signature) && !fills.Contains(signature) && facts.FillsSlot(candidate))
            {
                _ = fills.Add(signature);
            }
        }

        return fills;
    }

    private Dictionary<MethodCandidate, DefaultOrigin>? DefaultClosings(HashSet<string> fills)
    {
        if(receiver != LookupReceiverKind.Concrete || !candidates.Exists(candidate => candidate is { IsAbstractInstance: true, HasBody: true }))
        {
            return null;
        }

        var defaults = new List<MethodCandidate>();
        var origins = new Dictionary<MethodCandidate, DefaultOrigin>();
        var signatures = new HashSet<string>();
        var closings = new List<IMistType>();
        foreach(var candidate in candidates)
        {
            if(candidate is { IsAbstractInstance: true, HasBody: true } && facts.ClosedSignatureOf(candidate) is { } signature
                && !fills.Contains(signature) && ClosingOf(candidate) is { } closing)
            {
                _ = signatures.Add(signature);
                var index = closings.FindIndex(other => facts.AreSameClosing(other, closing));
                if(index < 0)
                {
                    index = closings.Count;
                    closings.Add(closing);
                }

                defaults.Add(candidate);
                origins[candidate] = new DefaultOrigin(closing, index);
            }
        }

        if(closings.Count == 1)
        {
            var named = defaults.Where(candidate => facts.NeedsNamedClosing(candidate, closings[0]))
                .ToDictionary(candidate => candidate, _ => new DefaultOrigin(closings[0], null));
            return named.Count == 0 ? null : named;
        }

        if(signatures.Count != 1 || readsNativeSlots || !defaults.Exists(IsConditioned))
        {
            return signatures.Count > 1 ? origins : null;
        }

        if(!facts.HasCompetingAnswers(defaults[0]))
        {
            _ = origins.Remove(defaults[0]);
        }

        return origins;
    }

    private IMistType? ClosingOf(MethodCandidate candidate)
    {
        return candidate.Path is { Count: > 0 } path && ReferenceEquals(path[^1].Definition, candidate.Owner)
            ? facts.ClosedOwnerOf(candidate)
            : candidate.Owner;
    }

    private bool Competes(MethodCandidate standing, MethodCandidate candidate)
    {
        return standing.IsAbstractInstance && candidate.IsAbstractInstance
            && (IsConditioned(standing) || IsConditioned(candidate))
            && !ReferenceEquals(standing.Owner, candidate.Owner)
            && !facts.AreRelated(standing, candidate);
    }

    private bool IsConditioned(MethodCandidate candidate)
    {
        return facts.ConditionsOf(candidate).Count > 0;
    }

    private string Unmatched()
    {
        unresolved++;
        return $"#{unresolved}";
    }
}