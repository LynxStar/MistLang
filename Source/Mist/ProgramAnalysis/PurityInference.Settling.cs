using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal sealed partial class PurityInference
{
    private readonly Dictionary<object, HashSet<object>> readers = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> stale = new(ReferenceEqualityComparer.Instance);
    private object? judging;

    private void Settle()
    {
        running = true;
        settled.Clear();
        var changed = true;

        while(changed || dirty)
        {
            changed = false;
            dirty = false;
            while(pendingBodies.TryDequeue(out var register))
            {
                register();
            }

            readonlyInference = new ReadonlyInference(flowGraphs, publishedConstructors, Answer, Formatting, Clones, KeepsAllocation, ConstructorIsReadonly);

            foreach(var member in inferred.Keys.ToList())
            {
                if(stale.Remove(member) && !(member is Constructor or ConcreteType && publishedConstructors.Of(member) is not null))
                {
                    changed |= Falls(member);
                }
            }
        }

        origins.Clear();
        stale.Clear();
        running = false;
    }

    // Judging Local under the kind Readonly has reached makes the outcome depend on the order members fall in, so a round keeps
    // the order of inferred and skips only a member whose judgement would read exactly what it read before. Falling makes a
    // member stale again only if it read its own answer; otherwise judging it again would find the same.
    private bool Falls(object member)
    {
        judging = member;
        origins.Clear();
        var before = inferred[member];
        var after = Judged(member, before);
        judging = null;

        if(after == before)
        {
            return false;
        }

        inferred[member] = after;
        Outdate(member);
        return true;
    }

    private Promise Judged(object member, Promise current)
    {
        if(current.Readonly && !ReadonlyBy(member))
        {
            current = current with { Readonly = false, Pure = false };
        }

        if(current.Pure && Refused(member, ScopeKind.Pure))
        {
            current = current with { Pure = false };
        }

        if(current.Local && Refused(member, current.Readonly ? ScopeKind.LocalReadonly : ScopeKind.Local))
        {
            current = current with { Local = false };
        }

        // A frozen level also describes loans used only to read stable storage.
        return !current.RequiresFrozenReceiver && (current.Pure || DeclaredOf(member).Pure)
            && member is Method { Modifiers.IsStatic: false, DeclaredThisTier: null, DeclaringType: not null } method
            && Origins.ReceiverLevel(flowGraphs, method, signatures) == ThisTier.Frozen && Refused(member, ScopeKind.Pure, externalThis: true)
                ? current with { RequiresFrozenReceiver = true }
                : current;
    }

    private Promise Inferred(object member)
    {
        Reads(member);
        return inferred.GetValueOrDefault(member);
    }

    private AccessorOwner? OwnerOf(PropertyAccessor accessor)
    {
        Reads(accessor);
        return accessors.GetValueOrDefault(accessor);
    }

    private void Reads(object source)
    {
        if(judging is null)
        {
            return;
        }

        if(!readers.TryGetValue(source, out var known))
        {
            readers[source] = known = new(ReferenceEqualityComparer.Instance);
        }

        _ = known.Add(judging);
    }

    private void Changed(object source)
    {
        _ = stale.Add(source);
        Outdate(source);
    }

    private void Outdate(object source)
    {
        if(readers.Remove(source, out var known))
        {
            stale.UnionWith(known);
        }
    }
}