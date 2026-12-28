using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Holdings = System.Collections.Immutable.ImmutableDictionary<Mist.ProgramModel.Model.LocalVariable, System.Collections.Immutable.ImmutableHashSet<Mist.ProgramAnalysis.Handling.Held>>;

namespace Mist.ProgramAnalysis.Handling;

internal sealed partial class HeldValues
{
    private const string WholeInstance = "";

    private readonly Dictionary<string, ImmutableHashSet<Held>> stored = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ImmutableHashSet<Held>> links = new(StringComparer.Ordinal);
    private readonly Dictionary<object, ImmutableHashSet<Held>> passedTo = new(ReferenceEqualityComparer.Instance);

    public ImmutableHashSet<Held> Stored => stored.Values.Aggregate(Held.Nothing, (all, held) => all.Union(held));

    public ImmutableHashSet<Placed> Linked => [.. links.SelectMany(entry => entry.Value.Select(held => new Placed(entry.Key, held)))];

    /// <summary>
    /// What a method called on this instance may find in <paramref name="parts"/>. Unlike a read in this body, it counts what
    /// moved between fields, and what was put where the place is not known counts for every field.
    /// </summary>
    public ImmutableHashSet<Held> LinkedTo(IEnumerable<InstancePart> parts)
    {
        var reached = ImmutableHashSet.CreateBuilder<Held>();
        var pending = new Stack<Held>(parts.Select(part => new Held(part)));

        while(pending.TryPop(out var value))
        {
            if(reached.Add(value) && value.Source is InstancePart { Place: var place })
            {
                foreach(var held in links.Where(entry => place is WholeInstance || entry.Key is WholeInstance || entry.Key == place).SelectMany(entry => entry.Value))
                {
                    pending.Push(held with { OnlyIf = held.OnlyIf ?? value.OnlyIf });
                }
            }
        }

        return reached.ToImmutable();
    }

    /// <summary>
    /// A local function's parameter means nothing outside the body that declares it, so what leaves the body as that parameter
    /// leaves as whatever the body's own calls pass for it.
    /// </summary>
    public IReadOnlyCollection<Held> Passed(IEnumerable<Held> held)
    {
        var reached = new HashSet<Held>();
        var pending = new Stack<Held>(held);

        while(pending.TryPop(out var value))
        {
            if(reached.Add(value))
            {
                foreach(var passed in passedTo.GetValueOrDefault(value.Source, Held.Nothing))
                {
                    pending.Push(passed with { OnlyIf = passed.OnlyIf ?? value.OnlyIf });
                }
            }
        }

        return reached;
    }

    private static bool IsStored(Property property)
    {
        return property is { Modifiers.IsStatic: false } and ({ Setter.IsAuto: true } or { Setter: null, Getter.IsAuto: true });
    }

    private static string PlaceOf(Expression location)
    {
        return SourcePlace.Of(location) switch
        {
            { Site: MemberAccessExpression { Receiver: ThisExpression } access } => access.MemberName,
            { Site: MemberAccessExpression access } => PlaceOf(access.Receiver),
            { Field: { } field } => field.Name,
            { Property: { } property } => property.Name,
            { Site: SpreadExpression spread } => PlaceOf(spread.Operand),
            _ => WholeInstance,
        };
    }

    private ImmutableHashSet<Held> InstanceAt(Expression read)
    {
        if(bodyOf is not null)
        {
            return (ReadAt(read) ?? Held.Nothing).Union(stored.GetValueOrDefault(WholeInstance, Held.Nothing));
        }

        var place = PlaceOf(read);

        return stored.GetValueOrDefault(place, Held.Nothing).Union(stored.GetValueOrDefault(WholeInstance, Held.Nothing)).Add(new Held(new InstancePart(place)));
    }

    private ImmutableHashSet<Held> Built(NewExpression creation)
    {
        var entries = creation.Initializer.Where(entry => entry is { IsTargetFailed: false, Add: null, Member: not PropertyResult { Property.Setter.IsAuto: false } });

        return CallsAt(creation).Concat(creation.Initializer.SelectMany(CallsAt))
            .Aggregate(Union(entries.Select(entry => entry.Value)), (held, called) => held.Union(StoredBy(called)));
    }

    private ImmutableHashSet<Held> StoredBy(CalledMember called)
    {
        return signatureOf(called) is { } signature
            ? [.. signature.Stored.Where(placed => placed.Held.Source is not InstancePart).SelectMany(placed => Mapped(called, placed.Held.Source, placed.Held.OnlyIf))]
            : called is { IsPure: true, IsForeign: false } ? Union(called.Arguments.Select(argument => argument.Value)) : Held.Nothing;
    }

    private Holdings StoreThrough(Holdings state, CalledMember called)
    {
        if(called is { Member: Method { DeclaringType: null, DeclaringBlock: null } })
        {
            foreach(var argument in called.Arguments.Where(argument => argument.Parameter is not null))
            {
                Grow(passedTo, argument.Parameter!, Of(argument.Value));
            }
        }

        if(called.LocalFunction is not null)
        {
            return IsOrdered ? state : KeepByPlace(state, called);
        }

        if(HomeOf(called).Contains(Held.This))
        {
            state = Move(state, called);
            called = called with { Context = [] };
            Link(called);
        }

        state = StoredBy(called) is { IsEmpty: false } held ? Put(state, HomeOf(called), WholeInstance, held, isLinked: false) : state;

        return RunOthers(state, called);
    }

    private Holdings KeepByPlace(Holdings state, CalledMember function)
    {
        Link(function);

        foreach(var (place, held) in signatureOf(function)?.Stored.Where(placed => placed.Held.Source is not InstancePart) ?? [])
        {
            Keep(place, Mapped(function, held.Source, held.OnlyIf));
        }

        return state;
    }

    private void Link(CalledMember called)
    {
        var own = IsOnOwnInstance(called);

        if(signatureOf(called) is not { } signature)
        {
            Link(own ? WholeInstance : PlaceOf(called.Receiver!), StoredBy(called));
            return;
        }

        foreach(var (place, held) in signature.Stored)
        {
            HasMoves |= own && called.RunsOnInstance && place is not WholeInstance && held.Source is InstancePart { Place: not WholeInstance };
            Link(own ? place : PlaceOf(called.Receiver!), held.Source is InstancePart part && own
                ? changeability.Closed(held.OnlyIf, called.Closing).Select(parameter => new Held(part, parameter))
                : Mapped(called, held.Source, held.OnlyIf));
        }
    }

    private void Link(string place, IEnumerable<Held> held)
    {
        Grow(links, place, [.. held.Where(value => IsInstanceFollowed || !HandlingPromises.IsPromised(value.Source))]);
    }

    private Holdings Put(Holdings state, IReadOnlySet<object> storages, string place, ImmutableHashSet<Held> held, bool isLinked = true)
    {
        if(storages.Contains(Held.This))
        {
            Keep(place, held);

            if(isLinked)
            {
                Link(place, held);
            }
        }

        return storages.OfType<LocalVariable>().Aggregate(state, (current, local) => Set(current, local, held, mayKeep: true));
    }

    private void Keep(string place, IEnumerable<Held> held)
    {
        Grow(stored, place, [.. held.Where(value => value.Source is not InstancePart && (IsInstanceFollowed || !HandlingPromises.IsPromised(value.Source)))]);
    }

    private void Grow<TKey>(Dictionary<TKey, ImmutableHashSet<Held>> into, TKey key, ImmutableHashSet<Held> held)
        where TKey : notnull
    {
        if(isRunningOthers || isSure)
        {
            return;
        }

        var known = into.GetValueOrDefault(key, Held.Nothing);
        var joined = known.Union(held);
        grew |= joined.Count != known.Count;
        into[key] = joined;
    }
}