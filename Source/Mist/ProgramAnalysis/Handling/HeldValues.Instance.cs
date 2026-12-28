using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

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

    private ImmutableHashSet<Held> InstanceAt(Evaluation scope, Expression read)
    {
        if(IsOrdered)
        {
            return (ReadAt(scope, read) ?? Held.Nothing).Union(stored.GetValueOrDefault(WholeInstance, Held.Nothing));
        }

        var place = PlaceOf(read);

        return stored.GetValueOrDefault(place, Held.Nothing).Union(stored.GetValueOrDefault(WholeInstance, Held.Nothing)).Add(new Held(new InstancePart(place)));
    }

    private ImmutableHashSet<Held> Built(Evaluation scope, NewExpression creation)
    {
        var entries = creation.Initializer.Where(entry => entry is { IsTargetFailed: false, Add: null, Member: not PropertyResult { Property.Setter.IsAuto: false } });

        return CallsAt(scope, creation).Concat(creation.Initializer.SelectMany(entry => CallsAt(scope, entry)))
            .Aggregate(Union(scope, entries.Select(entry => entry.Value)), (held, called) => held.Union(StoredBy(scope, called)));
    }

    private ImmutableHashSet<Held> StoredBy(Evaluation scope, CalledMember called)
    {
        return signatureOf(called) is { } signature
            ? [.. signature.Stored.Where(placed => placed.Held.Source is not InstancePart).SelectMany(placed => Mapped(scope, called, placed.Held.Source, placed.Held.OnlyIf))]
            : called is { IsPure: true, IsForeign: false } ? Union(scope, called.Arguments.Select(argument => argument.Value)) : Held.Nothing;
    }

    private Holdings StoreThrough(Evaluation scope, Holdings state, CalledMember called)
    {
        if(called is { Member: Method { DeclaringType: null, DeclaringBlock: null } })
        {
            foreach(var argument in called.Arguments.Where(argument => argument.Parameter is not null))
            {
                Grow(scope, passedTo, argument.Parameter!, Of(scope, argument.Value));
            }
        }

        if(called.LocalFunction is not null)
        {
            return IsOrdered ? state : KeepByPlace(scope, state, called);
        }

        if(HomeOf(called).Contains(Held.This))
        {
            state = Move(scope, state, called);
            called = called with { Context = [] };
            Link(scope, called);
        }

        state = StoredBy(scope, called) is { IsEmpty: false } held ? Put(scope, state, HomeOf(called), WholeInstance, held, isLinked: false) : state;

        return RunOthers(scope, state, called);
    }

    private Holdings KeepByPlace(Evaluation scope, Holdings state, CalledMember function)
    {
        Link(scope, function);

        foreach(var (place, held) in signatureOf(function)?.Stored.Where(placed => placed.Held.Source is not InstancePart) ?? [])
        {
            Keep(scope, place, Mapped(scope, function, held.Source, held.OnlyIf));
        }

        return state;
    }

    private void Link(Evaluation scope, CalledMember called)
    {
        var own = IsOnOwnInstance(called);

        if(signatureOf(called) is not { } signature)
        {
            Link(scope, own ? WholeInstance : PlaceOf(called.Receiver!), StoredBy(scope, called));
            return;
        }

        foreach(var (place, held) in signature.Stored)
        {
            HasMoves |= own && called.RunsOnInstance && place is not WholeInstance && held.Source is InstancePart { Place: not WholeInstance };
            Link(scope, own ? place : PlaceOf(called.Receiver!), held.Source is InstancePart part && own
                ? changeability.Closed(held.OnlyIf, called.Closing).Select(parameter => new Held(part, parameter))
                : Mapped(scope, called, held.Source, held.OnlyIf));
        }
    }

    private void Link(Evaluation scope, string place, IEnumerable<Held> held)
    {
        Grow(scope, links, place, [.. held.Where(value => IsInstanceFollowed || !HandlingPromises.IsPromised(value.Source))]);
    }

    private Holdings Put(Evaluation scope, Holdings state, IReadOnlySet<object> storages, string place, ImmutableHashSet<Held> held, bool isLinked = true)
    {
        if(storages.Contains(Held.This))
        {
            Keep(scope, place, held);

            if(isLinked)
            {
                Link(scope, place, held);
            }
        }

        return storages.OfType<LocalVariable>().Aggregate(state, (current, local) => Set(scope, current, local, held, mayKeep: true));
    }

    private void Keep(Evaluation scope, string place, IEnumerable<Held> held)
    {
        Grow(scope, stored, place, [.. held.Where(value => value.Source is not InstancePart && (IsInstanceFollowed || !HandlingPromises.IsPromised(value.Source)))]);
    }

    private void Grow<TKey>(Evaluation scope, Dictionary<TKey, ImmutableHashSet<Held>> into, TKey key, ImmutableHashSet<Held> held)
        where TKey : notnull
    {
        if(scope.IsRunningOthers || scope.IsSure)
        {
            return;
        }

        var known = into.GetValueOrDefault(key, Held.Nothing);
        var joined = known.Union(held);
        grew |= joined.Count != known.Count;
        into[key] = joined;
    }
}