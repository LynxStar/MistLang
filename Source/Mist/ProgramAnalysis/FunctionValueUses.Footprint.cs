using System.Collections.Immutable;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal sealed partial class FunctionValueUses
{
    private readonly Dictionary<(object Code, TypeSubstitution Closing), Footprint> footprints = [];

    /// <summary>
    /// Drops the slots nothing the call runs can name, so one solved context serves every caller state that differs only there.
    /// The activations a dropped slot retains stay live through <see cref="State.Active"/>, which re-entry tests.
    /// </summary>
    private State Project(State entry)
    {
        var footprint = new Footprint();
        footprint.Add(FootprintOf(entry.Frame.Body, entry.Frame.Closing));
        Include(footprint, entry.Escaped);

        var values = entry.Values;
        var aliases = entry.Aliases;
        int named;
        do
        {
            if(footprint.IsOpen)
            {
                return entry;
            }

            named = footprint.Locals.Count;
            foreach(var (slot, callables) in values)
            {
                if(footprint.Locals.Contains(LocalOf(slot)))
                {
                    values = values.Remove(slot);
                    Include(footprint, callables);
                }
            }

            foreach(var (slot, targets) in aliases)
            {
                if(footprint.Locals.Contains(LocalOf(slot)))
                {
                    aliases = aliases.Remove(slot);
                    footprint.Locals.UnionWith(targets.Select(LocalOf));
                }
            }
        }
        while(footprint.Locals.Count != named || footprint.IsOpen);

        if(values.IsEmpty && aliases.IsEmpty)
        {
            return entry;
        }

        var captures = values.Values.SelectMany(callables => callables).Select(callable => callable.Capture)
            .Concat(aliases.Values.SelectMany(targets => targets).Select(target => (RootSlot(target) as Storage)?.Activation));
        return entry with
        {
            Values = entry.Values.RemoveRange(values.Keys),
            Aliases = entry.Aliases.RemoveRange(aliases.Keys),
            Active = entry.Active.Union(captures.SelectMany(Chain)),
        };
    }

    private static State Restore(State exit, State entry, State projected)
    {
        return ReferenceEquals(entry, projected) ? exit : exit with
        {
            Values = exit.Values.SetItems(entry.Values.Where(pair => !projected.Values.ContainsKey(pair.Key))),
            Aliases = exit.Aliases.SetItems(entry.Aliases.Where(pair => !projected.Aliases.ContainsKey(pair.Key))),
        };
    }

    private static IEnumerable<Activation> Chain(Activation? activation)
    {
        for(var frame = activation; frame is not null; frame = frame.Parent)
        {
            yield return frame;
        }
    }

    private static LocalVariable LocalOf(object slot)
    {
        return RootSlot(slot) is Storage storage ? storage.Local : (LocalVariable)RootSlot(slot);
    }

    private void Include(Footprint footprint, IEnumerable<Callable> callables)
    {
        foreach(var callable in callables)
        {
            if(callable.Expression is FunctionReferenceExpression || (callable.Expression is { } closure && closures.ContainsKey(closure)))
            {
                footprint.Add(FootprintOf(callable.Expression, callable.Closing));
            }
        }
    }

    private Footprint FootprintOf(object code, TypeSubstitution closing)
    {
        if(!footprints.TryGetValue((code, closing), out var footprint))
        {
            footprints.Add((code, closing), footprint = new Footprint());
            if(code is FunctionReferenceExpression reference)
            {
                Trace(footprint, reference, reference.Method, closing, call: null);
            }
            else
            {
                Trace(footprint, code as Body ?? closures[(Expression)code], closing);
            }
        }

        return footprint;
    }

    private void Trace(Footprint footprint, Body body, TypeSubstitution closing)
    {
        if(!footprint.Bodies.Add((body, closing)))
        {
            return;
        }

        Declare(footprint, body);
        foreach(var node in BodyWalker.DescendantsAndSelf(body.Root))
        {
            switch(node)
            {
                case LocalReferenceExpression read:
                    _ = footprint.Locals.Add(read.Local);
                    break;
                case RefRebindStatement { Local: { } rebound }:
                    _ = footprint.Locals.Add(rebound);
                    break;
                case InvocationExpression { Method: { } method } call:
                    Trace(footprint, call, method, closing, call);
                    break;
                case FunctionReferenceExpression reference:
                    Trace(footprint, reference, reference.Method, closing, call: null);
                    break;
                case Expression read when CallableGetter.Of(read) is not null:
                    footprint.IsOpen |= gettersOf(read, closing).Any();
                    break;
            }
        }
    }

    private void Declare(Footprint footprint, Body body)
    {
        footprint.Locals.UnionWith(body.Locals);
        foreach(var (introducer, _) in body.Graph.Nested)
        {
            Declare(footprint, introducer is LocalFunctionStatement function ? localFunctions[function.Function] : closures[(Expression)introducer]);
        }
    }

    private void Trace(Footprint footprint, Expression site, Method method, TypeSubstitution closing, InvocationExpression? call)
    {
        foreach(var target in targetsOf(site, method, closing))
        {
            var declaration = target.Method.SourceDeclaration ?? target.Method;
            if(localFunctions.TryGetValue(declaration, out var local))
            {
                Trace(footprint, local, target.Closing);
            }
            else
            {
                footprint.IsOpen |= MayRun(declaration, call, target.AbstractDispatch);
            }
        }
    }

    /// <summary>Holds wherever <see cref="CallableBody"/> can answer a body, whatever values the state gives the arguments.</summary>
    private bool MayRun(Method method, InvocationExpression? call, bool abstractDispatch)
    {
        if(method is not { Body: not null, Modifiers.IsAsync: false } || (!abstractDispatch && !IsPrivateBody(method) && !HasFixedTarget(method)))
        {
            return false;
        }

        if(bodiesWithCallableUses.Contains(method) || HasRefParameters(method))
        {
            return true;
        }

        return call is null
            ? abstractDispatch || IsPrivateBody(method) || CallableGetter.CanCarry(method.ReturnType) || method.ParametersList.Any(parameter => MayHold(parameter.Type))
            : CallableGetter.CanCarry(call.Type) || call.Arguments.SelectMany(Operands.Selected).Any(argument => MayHold(argument.Type));
    }

    private static bool MayHold(IMistType type)
    {
        return ((type as ConstructedType)?.Definition ?? type) is not (StructType or EnumType or ClassType { Name: "String", NamespaceName: "Standard" or "System" });
    }

    private sealed class Footprint
    {
        public HashSet<LocalVariable> Locals { get; } = new(ReferenceEqualityComparer.Instance);
        public HashSet<(Body Body, TypeSubstitution Closing)> Bodies { get; } = [];
        public bool IsOpen { get; set; }

        public void Add(Footprint other)
        {
            IsOpen |= other.IsOpen;
            Locals.UnionWith(other.Locals);
        }
    }
}