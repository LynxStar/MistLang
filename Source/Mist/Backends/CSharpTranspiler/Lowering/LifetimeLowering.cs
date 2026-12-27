using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// A guarded local's flag changes inside the expression, for the reason <see cref="LifetimePlan"/> gives.
/// </summary>
internal static partial class LifetimeLowering
{
    [ThreadStatic]
    private static LifetimePlan? active;

    [ThreadStatic]
    private static Dictionary<object, string>? flags;

    [ThreadStatic]
    private static Dictionary<Parameter, string>? carried;

    [ThreadStatic]
    private static bool used;

    [ThreadStatic]
    private static bool releasesConstruction;

    [ThreadStatic]
    private static bool endsLent;

    [ThreadStatic]
    private static Dictionary<Expression, (string Temp, string Flag)>? lent;

    [ThreadStatic]
    private static HashSet<Statement>? lending;

    [ThreadStatic]
    private static Dictionary<object, string>? receivers;

    [ThreadStatic]
    private static Dictionary<ArgumentSelection, string>? choices;

    [ThreadStatic]
    private static Dictionary<object, List<(string Temp, string Flag, IMistType Type)>>? renewed;

    [ThreadStatic]
    private static Dictionary<Expression, List<Expression>>? apart;

    public static LifetimePlan Active => active ?? LifetimePlan.Empty;

    public static bool HoldsSwitchField(Expression root)
    {
        return SwitchFields([root]).Any();
    }

    public static LifetimePlan? SwitchFieldPlan(IReadOnlyList<Expression> roots)
    {
        LifetimePlan? plan = null;
        foreach(var (choice, owner) in SwitchFields(roots))
        {
            plan ??= new LifetimePlan(EmissionFlow.Graphs, new Dictionary<LocalVariable, LocalDeclarationStatement>()) { Tiers = EmissionFlow.Graphs.Tiers };
            plan.HoldSwitchFieldOwner(choice, owner);
        }

        return plan;
    }

    public static Body? EnterSwitchFields(IReadOnlyList<Expression> roots)
    {
        return active is null && SwitchFieldPlan(roots) is { } plan ? Enter(plan) : null;
    }

    private static IEnumerable<(SwitchExpression Choice, Expression Owner)> SwitchFields(IReadOnlyList<Expression> roots)
    {
        if(EmissionFlow.Graphs.Check() is not { } ownership)
        {
            yield break;
        }

        foreach(var choice in roots.SelectMany(BodyWalker.DescendantsAndSelf).OfType<SwitchExpression>())
        {
            if(ownership.SwitchFieldOwner(choice) is { } owner)
            {
                yield return (choice, owner);
            }
        }
    }

    public static void Reset()
    {
        used = false;
        carried = null;
        releasesConstruction = false;
        endsLent = false;
    }

    public static bool Used()
    {
        return used;
    }

    public static void RequireRuntime(bool lentEnds = false)
    {
        used = true;
        endsLent |= lentEnds;
    }

    public static Body? Enter(Block body, Method? method = null, ConcreteType? holder = null, LocalTiers? tiers = null)
    {
        if(active is not null)
        {
            return null;
        }

        return Enter(LocalLifetimes.Plan(EmissionFlow.Graphs, body, method, holder, tiers: tiers));
    }

    public static Body? Enter(object body, object member)
    {
        return active is not null ? null : Enter(LocalLifetimes.Plan(EmissionFlow.Graphs, body, member: member));
    }

    internal static Body Enter(LifetimePlan plan)
    {
        active = plan;
        flags = new Dictionary<object, string>(ReferenceEqualityComparer.Instance);
        lent = new Dictionary<Expression, (string, string)>(ReferenceEqualityComparer.Instance);
        constructed = [];
        started = [];
        lending = new HashSet<Statement>(ReferenceEqualityComparer.Instance);
        renewed = new Dictionary<object, List<(string, string, IMistType)>>(ReferenceEqualityComparer.Instance);
        apart = new Dictionary<Expression, List<Expression>>(ReferenceEqualityComparer.Instance);
        receivers = new Dictionary<object, string>(ReferenceEqualityComparer.Instance);
        choices = new Dictionary<ArgumentSelection, string>();
        return new Body();
    }

    /// <summary>
    /// The temporaries holding what a statement lends -- see <see cref="LentValues"/> -- declared ahead of
    /// it and empty until the value is made, so a release finds nothing to drop on a path that never made
    /// it. Each statement is lent for once; the second visit is the emission of its own body.
    /// </summary>
    public static List<(string Temp, string Flag, IMistType Type)> Lend(Statement statement, CSharpWriter writer, bool awaitFollows = false)
    {
        if(lent is null || lending is null || renewed is null || !lending.Add(statement))
        {
            return [];
        }

        var declared = statement is ForStatement { Initializer: LocalDeclarationStatement initial } ? initial : statement as LocalDeclarationStatement;
        var once = declared is { Initializer: { } initializer }
            ? [.. LentValues.Initializing(EmissionFlow.Graphs, initializer), .. StructLeases.Held(declared, Active.Tiers, CloneDemand.Clones ?? EmissionFlow.Graphs.Clones, awaitFollows)]
            : LentValues.Once(EmissionFlow.Graphs, statement, Active.Tiers);
        var initializerReceivers = declared is null ? [] : ScopedInitializerReceivers(declared);
        var suspends = BodyEmitter.MaySuspendHolding(statement);
        var unheld = statement is IfStatement or WithBlockStatement or ForEachStatement or TupleDeconstructionStatement && suspends
            ? LentValues.Receivers(EmissionFlow.Graphs, statement).Where(receiver => RefStructs.Is(receiver.Type)).ToList() : initializerReceivers;
        foreach(var (root, owed) in suspends ? BodyEmitter.RegionsApart(statement) : [])
        {
            apart![root] = owed;
            unheld.AddRange(owed);
        }

        if(statement is ForStatement { Iterator: { } step } && FreshReceivers.Within(EmissionFlow.Graphs, step).ToList() is { Count: > 0 } stepped)
        {
            apart![step] = [.. stepped, .. (OwedApart(step) ?? []).Except(stepped)];
        }

        var held = once.Where(value => !unheld.Contains(value))
            .Concat(LentValues.HeldBy(EmissionFlow.Graphs, statement).Where(operand => Active.HoldsOperand(operand) && !(suspends && RefStructs.Is(operand.Type))))
            .Select(value => Hold(value, writer)).ToList();
        var repeated = LentValues.Repeated(EmissionFlow.Graphs, statement).Where(value => !apart!.Values.Any(owed => owed.Contains(value)))
            .Select(value => Hold(value, writer)).ToList();

        if(repeated.Count > 0)
        {
            renewed[statement is WhileStatement loop ? loop.Body : ((ForStatement)statement).Body] = repeated;
        }

        for(var branch = statement as IfStatement; branch is not null; branch = branch.ElseBranch as IfStatement)
        {
            var ended = branch.ConditionBinds ? [] : LentValues.Receivers(EmissionFlow.Graphs, branch.Condition)
                .Where(lent.ContainsKey).Select(value => (lent[value].Temp, lent[value].Flag, value.Type)).Reverse().ToList();
            foreach(var exit in new object?[] { branch.ThenBranch, branch.ElseBranch }.OfType<object>().Where(_ => ended.Count > 0))
            {
                renewed[exit] = [.. Renewed(exit), .. ended];
            }
        }

        return [.. held, .. repeated];
    }

    public static bool Lends(ExpressionStatement statement)
    {
        return lent is not null && (LentValues.Once(EmissionFlow.Graphs, statement, Active.Tiers).Count > 0 || LentValues.HeldBy(EmissionFlow.Graphs, statement).Any(Active.HoldsOperand));
    }

    public static bool Lends(Expression root)
    {
        return LentValues.Within(EmissionFlow.Graphs, root).Count > 0 || LentValues.HeldWithin(EmissionFlow.Graphs, [root]).Any(Active.HoldsOperand) || FreshReceivers.Within(EmissionFlow.Graphs, root).Any();
    }

    public static List<(string Temp, string Flag, IMistType Type)> Lend(Expression root, CSharpWriter writer, bool awaitFollows = false)
    {
        if(lent is null)
        {
            return [];
        }

        var suspends = BodyEmitter.MaySuspendHolding(root, awaitFollows);
        List<Expression> ending = [];
        foreach(var (evaluated, owed) in suspends ? BodyEmitter.RegionsApart(root, awaitFollows).Where(apart => apart.Owed.Count > 0) : [])
        {
            apart![evaluated] = owed;
            ending.AddRange(owed);
        }

        var switchOwners = SwitchFieldOwners(root);
        return [.. HoldFresh(FreshReceivers.Within(EmissionFlow.Graphs, root), writer), .. LentValues.Within(EmissionFlow.Graphs, root).Where(value => !ending.Contains(value) && !switchOwners.Contains(Operands.Unwrapped(value)))
            .Concat(LentValues.HeldWithin(EmissionFlow.Graphs, [root]).Where(operand => Active.HoldsOperand(operand) && !(suspends && RefStructs.Is(operand.Type))))
            .Select(value => Hold(value, writer))];
    }

    internal static List<Expression?> SwitchFieldOwners(Expression root)
    {
        return [.. BodyWalker.DescendantsAndSelf(root).OfType<SwitchExpression>().Select(Active.SwitchFieldOwner)];
    }

    internal static List<Expression> ScopedInitializerReceivers(LocalDeclarationStatement declaration)
    {
        if(lent is null || declaration.Initializer is not { } initializer)
        {
            return [];
        }

        var operands = BodyEmitter.MaySuspendHolding(declaration) ? BodyEmitter.StackOnlyOperands(initializer) : [];
        var receivers = LentValues.InitializerReceivers(EmissionFlow.Graphs, initializer).Concat(operands).Concat(BodyEmitter.StackOnlyArguments(declaration))
            .Distinct<Expression>(ReferenceEqualityComparer.Instance).ToList();
        return (receivers.Count > 0 && !AnonymousReach.HasDefaultWitness(declaration.Local.Type))
            || (declaration.Local.IsRef && (!BodyEmitter.CanScopeRefInitializer || !receivers.Exists(receiver => RefStructs.Is(receiver.Type))))
            ? []
            : receivers;
    }

    internal static List<Expression>? OwedApart(Expression root)
    {
        return apart?.GetValueOrDefault(root);
    }

    internal static void ForgetInitializerReceivers(IEnumerable<Expression> values)
    {
        foreach(var value in values)
        {
            _ = lent?.Remove(value);
            _ = flags?.Remove(value);
        }
    }

    internal static (string Temp, string Flag, IMistType Type) Hold(Expression value, CSharpWriter writer)
    {
        used = true;
        var temp = BodyEmitter.TemporaryName();
        var flag = BodyEmitter.TemporaryName();
        writer.WriteLine($"{TypeNameEmitter.EmitInferable(value.Type)} {temp} = default!;");
        writer.WriteLine($"var {flag} = false;");
        if((value is not NewExpression || !Active.HoldsOperand(value) || ConstructionLowering.TracksStructFields(value.Type)) && DeclareConstruction(value, writer) is { } state)
        {
            constructed![temp] = state;
        }

        if(Active.TaskOf(value) is { } task)
        {
            started![temp] = (task, EndedValues.OwesResult(EmissionFlow.Graphs, value), Active.MayHandOn(value));
        }

        lent![value] = (temp, flag);
        flags![value] = flag;
        return (temp, flag, value.Type);
    }

    public static void AdoptLent(Expression value, string temp, string flag, string? construction = null)
    {
        if(construction is not null)
        {
            constructed![temp] = construction;
        }

        used = true;
        lent![value] = (temp, flag);
        flags![value] = flag;
    }

    public static (string Temp, string Flag)? LentAt(Expression value)
    {
        return lent is not null && lent.TryGetValue(value, out var held) ? held : null;
    }

    public static IReadOnlyList<(string Temp, string Flag, IMistType Type)> Renewed(object body)
    {
        return renewed?.GetValueOrDefault(body) ?? [];
    }

    public static LifetimeRelease ReleaseOf(LocalDeclarationStatement declaration, IReadOnlyList<Statement> remainder, bool awaitFollows = false)
    {
        return DropInsertion.ReleaseOf(declaration, remainder, Active, awaitFollows);
    }

    public static string? Declare(
        LocalDeclarationStatement declaration, LifetimeRelease release, CSharpWriter writer, DiagnosticBag diagnostics, bool awaitFollows = false)
    {
        var local = declaration.Local;

        if(release is not LifetimeRelease.Guarded || flags is null)
        {
            BodyEmitter.EmitStatement(declaration, writer, diagnostics, awaitFollows);
            return null;
        }

        if(declaration.Initializer is null && !LocalNames.HasCell(local) && !BodyEmitter.HasSuspendedStorage(local) && CapturedReceivers.Box(local) is null)
        {
            _ = ConstructionLowering.Declare(local, writer);
            ConstructionLowering.DeclareOwner(local, writer);
            BodyEmitter.EvaluateAhead(declaration.Captures, writer, diagnostics);
            writer.WriteLine($"{TypeNameEmitter.EmitInferable(local.Type)} {LocalNames.Of(local)} = default!;");
        }
        else
        {
            BodyEmitter.EmitStatement(declaration, writer, diagnostics, awaitFollows);
        }

        return Flag(local, declaration.Initializer is not null || (Active.TaskOf(local) is not null && TaskHolders.HoldsFromDeclaration(local)), writer);
    }

    public static string? Flag(object owner, bool owned, CSharpWriter writer)
    {
        return Flag(owner, owned ? "true" : "false", writer);
    }

    public static string? EnterFlag(Parameter parameter, CSharpWriter writer)
    {
        string? clause = null;
        _ = carried?.Remove(parameter, out clause);
        return Flag(parameter, Active.EntryOf(parameter) switch
        {
            Holding.Owned => "true",
            Holding.Unowned => "false",
            _ => clause ?? "true",
        }, writer);
    }

    /// <summary>
    /// The variable a chain clause leaves saying whether it still holds the parameter, which the body's own flag starts from.
    /// </summary>
    public static void Carry(Parameter parameter, string flag)
    {
        carried ??= new Dictionary<Parameter, string>(ReferenceEqualityComparer.Instance);
        carried[parameter] = flag;
    }

    private static string? Flag(object owner, string initial, CSharpWriter writer)
    {
        if(flags is null || !Active.NeedsFlag(owner))
        {
            return null;
        }

        var flag = BodyEmitter.TemporaryName();
        writer.WriteLine($"var {flag} = {initial};");
        Adopt(owner, flag, writer);
        return flag;
    }

    public static void Adopt(object owner, string flag, CSharpWriter writer)
    {
        Adopt(owner, flag, choice => writer.WriteLine($"var {choice} = 0;"));
    }

    public static void Adopt(object owner, string flag, Action<string> declare)
    {
        used = true;
        flags![owner] = flag;
        foreach(var selection in Active.ArgumentSelectionsOf(owner))
        {
            if(!choices!.ContainsKey(selection))
            {
                var choice = BodyEmitter.TemporaryName();
                choices.Add(selection, choice);
                declare(choice);
            }
        }
    }

    public static string? FlagOf(object owner)
    {
        return flags?.GetValueOrDefault(owner);
    }

    public static IDisposable? EnterScope(WithBlockStatement scope, CSharpWriter writer)
    {
        if(Active.ReleaseAt(scope) is not var (owner, _) || FlagOf(owner) is not null || !Active.NeedsFlag(owner))
        {
            return null;
        }

        _ = Flag(owner, owned: true, writer);
        return new ScopeFlag(owner);
    }

    public static IReadOnlyList<(string Flag, bool Owned, string? Receiver)> MarksAfter(Expression node)
    {
        if(active is null || flags is null || active.MarksAfter(node) is not { Count: > 0 } planned)
        {
            return [];
        }

        var marks = new List<(string, bool, string?)>();

        foreach(var mark in planned)
        {
            if(flags.TryGetValue(mark.Owner, out var flag))
            {
                marks.Add((flag, mark.Owned, mark.Gate is { } gate ? receivers?.GetValueOrDefault(gate) : null));
            }
        }

        return marks;
    }

    public static (string Slot, int Index)? ChoiceAt(Expression node)
    {
        return Active.ArgumentSelectionAt(node) is { } selection && choices?.GetValueOrDefault(selection) is { } slot
            ? (slot, selection.ChoiceAt(node)) : null;
    }

    public static IReadOnlyList<(string Flag, string? Condition)> ArgumentHandoffsAfter(Expression node)
    {
        if(active is null || active.MarksAfter(node, atArgument: true) is not { Count: > 0 } planned)
        {
            return [];
        }

        var handoffs = new List<(string, string?)>();
        foreach(var mark in planned)
        {
            if(FlagOf(mark.Owner) is not { } flag)
            {
                continue;
            }

            var receiver = mark.Gate is { } gate ? receivers?.GetValueOrDefault(gate) : null;
            var condition = receiver is null ? null : $"{receiver} is not null";
            if(mark.Choice is { } choice)
            {
                var selected = $"{choices![choice.Selection]} == {choice.OwnerIndex}";
                condition = condition is null ? selected : $"{condition} && {selected}";
            }

            handoffs.Add((flag, condition));
        }

        return handoffs;
    }

    public static void Capture(InvocationExpression call)
    {
        if(receivers is not null && call.Receiver is MemberAccessExpression access && Active.Gates(call))
        {
            used = true;
            var name = BodyEmitter.TemporaryName();
            receivers[call] = name;
            receivers[access.Receiver] = name;
        }
    }

    public static string Release(string value, string? construction = null)
    {
        used = true;
        if(construction is not null)
        {
            releasesConstruction = true;
            _ = ConstructionLowering.Runtime();
        }

        var state = construction is null ? "" : $", {construction}";
        return $"{TypeNames.Of("MistOwnership")}.Released({value}{state})";
    }

    public static string? Captured(Expression receiver)
    {
        return receivers is not null && receivers.Remove(receiver, out var name) ? name : null;
    }

    public static void Open(IReadOnlyList<(string Flag, bool Owned, string? Receiver)> marks, CSharpWriter writer)
    {
        foreach(var (_, owned, receiver) in marks)
        {
            writer.Append(owned ? $"{TypeNames.Of("MistOwnership")}.Taken(" : receiver is null ? $"{TypeNames.Of("MistOwnership")}.Handed(" : $"{TypeNames.Of("MistOwnership")}.HandedTo({receiver}, ");
        }
    }

    public static void Close(IReadOnlyList<(string Flag, bool Owned, string? Receiver)> marks, CSharpWriter writer)
    {
        for(var i = marks.Count - 1; i >= 0; i--)
        {
            writer.Append($", ref {marks[i].Flag})");
        }
    }

    public static bool MarksStore(Expression store)
    {
        return MarksAfter(store).Count > 0;
    }

    public static void EmitStoredFlags(AssignmentExpression store, CSharpWriter writer)
    {
        foreach(var (flag, owned, _) in MarksAfter(store))
        {
            writer.WriteLine($"{flag} = {(owned ? "true" : "false")};");
        }
    }

    public static void EmitSwappedFlags(SwapExpression swap, CSharpWriter writer)
    {
        var stores = Active.SwappedAt(swap)
            .Where(side => FlagOf(side.Owner) is not null)
            .Select(side => (Flag: FlagOf(side.Owner)!, Value: side.Holding switch
            {
                Holding.Owned => "true",
                Holding.Unowned => "false",
                _ => FlagOf(side.Source!)!,
            }))
            .ToList();

        if(stores is [var only])
        {
            writer.WriteLine($"{only.Flag} = {only.Value};");
        }
        else if(stores.Count > 1)
        {
            writer.WriteLine($"({string.Join(", ", stores.Select(store => store.Flag))}) = ({string.Join(", ", stores.Select(store => store.Value))});");
        }
    }

    private static void EmitLocationHandoff(CSharpWriter writer, string method, string direction, bool readOnly = false)
    {
        var output = direction == "out";
        var annotation = output ? $"[{TypeNames.Of("System.Diagnostics.CodeAnalysis.UnscopedRef")}] " : "";
        var result = readOnly ? "ref readonly" : "ref";
        writer.WriteBlankLine();
        writer.WriteLine($"public static {result} T {method}<T>({annotation}{direction} T value, scoped ref bool owned, bool enters = true) where T : allows ref struct");
        using(writer.Block())
        {
            if(output)
            {
                writer.WriteLine($"{TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.SkipInit(out value);");
            }

            writer.WriteLine("owned &= !enters;");
            writer.WriteLine("return ref value;");
        }
    }

    public static string EndEach(string items, string item, string release)
    {
        RequireRuntime();
        return $"{TypeNames.Of("MistOwnership")}.EndedEach({items}, {item} => {{ {release} }})";
    }

    public static void Emit(CSharpWriter writer)
    {
        writer.WriteLine("#nullable enable annotations");
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine("internal static class MistOwnership");

        using(writer.Block())
        {
            writer.WriteLine("public delegate void EndValue<T>(T value) where T : allows ref struct;");
            writer.WriteLine("public static void Ended<T>(T value, EndValue<T> end) where T : allows ref struct");
            using(writer.Block())
            {
                writer.WriteLine("end(value);");
            }

            writer.WriteBlankLine();
            writer.WriteLine($"public static {TypeNames.Of("System.Threading.Tasks.Task")} EndedAsync<T>(T value, {TypeNames.Of("System.Func")}<T, {TypeNames.Of("System.Threading.Tasks.Task")}> end)");
            using(writer.Block())
            {
                writer.WriteLine("return end(value);");
            }

            EmitEndedEach(writer, "void EndedEach", "System.Action", "end(item);");
            EmitEndedEach(writer, $"async {TypeNames.Of("System.Threading.Tasks.Task")} EndedEachAsync", "System.Func", "await end(item);");

            writer.WriteBlankLine();
            var tasks = $"{TypeNames.Of("System.Collections.Generic.List")}<{TypeNames.Of("System.Threading.Tasks.Task")}>";
            writer.WriteLine($"public static void Owe<T>({tasks} owed, T value, {TypeNames.Of("System.Func")}<T, {TypeNames.Of("System.Threading.Tasks.Task")}> end)");
            using(writer.Block())
            {
                writer.WriteLine("_ = owed.RemoveAll(static task => task.IsCompletedSuccessfully);");
                writer.WriteLine("owed.Add(owed.Count == 0 ? end(value) : EndedAfter(owed[^1], value, end));");
            }

            writer.WriteBlankLine();
            writer.WriteLine($"private static async {TypeNames.Of("System.Threading.Tasks.Task")} EndedAfter<T>({TypeNames.Of("System.Threading.Tasks.Task")} earlier, T value, {TypeNames.Of("System.Func")}<T, {TypeNames.Of("System.Threading.Tasks.Task")}> end)");
            using(writer.Block())
            {
                writer.WriteLine($"await earlier.ConfigureAwait({TypeNames.Of("System.Threading.Tasks.ConfigureAwaitOptions")}.SuppressThrowing);");
                writer.WriteLine("await end(value);");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static T Handed<T>(T value, scoped ref bool owned, bool enters = true) where T : allows ref struct");
            using(writer.Block())
            {
                writer.WriteLine("owned &= !enters;");
                writer.WriteLine("return value;");
            }

            EmitLocationHandoff(writer, "HandedRef", "ref");
            EmitLocationHandoff(writer, "HandedIn", "in", readOnly: true);
            EmitLocationHandoff(writer, "HandedOut", "out");

            writer.WriteBlankLine();
            writer.WriteLine("public static T Selected<T>(T value, scoped ref int selection, int owner) where T : allows ref struct");
            using(writer.Block())
            {
                writer.WriteLine("selection = owner;");
                writer.WriteLine("return value;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static ref T NoMatchingLocation<T>() where T : allows ref struct");
            using(writer.Block())
            {
                writer.WriteLine($"throw new {TypeNames.Of("System.Runtime.CompilerServices.SwitchExpressionException")}();");
            }

            writer.WriteBlankLine();
            writer.WriteLine($"public static {TypeNames.Of("System.Span")}<T> PresentPayload<T>(ref T? slot) where T : struct");
            using(writer.Block())
            {
                writer.WriteLine($"return slot.HasValue ? {TypeNames.Of("System.Runtime.InteropServices.MemoryMarshal")}.CreateSpan(ref {TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef(in {TypeNames.Of("System.Nullable")}.GetValueRefOrDefaultRef(in slot)), 1) : default;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static ref T NarrowedPayload<T>(in T? slot) where T : struct");
            using(writer.Block())
            {
                writer.WriteLine("if (!slot.HasValue)");
                using(writer.Block())
                {
                    writer.WriteLine($"throw new {TypeNames.Of("System.InvalidOperationException")}(\"Optional holds no value\");");
                }

                writer.WriteBlankLine();
                writer.WriteLine($"return ref {TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef(in {TypeNames.Of("System.Nullable")}.GetValueRefOrDefaultRef(in slot));");
            }

            writer.WriteBlankLine();
            writer.WriteLine($"public static {TypeNames.Of("System.Span")}<T> PresentLocation<T>(ref T slot)");
            using(writer.Block())
            {
                writer.WriteLine($"return slot is null ? default : {TypeNames.Of("System.Runtime.InteropServices.MemoryMarshal")}.CreateSpan(ref slot, 1);");
            }

            writer.WriteBlankLine();
            writer.WriteLine($"public static {TypeNames.Of("System.ReadOnlySpan")}<T> PresentReadonlyPayload<T>(in T? slot) where T : struct");
            using(writer.Block())
            {
                writer.WriteLine($"return slot.HasValue ? {TypeNames.Of("System.Runtime.InteropServices.MemoryMarshal")}.CreateReadOnlySpan(in {TypeNames.Of("System.Nullable")}.GetValueRefOrDefaultRef(in slot), 1) : default;");
            }

            writer.WriteBlankLine();
            writer.WriteLine($"public static {TypeNames.Of("System.ReadOnlySpan")}<T> PresentReadonlyLocation<T>(in T slot)");
            using(writer.Block())
            {
                writer.WriteLine($"return slot is null ? default : {TypeNames.Of("System.Runtime.InteropServices.MemoryMarshal")}.CreateReadOnlySpan(in slot, 1);");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static T Taken<T>(T value, scoped ref bool owned) where T : allows ref struct");
            using(writer.Block())
            {
                writer.WriteLine("owned = true;");
                writer.WriteLine("return value;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static T TakenReference<T>(T value, object? payload, scoped ref bool owned)");
            using(writer.Block())
            {
                writer.WriteLine($"owned = payload is not {TypeNames.Of("System.ValueType")};");
                writer.WriteLine("return value;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static ref T Lent<T>(ref T slot, T value, scoped ref bool owned) where T : allows ref struct");
            using(writer.Block())
            {
                writer.WriteLine("slot = value;");
                writer.WriteLine("owned = true;");
                writer.WriteLine("return ref slot;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static ref T Lent<T>(ref T slot, T value) where T : allows ref struct");
            using(writer.Block())
            {
                writer.WriteLine("slot = value;");
                writer.WriteLine("return ref slot;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static T[] Held<T>(T[] cell, out T[] held)");
            using(writer.Block())
            {
                writer.WriteLine("held = cell;");
                writer.WriteLine("return cell;");
            }

            writer.WriteBlankLine();
            var cellType = $"{TypeNames.Of("System.Runtime.CompilerServices.StrongBox")}<T>";
            writer.WriteLine($"public static {cellType} HoldCell<T>({cellType} cell, out {cellType} held)");
            using(writer.Block())
            {
                writer.WriteLine("held = cell;");
                writer.WriteLine("return cell;");
            }

            writer.WriteBlankLine();
            var sourceCell = $"{TypeNames.Of("System.Runtime.CompilerServices.StrongBox")}<TSource>";
            var project = $"{TypeNames.Of("System.Func")}<TSource, T>";
            writer.WriteLine($"public static {cellType} ProjectCell<TSource, T>({sourceCell} source, {project} project, out {sourceCell} lender, out {cellType} held)");
            using(writer.Block())
            {
                writer.WriteLine("lender = source;");
                writer.WriteLine($"held = project is null ? new {cellType}() : new {cellType}(project(source.Value));");
                writer.WriteLine("return held;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public delegate ref T LoanLocation<T>();");
            writer.WriteBlankLine();
            writer.WriteLine($"public static LoanLocation<T> CellLocation<T>({cellType} cell)");
            using(writer.Block())
            {
                writer.WriteLine("return () => ref cell.Value;");
            }

            writer.WriteBlankLine();
            writer.WriteLine($"public static {cellType} ProjectLocation<TSource, T>(LoanLocation<TSource> source, {project} project, out LoanLocation<TSource> lender, out {cellType} held)");
            using(writer.Block())
            {
                writer.WriteLine("lender = source;");
                writer.WriteLine($"held = project is null ? new {cellType}() : new {cellType}(project(source()));");
                writer.WriteLine("return held;");
            }

            EmitSelectedLoan(writer, cellType, project);

            foreach(var family in new[] { "Task", "ValueTask" })
            {
                EmitAsyncRestoration(writer, TypeNames.Of($"System.Threading.Tasks.{family}"), returnsValue: false);
                EmitAsyncRestoration(writer, TypeNames.Of($"System.Threading.Tasks.{family}"), returnsValue: true);
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static bool Unheld<T>(out T[]? held)");
            using(writer.Block())
            {
                writer.WriteLine("held = null;");
                writer.WriteLine("return true;");
            }


            writer.WriteBlankLine();
            writer.WriteLine("public static TValue Filled<TValue, T>(TValue value, T filled) where TValue : allows ref struct");
            using(writer.Block())
            {
                writer.WriteLine("return value;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static TResult Restored<TResult, T>(TResult result, ref T lender, T value) where TResult : allows ref struct");
            using(writer.Block())
            {
                writer.WriteLine("lender = value;");
                writer.WriteLine("return result;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static TResult Restored<TResult, T>(bool unheld, TResult result, ref T lender, T value) where TResult : allows ref struct");
            using(writer.Block())
            {
                writer.WriteLine("lender = value;");
                writer.WriteLine("return result;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static ref TResult RestoredLocation<TResult, T>(ref TResult result, scoped ref T lender, T value)");
            using(writer.Block())
            {
                writer.WriteLine("lender = value;");
                writer.WriteLine("return ref result;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static T HandedTo<TReceiver, T>(TReceiver receiver, T value, scoped ref bool owned) where T : allows ref struct");
            using(writer.Block())
            {
                writer.WriteLine("if (receiver is not null)");
                using(writer.Block())
                {
                    writer.WriteLine("owned = false;");
                }

                writer.WriteLine("return value;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static bool Bound<T>(T value, out T binding) where T : allows ref struct");
            using(writer.Block())
            {
                writer.WriteLine("binding = value;");
                writer.WriteLine("return true;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static T Present<T>(T value, out T present) where T : allows ref struct");
            using(writer.Block())
            {
                writer.WriteLine("present = value;");
                writer.WriteLine("return value;");
            }

            if(endsLent)
            {
                writer.WriteBlankLine();
                writer.WriteLine($"internal readonly struct LentEnds({TypeNames.Of("System.Action")} ends, LentEnds.Created? creation = null)");
                using(writer.Block())
                {
                    writer.WriteLine($"[{TypeNames.Attribute("System.ThreadStatic")}]");
                    writer.WriteLine("private static (LentEnds Ends, int Left) entering;");
                    writer.WriteBlankLine();
                    writer.WriteLine("public Created? Creation => creation;");
                    writer.WriteBlankLine();
                    writer.WriteLine("public void End()");
                    using(writer.Block())
                    {
                        writer.WriteLine("creation?.Leave(null);");
                        writer.WriteLine("ends?.Invoke();");
                    }

                    writer.WriteBlankLine();
                    writer.WriteLine("public void Arrived() => creation?.Leave(null);");
                    writer.WriteBlankLine();
                    writer.WriteLine("public LentEnds Leaving()");
                    using(writer.Block())
                    {
                        writer.WriteLine("creation?.Leave(ends);");
                        writer.WriteLine("return this;");
                    }

                    writer.WriteBlankLine();
                    writer.WriteLine("public static T Left<T>(T value, LentEnds ends) where T : allows ref struct");
                    using(writer.Block())
                    {
                        writer.WriteLine("_ = ends.Leaving();");
                        writer.WriteLine("return value;");
                    }

                    writer.WriteBlankLine();
                    writer.WriteLine("internal sealed class Created");
                    using(writer.Block())
                    {
                        writer.WriteLine($"private {TypeNames.Of("System.Action")}? left;");
                        writer.WriteLine("public bool Unwound { get; private set; }");
                        writer.WriteLine($"public void Leave({TypeNames.Of("System.Action")}? ends) => left = ends;");
                        writer.WriteLine("public void End()");
                        using(writer.Block())
                        {
                            writer.WriteLine("Unwound = true;");
                            writer.WriteLine("var ends = left;");
                            writer.WriteLine("left = null;");
                            writer.WriteLine("ends?.Invoke();");
                        }
                    }

                    writer.WriteBlankLine();
                    var unsafeType = TypeNames.Of("System.Runtime.CompilerServices.Unsafe");
                    writer.WriteLine("public static bool Locate<T>(scoped in T slot, out nint address) where T : allows ref struct");
                    using(writer.Block())
                    {
                        writer.WriteLine($"address = {unsafeType}.ByteOffset(in {unsafeType}.NullRef<T>(), in slot);");
                        writer.WriteLine("return true;");
                    }

                    writer.WriteBlankLine();
                    writer.WriteLine($"public static T At<T>(nint address) where T : allows ref struct => {unsafeType}.AddByteOffset(ref {unsafeType}.NullRef<T>(), address);");
                    writer.WriteBlankLine();
                    writer.WriteLine($"public LentEnds Entering(int initializers, {TypeNames.Of("System.Action")}? prepare = null)");
                    using(writer.Block())
                    {
                        writer.WriteLine("try");
                        using(writer.Block())
                        {
                            writer.WriteLine("prepare?.Invoke();");
                        }

                        writer.WriteLine("catch");
                        using(writer.Block())
                        {
                            writer.WriteLine("End();");
                            writer.WriteLine("throw;");
                        }

                        writer.WriteBlankLine();
                        writer.WriteLine("entering = initializers > 0 ? (this, initializers) : default;");
                        writer.WriteLine("return this;");
                    }

                    writer.WriteBlankLine();
                    writer.WriteLine($"public static T Initialized<T>({TypeNames.Of("System.Func")}<T> value) where T : allows ref struct");
                    using(writer.Block())
                    {
                        writer.WriteLine("var (held, left) = entering;");
                        writer.WriteLine("entering = default;");
                        writer.WriteLine("try");
                        using(writer.Block())
                        {
                            writer.WriteLine("var made = value();");
                            writer.WriteLine("entering = left > 1 ? (held, left - 1) : default;");
                            writer.WriteLine("return made;");
                        }

                        writer.WriteLine("catch");
                        using(writer.Block())
                        {
                            writer.WriteLine("held.End();");
                            writer.WriteLine("throw;");
                        }
                    }
                }
            }

            writer.WriteBlankLine();
            var construction = releasesConstruction ? $", {ConstructionLowering.Runtime()}.State? construction = null" : "";
            writer.WriteLine($"public static void Released<T>(T value{construction})");
            using(writer.Block())
            {
                if(releasesConstruction)
                {
                    var state = ConstructionLowering.Runtime() + ".State";
                    var name = ConstructionLowering.DropName("Drop");
                    var step = ConstructionLowering.DropName(DropInsertion.ReturnStep);
                    writer.WriteLine($"var flags = {TypeNames.Of("System.Reflection.BindingFlags")}.Instance | {TypeNames.Of("System.Reflection.BindingFlags")}.Public | {TypeNames.Of("System.Reflection.BindingFlags")}.NonPublic;");
                    writer.WriteLine($"if (construction is {{ }} state && value is not null && (value.GetType().GetMethod(\"{step}\", flags, [typeof({state})]) ?? value.GetType().GetMethod(\"{name}\", flags, [typeof({state})])) is {{ }} tracked)");
                    using(writer.Block())
                    {
                        writer.WriteLine($"Pending(tracked.Invoke(value, {TypeNames.Of("System.Reflection.BindingFlags")}.DoNotWrapExceptions, null, [state], null)).GetAwaiter().GetResult();");
                        writer.WriteLine("return;");
                    }
                }

                writer.WriteLine("ReleasedAsync(value).GetAwaiter().GetResult();");
            }

            var task = TypeNames.Of("System.Threading.Tasks.Task");
            writer.WriteBlankLine();
            writer.WriteLine($"public static {task} ReleasedAsync<T>(T value)");
            using(writer.Block())
            {
                writer.WriteLine($"var flags = {TypeNames.Of("System.Reflection.BindingFlags")}.Instance | {TypeNames.Of("System.Reflection.BindingFlags")}.Public | {TypeNames.Of("System.Reflection.BindingFlags")}.NonPublic;");
                writer.WriteLine("var type = value?.GetType();");
                writer.WriteLine($"return (type?.GetMethod(\"{DropInsertion.ReturnStep}\", flags, {TypeNames.Of("System.Type")}.EmptyTypes) ?? type?.GetMethod(\"Drop\", flags, {TypeNames.Of("System.Type")}.EmptyTypes)) is {{ }} drop");
                writer.WriteLine($"    ? Pending(drop.Invoke(value, {TypeNames.Of("System.Reflection.BindingFlags")}.DoNotWrapExceptions, null, null, null)) : {task}.CompletedTask;");
            }

            writer.WriteBlankLine();
            writer.WriteLine($"private static {task} Pending(object? returned)");
            using(writer.Block())
            {
                writer.WriteLine($"return returned is {TypeNames.Of("System.Threading.Tasks.ValueTask")} pending ? pending.AsTask() : returned as {task} ?? {task}.CompletedTask;");
            }
        }
    }

    internal sealed class Body : IDisposable
    {
        private readonly IDisposable? patterns = LocalNames.EnterPatterns();

        public void Dispose()
        {
            patterns?.Dispose();
            active = null;
            flags = null;
            lent = null;
            constructed = null;
            started = null;
            lending = null;
            renewed = null;
            apart = null;
            receivers = null;
            choices = null;
        }
    }

    private sealed class ScopeFlag(object owner) : IDisposable
    {
        public void Dispose()
        {
            _ = flags?.Remove(owner);
        }
    }

    // Every element is ended even when another's Drop throws. The last exception leaves, as it does from nested finally blocks.
    private static void EmitEndedEach(CSharpWriter writer, string method, string callback, string end)
    {
        var returned = callback == "System.Func" ? $", {TypeNames.Of("System.Threading.Tasks.Task")}" : "";
        var dispatch = TypeNames.Of("System.Runtime.ExceptionServices.ExceptionDispatchInfo");
        writer.WriteBlankLine();
        writer.WriteLine($"public static {method}<T>(T[] items, {TypeNames.Of(callback)}<T{returned}> end)");
        using(writer.Block())
        {
            writer.WriteLine($"{dispatch}? thrown = null;");
            writer.WriteLine("foreach (var item in items)");
            using(writer.Block())
            {
                writer.WriteLine($"try {{ {end} }}");
                writer.WriteLine($"catch ({TypeNames.Of("System.Exception")} exception) {{ thrown = {dispatch}.Capture(exception); }}");
            }

            writer.WriteBlankLine();
            writer.WriteLine("thrown?.Throw();");
        }
    }

    private static void EmitSelectedLoan(CSharpWriter writer, string cellType, string project)
    {
        var func = TypeNames.Of("System.Func");
        var action = TypeNames.Of("System.Action");
        writer.WriteBlankLine();
        writer.WriteLine($"public sealed class SelectedLoan<T>({cellType} cell, {func}<T> read = null!, {action} restore = null!)");
        using(writer.Block())
        {
            writer.WriteLine($"public static SelectedLoan<T> FromLocation<TSource>(LoanLocation<TSource> source, {project} project, {action}<LoanLocation<TSource>, {cellType}> store, bool defer)");
            using(writer.Block())
            {
                writer.WriteLine($"var cell = defer ? new {cellType}() : new {cellType}(project(source()));");
                writer.WriteLine("return new SelectedLoan<T>(cell, defer ? () => project(source()) : null!, () => store(source, cell));");
            }

            writer.WriteBlankLine();
            writer.WriteLine($"public {cellType} Hold(out SelectedLoan<T> held)");
            using(writer.Block())
            {
                writer.WriteLine("held = this;");
                writer.WriteLine("return cell;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public T Fill()");
            using(writer.Block())
            {
                writer.WriteLine("return read is null ? cell.Value : (cell.Value = read());");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public void Restore()");
            using(writer.Block())
            {
                writer.WriteLine("restore?.Invoke();");
            }
        }
    }

    private static void EmitAsyncRestoration(CSharpWriter writer, string task, bool returnsValue)
    {
        var generic = returnsValue ? "<T>" : "";
        writer.WriteBlankLine();
        writer.WriteLine($"public static async {task}{generic} Restoring{generic}({task}{generic} task, {TypeNames.Of("System.Action")} restore)");
        using(writer.Block())
        {
            writer.WriteLine("try");
            using(writer.Block())
            {
                writer.WriteLine(returnsValue ? "return await task.ConfigureAwait(false);" : "await task.ConfigureAwait(false);");
            }

            writer.WriteLine("finally");
            using(writer.Block())
            {
                writer.WriteLine("restore();");
            }
        }
    }
}