using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Storage;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Staged.Safety;

internal enum Survival
{
    Kept,
    Respelled,
}

internal sealed record Survivor(Operand Value, Survival How);

internal sealed record WaitSafeProgram(Representation Representation, ImmutableDictionary<Suspend, ImmutableArray<Survivor>> Waits);

/// <summary>
/// A local declared before a wait and used after it is alive across it. One that C# holds as a value or an object
/// reference is kept: the local itself outlives the wait. A place built from kept parts is spelled again from them
/// where it is used, so no C# reference to storage is ever held over a wait. What cannot be kept is refused here.
/// </summary>
internal sealed class WaitSafety(Func<IMistType, Held> holds, Func<MethodKey, bool> waiting)
{
    private readonly Dictionary<Suspend, ImmutableArray<Survivor>> waits = [];

    public static WaitSafeProgram Check(Representation representation)
    {
        var safety = new WaitSafety(Representation.Holds, key => representation.Signatures[key].Async);
        foreach(var member in representation.Analysis.Program.Declarations.SelectMany(type => type.Members))
        {
            safety.Admit(member.Signature.Key, member.Body);
            var entering = member.Body.Self is { } self ? member.Body.Parameters.Append(self) : member.Body.Parameters;
            _ = safety.Survey(member.Body.Block, entering);
        }

        return new WaitSafeProgram(representation, safety.waits.ToImmutableDictionary());
    }

    public void Admit(MethodKey key, LoweredBody body)
    {
        if(!waiting(key))
        {
            return;
        }

        var host = key.Declaration switch
        {
            Constructor => "constructor",
            MemberBody { Origin: Property } => "getter",
            MemberBody { Origin: EnumMember } => "enum initializer",
            MemberBody { Origin: Field } => "field initializer",
            _ => null,
        };
        if(host is not null)
        {
            throw new UnsupportedConstructException($"wait in a {host} ({key.Declaration.Name})");
        }

        if(key.Declaration.Modifiers.IsRef || body.Parameters.Any(parameter => parameter.Passing != ArgumentPassing.Value))
        {
            throw new UnsupportedConstructException($"reference signature on a member that waits ({key.Declaration.Name})");
        }

        if(body.Self is { } self && holds(self.Type) == Held.ByValue && Uses(body.Block).Any(operand => Parts(operand).Contains(self)))
        {
            throw new UnsupportedConstructException($"a struct's own storage used by its member that waits ({key.Declaration.Name})");
        }
    }

    public IReadOnlyDictionary<Suspend, ImmutableArray<Survivor>> Survey(LoweredBlock body, IEnumerable<LoweredLocal> entering)
    {
        foreach(var step in StepWalk.Statements(body))
        {
            if(StepWalk.OperationOf(step) is Call call && waiting(call.Target) && call.Arguments.Any(argument => argument.Passing != ArgumentPassing.Value))
            {
                throw new UnsupportedConstructException($"a place lent to a member that waits ({call.Target.Declaration.Name})");
            }
        }

        Visit(body, [.. entering], []);
        foreach(var function in StepWalk.Functions(body))
        {
            _ = Survey(function.Block, function.Parameters.Concat(function.Captures));
        }

        return waits;
    }

    private void Visit(LoweredBlock block, HashSet<LoweredLocal> outer, IReadOnlyList<Operand> later)
    {
        var scope = new HashSet<LoweredLocal>(outer);
        var steps = block.Statements;
        var following = new IReadOnlyList<Operand>[steps.Count + 1];
        following[steps.Count] = later;
        for(var i = steps.Count - 1; i >= 0; i--)
        {
            following[i] = [.. Uses(steps[i]), .. following[i + 1]];
        }

        for(var i = 0; i < steps.Count; i++)
        {
            var after = following[i + 1];
            switch(steps[i])
            {
                case Suspend wait:
                    waits[wait] = Judge(scope, after);
                    break;

                case Loop loop:
                    Visit(loop.Body, scope, [.. Uses(loop), .. after]);
                    break;

                case OnExit held:
                    Visit(held.During, scope, [.. Uses(held.Cleanup), .. after]);
                    Visit(held.Cleanup, scope, after);
                    break;

                default:
                    foreach(var nested in StepWalk.Blocks(steps[i]))
                    {
                        Visit(nested, scope, after);
                    }

                    break;
            }

            if(StepWalk.Declared(steps[i]) is { } declared)
            {
                _ = scope.Add(declared);
            }
        }
    }

    private static IEnumerable<Operand> Uses(LoweredStatement step)
    {
        foreach(var inner in StepWalk.Statements(step))
        {
            foreach(var operand in StepWalk.Operands(inner))
            {
                yield return operand;
            }

            foreach(var captured in StepWalk.FunctionOf(StepWalk.OperationOf(inner))?.Captures ?? [])
            {
                yield return new LocalValue(inner.Origin, captured);
            }
        }
    }

    private ImmutableArray<Survivor> Judge(HashSet<LoweredLocal> scope, IReadOnlyList<Operand> after)
    {
        var survivors = ImmutableArray.CreateBuilder<Survivor>();
        var seen = new HashSet<LoweredLocal>();
        foreach(var operand in after)
        {
            var local = operand switch
            {
                LocalValue value => value.Local,
                LocalPlace place => place.Local,
                _ => null,
            };
            if(local is not null && scope.Contains(local) && seen.Add(local))
            {
                survivors.Add(new Survivor(operand, Keep(local)));
            }
            else if(operand is Place and not LocalPlace && Parts(operand).All(scope.Contains))
            {
                survivors.Add(new Survivor(operand, Survival.Respelled));
            }
        }

        return survivors.ToImmutable();
    }

    private Survival Keep(LoweredLocal local)
    {
        if(local.Passing != ArgumentPassing.Value || holds(local.Type) == Held.OnStackOnly)
        {
            throw new UnsupportedConstructException($"a stack-only value alive across a wait ({local.Name})");
        }

        return Survival.Kept;
    }

    private static IEnumerable<LoweredLocal> Parts(Operand operand)
    {
        return operand switch
        {
            LocalValue value => [value.Local],
            LocalPlace place => [place.Local],
            MemberPlace member => Parts(member.Holder),
            PayloadPlace payload => Parts(payload.Optional),
            StaticPlace storage => storage.Keys.SelectMany(Parts),
            ElementPlace element => Parts(element.Holder).Concat(Parts(element.Index)),
            ChosenPlace chosen => Parts(chosen.Choice).Concat(chosen.Places.SelectMany(Parts)),
            _ => [],
        };
    }
}