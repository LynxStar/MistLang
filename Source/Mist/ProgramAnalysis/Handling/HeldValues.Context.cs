using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Handling;

internal sealed partial class HeldValues
{
    private readonly Dictionary<object, Holdings> entering = new(ReferenceEqualityComparer.Instance);
    private readonly List<object> enteredThisRound = [];
    private readonly Dictionary<object, Ambient> ambientAt = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, ContextBinding> clauses = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, Expression> initial = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalVariable> reassigned = new(ReferenceEqualityComparer.Instance);

    private readonly HashSet<string> sharedPlaces = new(StringComparer.Ordinal);

    public bool HasContext { get; private set; }

    public bool IsOrdered => effectsOf is not null;

    /// <summary>
    /// <paramref name="called"/> with what it takes from context, for its own clauses and for what it calls in turn: from the
    /// <c>with</c> blocks written around <paramref name="node"/>, else from this member's own clause or whatever is ambient
    /// where this member runs, which its caller fills in. A function takes what is ambient where it runs, and nothing where no
    /// run of it is known.
    /// </summary>
    public CalledMember InContext(CalledMember called, object node)
    {
        return InContext(Evaluation.Root, called, node);
    }

    private CalledMember InContext(Evaluation scope, CalledMember called, object node)
    {
        return InContext(called, key => node is FunctionReferenceExpression
            ? RunsAt(scope, node).SelectMany(run => Offering(scope, run, key))
            : Offering(scope, ambientAt.GetValueOrDefault(node), scope.Here, key));
    }

    private CalledMember InContext(CalledMember called, Func<IMistType, IEnumerable<Ambient?>> offering)
    {
        return IsOrdered && signatureOf(called) is { Ambient: { Count: > 0 } taken }
            ? called with { Context = [.. Taken(called, taken.Where(source => TakesFromCaller(called, source)), offering)] }
            : called;
    }

    public ImmutableHashSet<Held> HeldBy(HandedContext given)
    {
        return ContextValue(Evaluation.Root, given);
    }

    private ImmutableHashSet<Held> ContextValue(Evaluation scope, HandedContext given)
    {
        return given.Sure ?? (given.Value is { } value ? given.IsOfRun ? Apart(scope, value) : Of(scope, value) : given.Own is { } own ? changeability.Narrowed([new Held(own)], given.Key) : Held.Nothing);
    }

    public ImmutableHashSet<Held> InstanceAt(object? call, InstancePart part)
    {
        return call is null || !entering.TryGetValue(call, out var state) ? Held.Nothing
            : part.Place is not WholeInstance ? HeldBy(state, part)
            : state.Slots.Keys.OfType<InstancePart>().Where(slot => !IsBeside(slot)).Aggregate(Held.Nothing, (held, slot) => held.Union(HeldBy(state, slot)));
    }

    private void Enter(Evaluation scope, object call, Holdings state)
    {
        if(scope.IsRunningOthers || IsAwaited(state))
        {
            return;
        }

        state = scope.IsSure ? OnlySure(state) : state;
        entering[call] = entering.TryGetValue(call, out var before) ? Join(before, state) : state;
        enteredThisRound.Add(call);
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

            held = held.Union(Union(Evaluation.Root, creation.Initializer.Where(entry => entry.MemberName == place).Select(entry => entry.Value)));

            foreach(var placed in stored.Where(placed => placed.Place is WholeInstance || placed.Place == place))
            {
                if(placed.Held.Source is InstancePart from)
                {
                    pending.Push(from.Place);
                }
                else
                {
                    held = held.Union(Mapped(Evaluation.Root, built!, placed.Held.Source, placed.Held.OnlyIf));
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

    private static IEnumerable<HandedContext> Taken(CalledMember called, IEnumerable<object> taken, Func<IMistType, IEnumerable<Ambient?>> offering)
    {
        foreach(var source in taken)
        {
            var key = called.Closing.Apply(source is ContextBinding clause ? clause.ContextType : ((AmbientValue)source).Key, interner: null);

            foreach(var ambient in offering(key))
            {
                if(ambient is { Key: not null })
                {
                    yield return new HandedContext(source, key, ambient.Value, ambient.Clause) { IsOfRun = ambient.Run is not null, Sure = ambient.Value is { } value ? ambient.Run?.Sure?.GetValueOrDefault(value) : null };
                }
                else if(!ContextKeys.IsOpen(key))
                {
                    yield return new HandedContext(source, key, null, new AmbientValue(key, ambient?.Function));
                }
            }
        }
    }

    private IEnumerable<Ambient?> Offering(Evaluation scope, RunAt run, IMistType key)
    {
        return run.Under.Any(hidden => ContextKeys.Same(hidden, key)) ? []
            : Offering(scope, run.At, run.Within, key, run.Sure is not null).Select(ambient => ambient is { Value: not null, Run: null } ? ambient with { Run = run } : ambient);
    }

    private IEnumerable<Ambient?> Offering(Evaluation scope, Ambient? ambient, RunAt? within, IMistType key, bool isSettled = false)
    {
        while(ambient is not null && !(ambient.Key is { } offered && ContextKeys.Same(offered, key) && (within is null || ambient.Clause is null)))
        {
            if(ambient.IsBoundary)
            {
                return within is not null ? Offering(scope, within, key)
                    : isSettled ? []
                    : ambient.Lambda is { } lambda ? RunsAt(scope, lambda).SelectMany(run => Offering(scope, run, key))
                    : [ambient];
            }

            ambient = ambient.Outer;
        }

        return isSettled && ambient is { Clause: { } clause } && !IsOwn(clause) ? [] : [ambient];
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
            case InvocationExpression call:
                followed.UnionWith(Operands.Selected(call.Receiver));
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

            case LocalDeclarationStatement or RefRebindStatement when SourceBinding.Exposure(node) is { } referent:
                Share(referent);
                break;

            case LocalDeclarationStatement { Local: { IsRef: false } declared, Initializer: { } initializer }:
                initial[declared] = initializer;
                followed.UnionWith(Operands.Selected(initializer));
                break;

            case WithBlockStatement { Binding: { } bound } block:
                initial[bound] = block.Value;
                break;

            case AssignmentExpression assignment:
                foreach(var (target, value) in Deconstructions.Pairs(assignment))
                {
                    if(target is LocalReferenceExpression { Local: var written })
                    {
                        _ = reassigned.Add(written);
                        followed.UnionWith(written.IsRef ? [] : Operands.Selected(value));
                    }
                }

                break;

            case SwapExpression or ReplaceExpression:
                reassigned.UnionWith(SourceWrite.Exchanged(node).OfType<LocalReferenceExpression>().Select(target => target.Local));
                renamed.UnionWith(reassigned);
                break;
        }
    }

    private void Share(Expression place)
    {
        var named = Operands.Unwrapped(place);
        shared.UnionWith(BodyWalker.DescendantsAndSelf(place).OfType<LocalReferenceExpression>().Select(reference => Named(reference.Local)));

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

        public RunAt? Run { get; init; }

        public bool IsBoundary => Lambda is not null || Function is not null;
    }

    /// <summary>
    /// One run of a function: in the blocks around <see cref="At"/>, itself in the run <see cref="Within"/> of the function
    /// around that place, and in what the member it was handed to offers around the run, <see cref="Under"/>. One that offers
    /// nothing, or nothing a nearer run does not, is left out, so calls between functions do not make a run for every path.
    /// </summary>
    private sealed record RunAt(Ambient? At, IReadOnlyList<IMistType> Under, RunAt? Within)
    {
        public IReadOnlyDictionary<Expression, ImmutableHashSet<Held>>? Sure { get; init; }

        public static RunAt In(Ambient? at, IReadOnlyList<IMistType> under, RunAt? within)
        {
            return new RunAt(at, under, within).Without([]);
        }

        public bool Equals(RunAt? other)
        {
            return other is not null && ReferenceEquals(At, other.At) && Equals(Within, other.Within) && Under.Count == other.Under.Count && HasSame(other.Sure)
                && Under.Zip(other.Under).All(pair => ContextKeys.Same(pair.First, pair.Second));
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(At is null ? 0 : RuntimeHelpers.GetHashCode(At), Under.Count, Within);
        }

        public IEnumerable<IMistType> Offered()
        {
            return Within is null ? OfferedAt() : OfferedAt().Concat(Within.Offered());
        }

        private bool HasSame(IReadOnlyDictionary<Expression, ImmutableHashSet<Held>>? other)
        {
            return ReferenceEquals(Sure, other) || (Sure is not null && other is not null && Sure.All(entry => other.TryGetValue(entry.Key, out var held) && held.SetEquals(entry.Value)));
        }

        private IEnumerable<IMistType> OfferedAt()
        {
            foreach(var hidden in Under)
            {
                yield return hidden;
            }

            for(var ambient = At; ambient is { IsBoundary: false }; ambient = ambient.Outer)
            {
                if(ambient is { Clause: null, Key: { } key })
                {
                    yield return key;
                }
            }
        }

        private RunAt Without(IReadOnlyList<IMistType> nearer)
        {
            if(Within is null)
            {
                return this;
            }

            var own = OfferedAt().Where(key => !nearer.Any(hiding => ContextKeys.Same(hiding, key))).ToList();

            return own.Count == 0 ? Within.Without(nearer) : this with { Within = Within.Without([.. nearer, .. own]) };
        }
    }
}