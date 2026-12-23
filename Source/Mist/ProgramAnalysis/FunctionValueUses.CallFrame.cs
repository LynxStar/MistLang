using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;

using Sources = System.Collections.Immutable.ImmutableHashSet<Mist.ProgramAnalysis.FunctionValueUses.Callable>;

namespace Mist.ProgramAnalysis;

internal sealed partial class FunctionValueUses
{
    internal sealed record Activation(Body Body, object Site, Activation? Parent, TypeSubstitution Closing)
    {
        private readonly int hash = HashCode.Combine(Body, Site, Parent, Closing);

        public override int GetHashCode()
        {
            return hash;
        }

        public Activation? Find(Body? body)
        {
            for(var frame = this; frame is not null && body is not null; frame = frame.Parent)
            {
                if(ReferenceEquals(frame.Body, body))
                {
                    return frame;
                }
            }

            return null;
        }

        public bool Contains(Activation activation)
        {
            for(var frame = this; frame is not null; frame = frame.Parent)
            {
                if(frame == activation)
                {
                    return true;
                }
            }

            return false;
        }

        public object Location(LocalVariable local)
        {
            for(var frame = this; frame is not null; frame = frame.Parent)
            {
                if(frame.Body.Locals.Contains(local))
                {
                    return new Storage(frame, local);
                }
            }

            return local;
        }
    }

    private sealed record Storage(Activation Activation, LocalVariable Local);

    internal sealed record Callable(Expression? Expression, Activation? Capture, TypeSubstitution Closing, Projection? Path = null);

    private sealed class CallFrame(Activation activation, State caller, Expression? site)
    {
        public State Enter()
        {
            // Re-entry at the same call site can share an abstract slot with a live or captured activation.
            var shared = caller.Active.Contains(activation) || RetainedBy(caller);
            var entry = WithoutTemporaries(caller) with
            {
                Frame = activation,
                Active = caller.Active.Add(activation),
                Shared = shared ? caller.Shared.Add(activation) : caller.Shared.Remove(activation),
                // An escaped body runs without the others: nested replays would solve every ordering of the escaped closures.
                Escaped = site is null ? [] : caller.Escaped,
                Returned = Unknown,
            };

            if(!shared)
            {
                entry = ForgetLocals(entry);
            }

            for(var index = 0; index < activation.Body.Parameters.Count; index++)
            {
                if(activation.Body.Parameters[index] is not { } parameter)
                {
                    continue;
                }

                var argument = site switch
                {
                    InvocationExpression call => call.Arguments.ElementAtOrDefault(index),
                    IndexExpression read when index == 0 => read.Index,
                    _ => null,
                };
                var parameterSlot = activation.Location(parameter);
                if(IsRef(parameter))
                {
                    var targets = Locations(caller, argument) ?? [parameter];
                    if(shared)
                    {
                        targets = targets.Union(entry.Aliases.GetValueOrDefault(parameterSlot, []));
                    }

                    entry = entry with { Aliases = entry.Aliases.SetItem(parameterSlot, targets) };
                }
                else
                {
                    entry = Store(entry, parameter, ValueOf(caller, argument));
                }
            }

            return entry;
        }

        public State Leave(State exit)
        {
            var result = exit with
            {
                Values = exit.Values.SetItems(caller.Values.Where(pair => pair.Key is Expression)),
                Frame = caller.Frame,
                Active = caller.Active,
                Escaped = caller.Escaped.Union(exit.Escaped),
                Returned = caller.Returned,
            };
            return caller.Active.Contains(activation) || RetainedBy(result) || Captures(exit.Returned) ? result : ForgetLocals(result);
        }

        private State ForgetLocals(State state)
        {
            return state with
            {
                Values = state.Values.RemoveRange(state.Values.Keys.Where(Owns)),
                Aliases = state.Aliases.RemoveRange(state.Aliases.Keys.Where(Owns)),
                Shared = state.Shared.Remove(activation),
            };
        }

        private bool Owns(object key)
        {
            return RootSlot(key) is Storage storage && storage.Activation == activation;
        }

        private bool RetainedBy(State state)
        {
            return state.Values.Any(pair => !Owns(pair.Key) && Captures(pair.Value))
                || state.Aliases.Any(pair => !Owns(pair.Key) && pair.Value.Any(Owns))
                || state.Escaped.Any(item => item.Capture?.Contains(activation) == true);
        }

        private bool Captures(Sources values)
        {
            return values.Any(value => value.Capture?.Contains(activation) == true);
        }
    }
}