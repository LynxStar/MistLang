using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Holdings = System.Collections.Immutable.ImmutableDictionary<object, Mist.ProgramAnalysis.Flow.Holding>;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// What a chain clause C# keeps as a clause must hold of its own operands. The clause has no statement, so
/// each is captured into a variable the clause declares and the body can see: one lent to the chained
/// constructor ends as the body begins, and a later argument that may throw runs in a host that ends every
/// operand captured before it. Where the chained constructor itself throws, <see cref="ChainGuards"/> has it run
/// the end the clause passes it.
/// <para>
/// The constructor's own owned parameters are the clause's too until it hands them on, so the same hosts end
/// the ones still held, and tell the body through a variable where only some paths handed one on.
/// </para>
/// </summary>
internal static class ChainOperands
{
    public static List<Captured> Of(Constructor constructor)
    {
        if(ChainCalls.Of(constructor) is not { Constructor: { } chained } call)
        {
            return [];
        }

        var lent = LentValues.Of(EmissionFlow.Graphs, call).Where(found => !found.Parameter.Modifier.IsRef).Select(found => found.Value).ToList();
        var taken = HeldOperands.Of(EmissionFlow.Graphs, call).ToList();
        var captured = new List<Captured>();
        var held = ChainLifetimes.Of(EmissionFlow.Graphs, constructor);
        for(var i = 0; i < call.Arguments.Count; i++)
        {
            var operand = Operands.Unwrapped(call.Arguments[i]);
            var leaves = Operands.SelectedPayloads(operand).ToList();
            var lends = leaves.TrueForAll(lent.Contains);
            if((lends || taken.Contains(operand) || (held?.Forwarded(EmissionFlow.Graphs, i) is null && HandsSelection(call, i))) && ParameterAt(chained, call.Arguments.Count, i) is { } parameter
                && !ConstructionLowering.Carries(parameter.Type))
            {
                captured.Add(new Captured(call.Arguments[i], operand, i, lends, BodyEmitter.TemporaryName()));
            }
            else if(!lends && ParameterAt(chained, call.Arguments.Count, i) is { Modifier.IsRef: false } mixed && !ConstructionLowering.Carries(mixed.Type) && HostedArguments.CanHost(operand, constructor))
            {
                captured.AddRange(leaves.Where(lent.Contains)
                    .Select(leaf => new Captured(call.Arguments[i], leaf, i, Lent: true, BodyEmitter.TemporaryName(), BodyEmitter.TemporaryName())));
            }
        }

        return captured;
    }

    /// <summary>
    /// The fresh relevant receivers an argument uses, which end with the constructor's own scope and not as its body begins.
    /// </summary>
    public static List<Captured> Receivers(Expression argument, Constructor constructor)
    {
        var index = constructor.ChainArgumentsList.FindIndex(passed => BodyWalker.DescendantsAndSelf(passed).Contains(argument, ReferenceEqualityComparer.Instance));
        var started = ChainCalls.Of(constructor) is { } call ? BodyWalker.DescendantsAndSelf(call).SelectMany(node => PassedTasks.StartedFor(EmissionFlow.Graphs, node)).ToList() : [];
        var passed = started.Select(task => task.Argument).Where(task => Operands.Selected(argument).Contains(task, ReferenceEqualityComparer.Instance));
        return [.. FreshReceivers.Within(EmissionFlow.Graphs, argument).Concat(passed)
            .Select(receiver => new Captured(argument, receiver, index, Lent: true, BodyEmitter.TemporaryName(), BodyEmitter.TemporaryName())
            {
                IsScoped = true,
                Task = started.Find(task => ReferenceEquals(task.Argument, receiver)).Held,
                MayHandOn = started.Exists(task => ReferenceEquals(task.Argument, receiver) && task.MayHandOn),
            })];
    }

    public static List<Captured> DeclareReceivers(Constructor constructor, CSharpWriter writer)
    {
        var receivers = ChainCalls.Of(constructor) is null ? [] : constructor.ChainArgumentsList.SelectMany(argument => Receivers(argument, constructor)).ToList();
        for(var i = 0; i < receivers.Count; i++)
        {
            writer.WriteLine($"{TypeNameEmitter.EmitInferable(receivers[i].Value.Type)} {receivers[i].Name} = default!;");
            writer.WriteLine($"var {receivers[i].Flag} = false;");
            receivers[i] = receivers[i] with { Construction = LifetimeLowering.DeclareConstruction(receivers[i].Value, writer) };
        }

        return receivers;
    }

    public static void EmitScoped(IReadOnlyList<Captured> receivers, CSharpWriter writer, Action emit)
    {
        if(receivers.Count == 0)
        {
            emit();
            return;
        }

        writer.WriteLine("try");
        using(writer.Block())
        {
            EmitScoped([.. receivers.Skip(1)], writer, emit);
        }

        writer.WriteLine("finally");
        using(writer.Block())
        {
            EmitEnds([receivers[0]], [], writer);
        }
    }

    public static List<Captured> EndedBy(Expression argument, Constructor constructor, List<Captured> captured)
    {
        var index = constructor.ChainArgumentsList.IndexOf(argument);
        if(index < 0 || constructor.ChainedConstructor is not { } chained || !LocalLifetimes.ArgumentMayThrow(EmissionFlow.Graphs, argument)
            || ParameterAt(chained, constructor.ChainArgumentsList.Count, index) is not { Modifier.IsRef: false })
        {
            return [];
        }

        var hosts = HostedArguments.CanHost(argument, constructor);
        return [.. captured.Where(operand => operand.Index < index
            && (hosts || operand is { Flag: null, Value: not (SwitchExpression or CoalesceExpression) }))];
    }

    public static bool MayAbandon(Expression argument, Constructor constructor)
    {
        var index = constructor.ChainArgumentsList.FindIndex(passed => ReferenceEquals(passed, argument));
        return index >= 0 && LocalLifetimes.ArgumentMayThrow(EmissionFlow.Graphs, argument) && HostedArguments.CanHost(argument, constructor) && constructor.ChainedConstructor is { } chained
            && ParameterAt(chained, constructor.ChainArgumentsList.Count, index) is { Modifier.IsRef: false };
    }

    private static bool HandsSelection(NewExpression call, int index)
    {
        return Operands.Unwrapped(call.Arguments[index]) is SwitchExpression or CoalesceExpression && LocalLifetimes.IsTracked(EmissionFlow.Graphs, call.Arguments[index].Type)
            && LocalLifetimes.Hands(EmissionFlow.Graphs, call.Arguments, call.Constructor?.ParametersList, index) && LocalLifetimes.Settled(EmissionFlow.Graphs, call.Arguments, index) != index;
    }

    public static Owing? OwedBy(Expression argument, Expression value, Constructor constructor, ChainLifetimes? lifetimes, Dictionary<Parameter, string> flags)
    {
        var index = constructor.ChainArgumentsList.FindIndex(passed => ReferenceEquals(passed, argument));
        if(index < 0 || constructor.ChainedConstructor is not { } chained
            || ParameterAt(chained, constructor.ChainArgumentsList.Count, index) is not { } taking)
        {
            return null;
        }

        var plan = lifetimes?.At(EmissionFlow.Graphs, index, value);
        var owed = new List<Owed>();
        var hosts = !taking.Modifier.IsRef && HostedArguments.CanHost(value, constructor);
        foreach(var (parameter, release) in Released(constructor, plan, LocalLifetimes.ArgumentMayThrow(EmissionFlow.Graphs, argument)))
        {
            if(ConstructionLowering.Carries(parameter.Type) ? !hosts || release is LifetimeRelease.Guarded || ReadsConstruction(argument)
                : !hosts && release is not LifetimeRelease.Guarded)
            {
                continue;
            }

            var declares = release is LifetimeRelease.Guarded && flags.TryAdd(parameter, BodyEmitter.TemporaryName());
            owed.Add(Owe(constructor, parameter, release is LifetimeRelease.Guarded ? flags[parameter] : null, declares));
        }

        return owed.Count == 0 ? null : new Owing(owed.Exists(held => LocalLifetimes.IsTracked(EmissionFlow.Graphs, held.Parameter.Type)) ? plan : null, owed, hosts)
        {
            Location = taking.Modifier.IsRef ? new Located(taking, index) : null,
        };
    }

    public static IEnumerable<(Parameter Parameter, LifetimeRelease Release)> Released(Constructor constructor, LifetimePlan? plan, bool mayThrow)
    {
        return DropInsertion.ReleasedAheadOf(constructor, plan ?? LifetimePlan.Empty)
            .Where(owed => !TaskResult.Awaits(owed.Parameter.Type)
                && (mayThrow || LocalLifetimes.IsTracked(EmissionFlow.Graphs, owed.Parameter.Type)));
    }

    public static string? EndsAtCall(Constructor constructor, IReadOnlyList<Captured> captured, Holdings? held, Dictionary<Parameter, string> flags)
    {
        return Ends(constructor, captured, OwedAtCall(constructor, held, flags));
    }

    public static string? EndsAtEntry(Constructor constructor)
    {
        return Ends(constructor, [], OwedAtEntry(constructor));
    }

    private static string? Ends(Constructor constructor, IReadOnlyList<Captured> captured, IEnumerable<Owed> owed)
    {
        var located = new List<string>();
        var ends = Endings([.. captured.Where(operand => operand.Lent)], [.. owed], located, ChainGuards.FrameHeld(constructor))
            .Select(end => end.Flag is null ? end.Release : $"if ({end.Flag}) {{ {end.Release} }}").ToList();
        var guarded = ChainGuards.Guards(constructor);
        if(ends.Count == 0)
        {
            return guarded ? ChainGuards.Ends : null;
        }

        if(guarded)
        {
            ends.Add($"{ChainGuards.Ends}.End();");
        }

        var passed = $"new {ChainGuards.Type}(() => {{ {string.Join(" ", ends)} }}{ChainGuards.Carried(constructor)})";
        return located.Count == 0 ? passed : $"({string.Join(" & ", located)} ? {passed} : default)";
    }

    /// <summary>
    /// No lambda captures a ref struct, so the end finds it by its address, which is good only while the frame that holds
    /// it is running the clause. The method <see cref="ChainGuards.EmitFactory"/> writes runs an end after that frame has gone,
    /// so there the end passes over the ref struct.
    /// </summary>
    private static string EndByLocation(string name, IMistType type, List<string> located, string? frameHeld)
    {
        var address = BodyEmitter.TemporaryName();
        var value = BodyEmitter.TemporaryName();
        located.Add($"{ChainGuards.Type}.Locate(in {name}, out var {address})");
        var ended = $"{TypeNames.Of("MistOwnership")}.Ended({ChainGuards.Type}.At<{TypeNameEmitter.Emit(type)}>({address}), {value} => {{ {DropInsertion.EndChain(value, type, blocking: false)} }});";
        return frameHeld is null ? ended : $"if ({frameHeld}) {{ {ended} }}";
    }

    public static IEnumerable<Owed> OwedAtCall(Constructor constructor, Holdings? held, Dictionary<Parameter, string> flags)
    {
        return constructor.ParametersList.Where(parameter => LocalLifetimes.IsTracked(EmissionFlow.Graphs, parameter.Type)
                && LifetimeOwners.Owns(EmissionFlow.Graphs, parameter.Type, parameter.Modifier.IsRef, parameter.Modifier.Ownership))
            .Select(parameter => (Parameter: parameter, Holding: held?.GetValueOrDefault(parameter, Holding.Owned) ?? Holding.Owned))
            .Where(owned => owned.Holding is Holding.Owned || (owned.Holding is not Holding.Unowned && flags.ContainsKey(owned.Parameter)))
            .Select(owned => Owe(constructor, owned.Parameter, owned.Holding is Holding.Owned ? null : flags[owned.Parameter]))
            .Concat(Released(constructor, null, mayThrow: true).Select(released => Owe(constructor, released.Parameter)));
    }

    public static IEnumerable<Owed> OwedAtEntry(Constructor constructor)
    {
        var moved = DropInsertion.ReleasedParameters(constructor, body: null, LifetimePlan.Empty).Select(released => released.Parameter)
            .Where(parameter => OwnedTypes.DisciplineOf(parameter.Type) is SubstructuralDiscipline.Linear && !TaskResult.Awaits(parameter.Type));
        return OwedAtCall(constructor, held: null, []).Concat(moved.Select(parameter => Owe(constructor, parameter)))
            .DistinctBy(owed => owed.Parameter).OrderBy(owed => constructor.ParametersList.IndexOf(owed.Parameter));
    }

    public static Owed Owe(Constructor constructor, Parameter parameter, string? flag = null, bool declares = false)
    {
        var state = ConstructionLowering.CarriesArgument(parameter.Type) && ConstructionLowering.TracksConstructor(constructor)
            ? $"{ConstructionLowering.CallParameter}.HasArgument({constructor.ParametersList.IndexOf(parameter)})" : null;
        return new Owed(parameter, flag, declares) { Construction = state };
    }

    private static bool ReadsConstruction(Expression argument)
    {
        return BodyWalker.DescendantsAndSelf(argument).OfType<Expression>().Any(node => ConstructionLowering.Carries(node.Type));
    }

    public static void EmitAbandoned(IReadOnlyList<Captured> captured, IReadOnlyList<Owed> owed, CSharpWriter writer, Action emit, bool guarded = false)
    {
        if(captured.Count == 0 && owed.Count == 0 && !guarded)
        {
            emit();
            return;
        }

        writer.WriteLine("try");
        using(writer.Block())
        {
            emit();
        }

        writer.WriteLine("catch");
        using(writer.Block())
        {
            EmitEnds(captured, owed, writer);
            if(guarded)
            {
                writer.WriteLine($"{ChainGuards.Ends}.End();");
            }

            writer.WriteLine("throw;");
        }
    }

    public static string Capturing(Captured operand, string value)
    {
        LifetimeLowering.RequireRuntime();
        var type = operand.Value is SwitchExpression or CoalesceExpression ? $"<{TypeNameEmitter.Emit(operand.Value.Type)}>" : "";
        return $"{TypeNames.Of("MistOwnership")}.Present{type}({(operand.MayHandOn ? $"{TaskCombinators.Member("Passed")}({value})" : value)}, out var {operand.Name})";
    }

    public static void EmitEnds(IReadOnlyList<Captured> captured, IReadOnlyList<Owed> owed, CSharpWriter writer)
    {
        foreach(var (flag, release) in Endings(captured, owed))
        {
            if(flag is null)
            {
                writer.WriteLine(release);
                continue;
            }

            writer.WriteLine($"if ({flag})");
            using(writer.Block())
            {
                writer.WriteLine(release);
            }
        }
    }

    private static IEnumerable<(string? Flag, string Release)> Endings(IReadOnlyList<Captured> captured, IReadOnlyList<Owed> owed, List<string>? located = null, string? frameHeld = null)
    {
        return captured.Reverse().Select(operand => (operand.Flag, operand.Task is HeldTask.Nothing ? end(operand.Name, operand.Value.Type, operand.Construction)
                : TaskReleases.Held(operand.Name, operand.Value.Type, operand.Task, blocking: true, EndedValues.OwesResult(EmissionFlow.Graphs, operand.Value), mayHandOn: operand.MayHandOn)))
            .Concat(owed.Reverse().Select(held => (held.Flag, end(IdentifierSpelling.Of(held.Parameter.Name), held.Parameter.Type, held.Construction))));

        string end(string name, IMistType type, string? state)
        {
            return located is not null && RefStructs.Is(type) ? EndByLocation(name, type, located, frameHeld)
                : state is null ? DropInsertion.EndChain(name, type, blocking: false)
                : $"if ({state}) {{ {DropInsertion.EndChain(name, type, blocking: false, state)} }}";
        }
    }

    internal static Parameter? ParameterAt(Constructor chained, int count, int index)
    {
        var slot = ValuePack.SlotOf(chained.ParametersList, count, index);
        return slot < chained.ParametersList.Count ? chained.ParametersList[slot] : null;
    }

    internal sealed record Owed(Parameter Parameter, string? Flag, bool Declares)
    {
        public string? Construction { get; init; }
    }

    internal sealed record Owing(LifetimePlan? Plan, IReadOnlyList<Owed> Parameters, bool Hosts)
    {
        public Located? Location { get; init; }
    }

    internal sealed record Located(Parameter Parameter, int Index);

    internal sealed record Captured(Expression Argument, Expression Value, int Index, bool Lent, string Name, string? Flag = null)
    {
        public bool IsScoped { get; init; }

        public HeldTask Task { get; init; }

        public bool MayHandOn { get; init; }

        public string? Construction { get; init; }
    }
}