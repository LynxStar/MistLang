using System.Collections.Immutable;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Holdings = System.Collections.Immutable.ImmutableDictionary<Mist.ProgramModel.Model.LocalVariable, System.Collections.Immutable.ImmutableHashSet<Mist.ProgramAnalysis.Handling.Held>>;

namespace Mist.ProgramAnalysis.Handling;

internal sealed partial class HeldValues
{
    private readonly Dictionary<object, Holdings> entering = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, Ambient> ambientAt = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, ContextBinding> clauses = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, Expression> initial = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalVariable> reassigned = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<LambdaExpression, LocalVariable> namedBy = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, List<InvocationExpression>> runs = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, int> uses = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<string> sharedPlaces = new(StringComparer.Ordinal);

    public bool HasContext { get; private set; }

    public bool IsOrdered => movesOf is not null;

    /// <summary>
    /// <paramref name="called"/> with what it takes from context, for its own clauses and for what it calls in turn: from the
    /// <c>with</c> blocks written around <paramref name="node"/>, else from this member's own clause or whatever is ambient
    /// where this member runs, which its caller fills in.
    /// </summary>
    public CalledMember InContext(CalledMember called, object node)
    {
        return IsOrdered && signatureOf(called) is { Ambient: { Count: > 0 } taken }
            ? called with { Context = [.. Taken(called, taken.Where(source => TakesFromCaller(called, source)), ambientAt.GetValueOrDefault(node))] }
            : called;
    }

    public ImmutableHashSet<Held> HeldBy(HandedContext given)
    {
        return given.Value is { } value ? Of(value) : given.Own is { } own ? changeability.Narrowed([new Held(own)], given.Key) : Held.Nothing;
    }

    public ImmutableHashSet<Held> InstanceAt(object? call, InstancePart part)
    {
        return call is null || !entering.TryGetValue(call, out var state) ? Held.Nothing
            : part.Place is not WholeInstance ? HeldBy(state, SlotOf(part.Place))
            : state.Keys.OfType<FieldSlot>().Aggregate(Held.Nothing, (held, slot) => held.Union(HeldBy(state, slot)));
    }

    public ImmutableHashSet<Held> HeldIn(Expression value, InstancePart part)
    {
        if(Resolved(value) is not NewExpression creation || part.Place is WholeInstance
            || creation.Initializer.Any(entry => entry is not { Add: null, Member: FieldResult or PropertyResult { Property.Setter.IsAuto: true } }))
        {
            return Of(value);
        }

        var built = CallsAt(creation).FirstOrDefault();
        var stored = built is null ? [] : signatureOf(built)?.Stored;
        var held = Held.Nothing;
        var places = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>([part.Place]);

        while(pending.TryPop(out var place))
        {
            if(stored is null || place is WholeInstance)
            {
                return Of(value);
            }

            if(!places.Add(place))
            {
                continue;
            }

            held = held.Union(Union(creation.Initializer.Where(entry => entry.MemberName == place).Select(entry => entry.Value)));

            foreach(var placed in stored.Where(placed => placed.Place is WholeInstance || placed.Place == place))
            {
                if(placed.Held.Source is InstancePart from)
                {
                    pending.Push(from.Place);
                }
                else
                {
                    held = held.Union(Mapped(built!, placed.Held.Source, placed.Held.OnlyIf));
                }
            }
        }

        return held;
    }

    public Expression Resolved(Expression value)
    {
        var named = Operands.Unwrapped(value);
        var followed = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);

        while(named is LocalReferenceExpression { Local: var local } && !IsSource(local) && !reassigned.Contains(local) && initial.TryGetValue(local, out var given) && followed.Add(local))
        {
            named = Operands.Unwrapped(given);
        }

        return named;
    }

    private static bool TakesFromCaller(CalledMember called, object source)
    {
        return source switch
        {
            ContextBinding clause => called.Member is Method method && method.ContextBindingsList.Contains(clause),
            AmbientValue ambient => ReferenceEquals(ambient.Function, called.LocalFunction),
            _ => false,
        };
    }

    private IEnumerable<HandedContext> Taken(CalledMember called, IEnumerable<object> taken, Ambient? innermost)
    {
        foreach(var source in taken)
        {
            var key = called.Closing.Apply(source is ContextBinding clause ? clause.ContextType : ((AmbientValue)source).Key, interner: null);

            foreach(var ambient in Offering(innermost, key, []))
            {
                if(ambient is { Key: not null })
                {
                    yield return new HandedContext(source, key, ambient.Value, ambient.Clause);
                }
                else if(!ContextKeys.IsOpen(key))
                {
                    yield return new HandedContext(source, key, null, new AmbientValue(key, ambient?.Function));
                }
            }
        }
    }

    private IEnumerable<Ambient?> Offering(Ambient? ambient, IMistType key, HashSet<LambdaExpression> visited)
    {
        while(ambient is not null && (ambient.Key is { } offered ? !ContextKeys.Same(offered, key) : ambient.Lambda is not null))
        {
            if(ambient.Lambda is { } lambda && namedBy.TryGetValue(lambda, out var name) && runs.GetValueOrDefault(name, []) is var sites && uses.GetValueOrDefault(name) == sites.Count)
            {
                return visited.Add(lambda) ? sites.SelectMany(site => Offering(ambientAt.GetValueOrDefault(site), key, visited)) : [];
            }

            ambient = ambient.Outer;
        }

        return [ambient];
    }

    private static Ambient? Clauses(Method method, Ambient? outer)
    {
        return method.ContextBindingsList.Aggregate(outer, (ambient, clause) => new Ambient(clause.ContextType, null, clause, ambient));
    }

    private void RelateContext(object node, Ambient? ambient)
    {
        HasContext |= node is WithBlockStatement or LocalFunctionStatement { Function.ContextBindingsList.Count: > 0 };

        if(!IsOrdered)
        {
            return;
        }

        if(ambient is not null)
        {
            ambientAt[node] = ambient;
        }

        foreach(var argument in CalledMember.Of(node, enclosing, static _ => AccessDirection.Read).SelectMany(called => called.Arguments).Where(argument => argument.IsByWritableReference))
        {
            Share(argument.Value);
        }

        switch(node)
        {
            case InvocationExpression { Method: null } call when Operands.Unwrapped(call.Receiver) is LocalReferenceExpression { Local: var run }:
                runs[run] = [.. runs.GetValueOrDefault(run, []), call];
                break;

            case LocalReferenceExpression { Local: { IsClauseBound: false } used }:
                uses[used] = uses.GetValueOrDefault(used) + 1;
                break;

            case LocalReferenceExpression { Local: { IsClauseBound: true } local }:
                while(ambient is not null && ambient.Clause?.Identifier != local.Name)
                {
                    ambient = ambient.Outer;
                }

                if(ambient is { Clause: { } clause })
                {
                    clauses[local] = clause;
                }

                break;

            case LocalDeclarationStatement { Local.IsRef: true, Initializer: { } referent }:
                Share(referent);
                break;

            case RefRebindStatement rebind:
                Share(rebind.Source);
                break;

            case LocalDeclarationStatement { Local: { IsRef: false } declared, Initializer: { } initializer }:
                initial[declared] = initializer;

                if(Operands.Unwrapped(initializer) is LambdaExpression lambda)
                {
                    namedBy[lambda] = declared;
                }

                break;

            case WithBlockStatement { Binding: { } bound } block:
                initial[bound] = block.Value;
                break;

            case AssignmentExpression assignment:
                reassigned.UnionWith(Deconstructions.Pairs(assignment).Select(pair => pair.Target).OfType<LocalReferenceExpression>().Select(target => target.Local));
                break;

            case SwapExpression or ReplaceExpression:
                reassigned.UnionWith(Exchanges.Written(node).OfType<LocalReferenceExpression>().Select(target => target.Local));
                renamed.UnionWith(reassigned);
                break;
        }
    }

    private void Share(Expression place)
    {
        var named = Operands.Unwrapped(place);

        if(IsOwnPlace(named))
        {
            _ = sharedPlaces.Add(PlaceOf(named));
        }
        else if(named is LocalReferenceExpression { Local: var local })
        {
            _ = renamed.Add(local);
        }
    }

    private sealed record Ambient(IMistType? Key, Expression? Value, ContextBinding? Clause, Ambient? Outer, Method? Function = null)
    {
        public LambdaExpression? Lambda { get; init; }
    }
}