using System.Collections.Immutable;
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
    private readonly Dictionary<object, ImmutableHashSet<Held>> passedTo = new(ReferenceEqualityComparer.Instance);

    public ImmutableHashSet<Held> Stored => stored.Values.Aggregate(Held.Nothing, (all, held) => all.Union(held));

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
        return location switch
        {
            FieldReferenceExpression field => field.Field.Name,
            PropertyReferenceExpression property => property.Property.Name,
            MemberAccessExpression { Receiver: ThisExpression } access => access.MemberName,
            MemberAccessExpression access => PlaceOf(access.Receiver),
            SpreadExpression spread => PlaceOf(spread.Operand),
            _ => WholeInstance,
        };
    }

    private ImmutableHashSet<Held> InstanceAt(string place)
    {
        return stored.GetValueOrDefault(place, Held.Nothing).Union(stored.GetValueOrDefault(WholeInstance, Held.Nothing)).Add(new Held(Held.This));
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
            ? [.. signature.Stored.SelectMany(held => Mapped(called, held.Source, held.OnlyIf))]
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

        return HomeOf(called) is { } home && StoredBy(called) is { IsEmpty: false } held ? Put(state, home, WholeInstance, held) : state;
    }

    private Holdings Put(Holdings state, object? storage, string place, ImmutableHashSet<Held> held)
    {
        if(storage is LocalVariable local)
        {
            return Set(state, local, held, mayKeep: true);
        }

        if(ReferenceEquals(storage, Held.This))
        {
            Keep(place, held);
        }

        return state;
    }

    private void Keep(string place, IEnumerable<Held> held)
    {
        Grow(stored, place, [.. held.Where(value => !ReferenceEquals(value.Source, Held.This) && (IsInstanceFollowed || !HandlingPromises.IsPromised(value.Source)))]);
    }

    private void Grow<TKey>(Dictionary<TKey, ImmutableHashSet<Held>> into, TKey key, ImmutableHashSet<Held> held)
        where TKey : notnull
    {
        var known = into.GetValueOrDefault(key, Held.Nothing);
        var joined = known.Union(held);
        grew |= joined.Count != known.Count;
        into[key] = joined;
    }
}