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

    public bool HasContext { get; private set; }

    public bool IsOrdered => movesOf is not null;

    /// <summary>
    /// <paramref name="called"/> with what each of its clauses takes from the <c>with</c> blocks written around
    /// <paramref name="node"/>, or from this member's own clause, which its caller fills in turn.
    /// </summary>
    public CalledMember InContext(CalledMember called, object node)
    {
        return called.Member is Method { ContextBindingsList: { Count: > 0 } taken } && ambientAt.TryGetValue(node, out var innermost)
            ? called with { Context = [.. Taken(called, taken, innermost)] }
            : called;
    }

    public ImmutableHashSet<Held> HeldBy(HandedContext given)
    {
        return given.Value is { } value ? Of(value) : given.Own is { } own ? changeability.Narrowed([new Held(own)], own.ContextType) : Held.Nothing;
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

        while(named is LocalReferenceExpression { Local: var local } && !reassigned.Contains(local) && initial.TryGetValue(local, out var given) && followed.Add(local))
        {
            named = Operands.Unwrapped(given);
        }

        return named;
    }

    private static IEnumerable<HandedContext> Taken(CalledMember called, IReadOnlyList<ContextBinding> taken, Ambient innermost)
    {
        foreach(var clause in taken)
        {
            var key = called.Closing.Apply(clause.ContextType, interner: null);
            Ambient? ambient = innermost;

            while(ambient is not null && !ContextKeys.Same(ambient.Key, key))
            {
                ambient = ambient.Outer;
            }

            if(ambient is not null)
            {
                yield return new HandedContext(clause, ambient.Value, ambient.Clause);
            }
        }
    }

    private static Ambient? Clauses(Method method, Ambient? outer)
    {
        return method.ContextBindingsList.Aggregate(outer, (ambient, clause) => new Ambient(clause.ContextType, null, clause, ambient));
    }

    private void RelateContext(object node, Ambient? ambient)
    {
        HasContext |= ambient is not null || node is WithBlockStatement;

        if(!IsOrdered)
        {
            return;
        }

        if(ambient is not null && node is InvocationExpression or NewExpression or FunctionReferenceExpression)
        {
            ambientAt[node] = ambient!;
        }

        switch(node)
        {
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

            case LocalDeclarationStatement { Local: { IsRef: false } declared, Initializer: { } initializer }:
                initial[declared] = initializer;
                break;

            case WithBlockStatement { Binding: { } bound } block:
                initial[bound] = block.Value;
                break;

            case AssignmentExpression assignment:
                reassigned.UnionWith(Deconstructions.Pairs(assignment).Select(pair => pair.Target).OfType<LocalReferenceExpression>().Select(target => target.Local));
                break;

            case SwapExpression or ReplaceExpression:
                reassigned.UnionWith(Exchanges.Written(node).OfType<LocalReferenceExpression>().Select(target => target.Local));
                break;
        }
    }

    private sealed record Ambient(IMistType Key, Expression? Value, ContextBinding? Clause, Ambient? Outer);
}