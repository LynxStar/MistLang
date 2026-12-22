using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// What a chain clause C# keeps as a clause must hold of its own operands. The clause has no statement, so
/// each is captured into a variable the clause declares and the body can see: one lent to the chained
/// constructor ends as the body begins, and a later argument that may throw runs in a host that ends every
/// operand captured before it. Nothing in C# runs between the clause and the body when the chained constructor
/// itself throws, so on that path a lent operand is left unended.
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

        var lent = LentValues.Of(call).Where(found => !found.Parameter.Modifier.IsRef).Select(found => found.Value).ToList();
        var taken = HeldOperands.Of(call).ToList();
        var captured = new List<Captured>();
        for(var i = 0; i < call.Arguments.Count; i++)
        {
            var operand = Operands.Unwrapped(call.Arguments[i]);
            var lends = lent.Contains(operand);
            if((lends || taken.Contains(operand) || HandsSelection(call, i)) && ParameterAt(chained, call.Arguments.Count, i) is { } parameter
                && !ConstructionLowering.Carries(parameter.Type))
            {
                captured.Add(new Captured(call.Arguments[i], operand, i, lends, BodyEmitter.TemporaryName()));
            }
        }

        return captured;
    }

    public static List<Captured> EndedBy(Expression argument, Constructor constructor, List<Captured> captured)
    {
        var index = constructor.ChainArgumentsList.IndexOf(argument);
        return index < 0 || constructor.ChainedConstructor is not { } chained || !LocalLifetimes.ArgumentMayThrow(argument)
            || ParameterAt(chained, constructor.ChainArgumentsList.Count, index) is not { Modifier.IsRef: false }
            ? []
            : [.. captured.Where(operand => operand.Index < index)];
    }

    private static bool HandsSelection(NewExpression call, int index)
    {
        return Operands.Unwrapped(call.Arguments[index]) is SwitchExpression or CoalesceExpression && LocalLifetimes.IsTracked(call.Arguments[index].Type)
            && LocalLifetimes.Hands(call.Arguments, call.Constructor?.ParametersList, index) && LocalLifetimes.Settled(call.Arguments, index) != index;
    }

    /// <summary>
    /// What the constructor's own parameters ask of the host of one argument, or null where the argument neither
    /// throws while the clause holds one nor hands one on along some paths only.
    /// </summary>
    public static Owing? OwedBy(Expression argument, Expression value, Constructor constructor, ChainLifetimes? lifetimes, Dictionary<Parameter, string> flags)
    {
        var index = constructor.ChainArgumentsList.FindIndex(passed => ReferenceEquals(passed, argument));
        if(index < 0 || constructor.ChainedConstructor is not { } chained || RefStructs.Is(value.Type) || BodyEmitter.ReadsHiddenValues(value)
            || ParameterAt(chained, constructor.ChainArgumentsList.Count, index) is not { Modifier.IsRef: false })
        {
            return null;
        }

        var plan = lifetimes?.At(index, value);
        var owed = new List<Owed>();
        foreach(var (parameter, release) in Released(constructor, plan, LocalLifetimes.ArgumentMayThrow(argument)))
        {
            var declares = release is LifetimeRelease.Guarded && flags.TryAdd(parameter, BodyEmitter.TemporaryName());
            owed.Add(new Owed(parameter, release is LifetimeRelease.Guarded ? flags[parameter] : null, declares));
        }

        return owed.Count == 0 ? null : new Owing(owed.Exists(held => LocalLifetimes.IsTracked(held.Parameter.Type)) ? plan : null, owed);
    }

    public static IEnumerable<(Parameter Parameter, LifetimeRelease Release)> Released(Constructor constructor, LifetimePlan? plan, bool mayThrow)
    {
        return DropInsertion.ReleasedParameters(constructor, constructor.Body, plan ?? LifetimePlan.Empty)
            .Where(owed => !ConstructionLowering.Carries(owed.Parameter.Type) && !TaskResult.Awaits(owed.Parameter.Type)
                && (mayThrow || LocalLifetimes.IsTracked(owed.Parameter.Type)));
    }

    public static void EmitAbandoned(IReadOnlyList<Captured> captured, IReadOnlyList<Owed> owed, CSharpWriter writer, Action emit)
    {
        if(captured.Count == 0 && owed.Count == 0)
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
            EmitEnds(captured, writer);
            foreach(var held in owed.Reverse())
            {
                var release = DropInsertion.EndChain(IdentifierSpelling.Of(held.Parameter.Name), held.Parameter.Type, blocking: false);
                if(held.Flag is null)
                {
                    writer.WriteLine(release);
                    continue;
                }

                writer.WriteLine($"if ({held.Flag})");
                using(writer.Block())
                {
                    writer.WriteLine(release);
                }
            }

            writer.WriteLine("throw;");
        }
    }

    public static string Capturing(Captured operand, string value)
    {
        LifetimeLowering.RequireRuntime();
        var type = operand.Value is SwitchExpression or CoalesceExpression ? $"<{TypeNameEmitter.Emit(operand.Value.Type)}>" : "";
        return $"{TypeNames.Of("MistOwnership")}.Present{type}({value}, out var {operand.Name})";
    }

    public static void EmitEnds(IEnumerable<Captured> captured, CSharpWriter writer)
    {
        foreach(var operand in captured.Reverse())
        {
            writer.WriteLine(DropInsertion.EndChain(operand.Name, operand.Value.Type, blocking: false));
        }
    }

    private static Parameter? ParameterAt(Constructor chained, int count, int index)
    {
        var slot = ValuePack.SlotOf(chained.ParametersList, count, index);
        return slot < chained.ParametersList.Count ? chained.ParametersList[slot] : null;
    }

    internal sealed record Owed(Parameter Parameter, string? Flag, bool Declares);

    internal sealed record Owing(LifetimePlan? Plan, IReadOnlyList<Owed> Parameters);

    internal sealed record Captured(Expression Argument, Expression Value, int Index, bool Lent, string Name);
}