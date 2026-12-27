using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A value with no statement of its own -- a field or property initializer, an argument chained to a base or
/// sibling constructor -- that needs statements, a stamped default's registration among them, run ahead of
/// it. They run in a private method called where the value stood, taking the constructor parameters the value
/// reads: static outside a static holder, because C# lets none of these positions read the instance, and not a
/// lambda, because no lambda can capture a by-reference parameter.
/// </summary>
internal static class StatementHost
{
    public static bool NeedsStatements(Expression value, bool inlineClones = false, Constructor? constructor = null)
    {
        return LifetimeLowering.HoldsSwitchField(value) || Lends(value) || HostsMatches(value, constructor) || BodyEmitter.NeedsStatements(value, discarded: false, inlineClones: inlineClones);
    }

    private static bool Lends(Expression value)
    {
        return LentValues.Within(EmissionFlow.Graphs, value).Count > 0 || LentValues.HeldWithin(EmissionFlow.Graphs, [value]).Any() || FreshReceivers.Within(EmissionFlow.Graphs, value).Any();
    }

    private static bool HostsMatches(Expression value, Constructor? constructor)
    {
        return EndsMatches(value)
            && (constructor is null ? !RefStructs.Is(value.Type) && !BodyEmitter.ReadsHiddenValues(value) : HostedArguments.CanHost(value, constructor));
    }

    private static bool EndsMatches(Expression value)
    {
        var matches = AsyncCallGraph.OwnNodes(value).Where(node => node is SwitchExpression or IsPatternExpression).ToList();
        return matches.Count > 0 && LocalLifetimes.Plan(EmissionFlow.Graphs, value, handsOn: true) is var plan && matches.Exists(plan.EndsMatched);
    }

    /// <summary>
    /// A value that already stands where statements may run -- a constructor body's own initializer or chain
    /// call -- ends what it lends and holds there, with no method to host it.
    /// </summary>
    public static void EmitInPlace(Expression value, CSharpWriter writer, DiagnosticBag diagnostics, Action emit,
        IReadOnlyList<ChainOperands.Captured>? receivers = null)
    {
        using var lifetimes = !ReferenceEquals(LifetimeLowering.Active, LifetimePlan.Empty) ? null
            : Lends(value) || EndsMatches(value) ? LifetimeLowering.Enter(LocalLifetimes.Plan(EmissionFlow.Graphs, value, handsOn: true)) : LifetimeLowering.EnterSwitchFields([value]);
        Adopt(receivers ?? []);
        BodyEmitter.EmitOwning(value, writer, diagnostics, emit);
    }

    public static void Adopt(IEnumerable<ChainOperands.Captured> held)
    {
        foreach(var value in held)
        {
            LifetimeLowering.AdoptLent(value.Value, value.Name, value.Flag!, value.Construction);
        }
    }

    public static void EmitTelling(Expression value, ChainOperands.Owing owing, Constructor constructor, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        LifetimeLowering.RequireRuntime();
        using var lifetimes = LifetimeLowering.Enter(owing.Plan ?? LocalLifetimes.Plan(EmissionFlow.Graphs, value, handsOn: true));
        var declared = owing.Parameters.Where(held => held.Declares).Select(held => Declaring("true", held.Flag!)).ToList();
        foreach(var held in owing.Parameters)
        {
            LifetimeLowering.Adopt(held.Parameter, held.Flag!, choice => declared.Add(Declaring("0", choice)));
        }

        var target = owing.Location is { } located ? constructor.ChainParameterTypes?.ElementAtOrDefault(located.Index) : null;
        var byLocation = owing.Location is { Parameter: var taking } && ArgumentKeywords.Passing(taking, constructor.ChainedConstructor, target).Length > 0;
        writer.Append(declared.Count == 0 ? "" : $"({string.Join(" && ", declared)} ? {(byLocation ? "ref " : "")}");
        BodyEmitter.WithInlineArgumentClones(() =>
        {
            if(owing.Location is { } passed)
            {
                BodyEmitter.EmitArgument(value, passed.Parameter, target, writer, diagnostics, constructor.ChainedConstructor, constructor.ChainArgumentsList, passed.Index);
            }
            else
            {
                BodyEmitter.EmitExpression(value, writer, diagnostics);
            }
        });
        writer.Append(declared.Count == 0 ? "" : byLocation
            ? $" : ref {TypeNames.Of("MistOwnership")}.NoMatchingLocation<{TypeNameEmitter.EmitInferable(target ?? value.Type)}>())" : " : default!)");
    }

    private static string Declaring(string initial, string name)
    {
        return $"{TypeNames.Of("MistOwnership")}.Present({initial}, out var {name}) is var _";
    }

    public static Hosted? Emit(
        Expression value,
        string name,
        IMistType type,
        IReadOnlyList<Parameter> parameters,
        CSharpWriter writer,
        DiagnosticBag diagnostics, string? construction = null, bool constructionValue = false, Constructor? constructor = null,
        IReadOnlyList<ChainOperands.Captured>? ending = null, ChainOperands.Owing? owing = null,
        IReadOnlyList<ChainOperands.Captured>? leaves = null, bool guarded = false, IReadOnlyList<string>? hidden = null)
    {
        if(constructor is null)
        {
            ShiftedPackElements.RefuseInitializer(value, type, diagnostics);
        }

        if(RefuseSuspendingInitializer(value, diagnostics))
        {
            writer.Append("default!");
            return null;
        }

        var plan = owing?.Plan is { } chained ? chained : Lends(value) || HostsMatches(value, constructor) || leaves is { Count: > 0 } ? LocalLifetimes.Plan(EmissionFlow.Graphs, value, handsOn: true) : LifetimeLowering.SwitchFieldPlan([value]);
        var stamps = BodyEmitter.StampRegistrations(value);
        if(plan is null && stamps.Count == 0 && ending is not { Count: > 0 } && owing is null && !guarded && !BodyEmitter.NeedsStatements(value, discarded: false)
            && ((construction is null && !constructionValue) || !BodyWalker.DescendantsAndSelf(value).OfType<InvocationExpression>()
                .Any(call => call.Method is { } method && ConstructionLowering.TracksCall(method))))
        {
            if(constructionValue)
            {
                BodyEmitter.EmitConstructionValue(value, type, writer, diagnostics);
            }
            else if(construction is null)
            {
                BodyEmitter.EmitEntering(value, type, writer, diagnostics);
            }
            else
            {
                BodyEmitter.EmitConstructedStore(value, type, construction, writer, diagnostics);
            }

            return null;
        }

        var owed = owing?.Parameters ?? [];
        var read = Read(value, parameters, owed);

        var passed = (hidden ?? []).Select(parameter => parameter[(parameter.LastIndexOf(' ') + 1)..])
            .Concat(read.Select(parameter => (HostedArguments.ByReference(parameter, value, constructor) ? "ref " : ArgumentKeywords.Prefix(parameter, constructor))
                + IdentifierSpelling.Of(parameter.Name)))
            .Concat((ending ?? []).SelectMany(operand => operand.Flag is null ? [operand.Name] : new[] { operand.Name, operand.Flag }))
            .Concat((leaves ?? []).SelectMany(leaf => new[] { $"out var {leaf.Name}", $"out var {leaf.Flag}" }))
            .Concat(owed.Where(held => held.Flag is not null).Select(held => $"{(held.Declares ? "out var" : "ref")} {held.Flag}"))
            .Concat(guarded ? [ChainGuards.Ends] : []);
        writer.Append($"{name}({string.Join(", ", passed)})");
        return new Hosted(name, value, type, read, constructor, plan, construction, constructionValue, stamps) { Ending = ending ?? [], Owed = owed, Leaves = leaves ?? [], Guarded = guarded, Hidden = hidden ?? [] };
    }

    public static void EmitMethods(IEnumerable<Hosted> hosted, CSharpWriter writer, DiagnosticBag diagnostics, bool instance = false)
    {
        foreach(var method in hosted)
        {
            writer.WriteBlankLine();
            var type = TypeNameEmitter.Emit(method.Type);
            var result = method.ConstructionValue ? $"({type} Value, {ConstructionLowering.Runtime()}.State Constructed)" : type;
            var parameters = method.Hidden.Concat(method.Parameters.Select(parameter => HostedArguments.ByReference(parameter, method.Value, method.Constructor)
                    ? $"ref {ParameterEmitter.SpelledType(parameter, NativeSlotNullability.Declares(parameter))} {IdentifierSpelling.Of(parameter.Name)}"
                    : ParameterEmitter.Emit([parameter], diagnostics, method: method.Constructor, collects: false)))
                .Concat(method.Ending.Select(operand => $"{TypeNameEmitter.Emit(operand.Value.Type)} {operand.Name}{(operand.Flag is null ? "" : $", bool {operand.Flag}")}"))
                .Concat(method.Leaves.Select(leaf => $"out {TypeNameEmitter.Emit(leaf.Value.Type)} {leaf.Name}, out bool {leaf.Flag}"))
                .Concat(method.Owed.Where(held => held.Flag is not null).Select(held => $"{(held.Declares ? "out" : "scoped ref")} bool {held.Flag}"))
                .Concat(method.Guarded ? [$"{ChainGuards.Type} {ChainGuards.Ends}"] : []);
            writer.WriteLine($"private {(instance ? "" : "static ")}{result} {method.Name}({string.Join(", ", parameters)})");

            using(writer.Block())
            {
                foreach(var held in method.Owed.Where(held => held.Declares))
                {
                    writer.WriteLine($"{held.Flag} = true;");
                }

                foreach(var leaf in method.Leaves)
                {
                    writer.WriteLine($"{leaf.Name} = default!;");
                    writer.WriteLine($"{leaf.Flag} = false;");
                }

                ChainOperands.EmitAbandoned([.. method.Ending, .. method.Leaves.Where(leaf => leaf.IsScoped)], method.Owed, writer, () => EmitBody(method, writer, diagnostics), method.Guarded);
            }
        }
    }

    private static void EmitBody(Hosted method, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        using var lifetimes = method.Lifetimes is { } plan ? LifetimeLowering.Enter(plan) : null;
        foreach(var held in method.Owed.Where(held => held.Flag is not null))
        {
            LifetimeLowering.Adopt(held.Parameter, held.Flag!, writer);
        }

        var leaves = method.Leaves.Select(leaf => leaf.IsScoped ? leaf with { Construction = LifetimeLowering.DeclareConstruction(leaf.Value, writer) } : leaf).ToList();
        Adopt(leaves);
        using var stamps = BodyEmitter.RegisterStamps(method.Stamps, writer);
        var constructed = leaves.FindAll(leaf => leaf.Construction is not null);
        if(constructed.Count == 0)
        {
            emitValue();
            return;
        }

        writer.WriteLine("try");
        using(writer.Block())
        {
            emitValue();
        }

        writer.WriteLine("finally");
        using(writer.Block())
        {
            foreach(var leaf in constructed)
            {
                writer.WriteLine($"{leaf.Flag} = {leaf.Flag} && {leaf.Construction};");
            }
        }

        void emitValue()
        {
            BodyEmitter.EmitOwning(method.Value, writer, diagnostics, () => BodyEmitter.EmitSequenced(method.Value, "return ", writer, diagnostics, slot: method.Type,
                construction: method.Construction, constructionValue: method.ConstructionValue));
        }
    }

    public static bool RefuseSuspendingInitializer(Expression value, DiagnosticBag diagnostics)
    {
        if(!AsyncCallGraph.OwnNodes(value).OfType<Expression>().Any(AsyncPromotion.RequiresSpecialAwait))
        {
            return false;
        }

        AsyncMemberPosition.Refuse(value.Node, "a synchronous initializer", diagnostics);
        return true;
    }

    private static List<Parameter> Read(Expression value, IReadOnlyList<Parameter> parameters, IReadOnlyList<ChainOperands.Owed> owed)
    {
        var names = BodyWalker.DescendantsAndSelf(value)
            .OfType<LocalReferenceExpression>()
            .Select(reference => reference.Local.Name)
            .ToHashSet(StringComparer.Ordinal);

        return [.. parameters.Where(parameter => names.Contains(parameter.Name) || owed.Any(held => ReferenceEquals(held.Parameter, parameter)))];
    }

    internal sealed record Hosted(
        string Name, Expression Value, IMistType Type, IReadOnlyList<Parameter> Parameters,
        Constructor? Constructor = null, LifetimePlan? Lifetimes = null, string? Construction = null, bool ConstructionValue = false,
        IReadOnlyList<string>? Stamps = null)
    {
        public IReadOnlyList<ChainOperands.Captured> Ending { get; init; } = [];

        public IReadOnlyList<ChainOperands.Owed> Owed { get; init; } = [];

        public IReadOnlyList<ChainOperands.Captured> Leaves { get; init; } = [];

        public bool Guarded { get; init; }

        public IReadOnlyList<string> Hidden { get; init; } = [];
    }
}