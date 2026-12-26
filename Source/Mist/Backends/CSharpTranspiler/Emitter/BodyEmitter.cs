using System.Globalization;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A <see cref="DiagnosticBag"/> travels with the writer because the binder parks sentinels deliberately, and writing one
/// out is what turns it into a user-facing problem. See <see cref="BackendDiagnostics.UnsupportedExpression"/>.
/// </summary>
internal static partial class BodyEmitter
{
    private const int AssignmentPrecedence = 0;

    private const int CoalescePrecedence = 1;

    internal const int RelationalPrecedence = 5;

    private const int SwitchPrecedence = 8;

    private const int PrefixPrecedence = 9;

    internal const int PostfixPrecedence = 10;

    private const int DisjunctionPrecedence = 1;

    private const int ConjunctionPrecedence = 2;

    private const int NegationPrecedence = 3;

    [field: ThreadStatic]
    internal static IMistType? EnclosingType { get; private set; }

    [field: ThreadStatic]
    internal static StructType? BodyWriter { get; private set; }

    public static void EmitBlock(Block block, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        EmitBlock(block, [], writer, diagnostics);
    }

    public static void EmitBlock(
        Block block, IEnumerable<string> parameterNames, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        using var emission = EmissionDiagnostics.Enter(diagnostics, block.Node);
        using var loans = borrowerAliases is null ? EnterBorrowedCarriers(null) : null;
        using var names = LocalNames.Enter(block, parameterNames);
        using var capturedReceivers = CapturedReceivers.Enter(block);
        using var lifetimes = LifetimeLowering.Enter(block);
        using var optionals = PlanSuspendedOptionals(block);
        using var reach = UnitHoisting.Enter(block);
        using var locals = EnterCaptureLocals(block);
        using var receivers = LocalReceiverReach.Enter(block, EnclosingType);
        using var stamps = RegisterStamps(block, writer);

        EmitRenewed(block, writer);
        suspendedOptionals?.EnterBlock(block, writer);
        EmitStatements(LocalFunctionPlacement.Ordered(block.Statements), 0, writer, diagnostics);
    }

    private static void EmitRenewed(object scope, CSharpWriter writer)
    {
        using var position = BeforeReading([scope]);
        foreach(var (temp, flag, type) in LifetimeLowering.Renewed(scope))
        {
            writer.WriteLine($"if ({flag})");

            using(writer.Block())
            {
                writer.WriteLine($"{flag} = false;");
                EmitRelease(temp, type, writer);
            }
        }
    }

    public static void EmitMethodBody(
        Method method, Block body, CSharpWriter writer, DiagnosticBag diagnostics, Func<Parameter, string>? spell = null,
        MemberType? owner = null, IEnumerable<string>? additionalParameterNames = null, bool capturesContext = false,
        ConstructorExit? constructorExit = null, string? construction = null)
    {
        if(owner is not null && RefStructMembers.Boxed(owner, method) is not null)
        {
            writer.WriteLine($"{UnreachedBody()};");
            return;
        }

        // Spike MIST-4560: off unless MIST_SPIKE_LOWERED_BODIES=1. An eligible body is lowered and printed whole; every
        // other body falls through to the emission below, unchanged.
        if(LoweredBodies.LoweredBodyPath.Enabled && LoweredBodies.LoweredBodyPath.TryEmit(method, body, writer, owner,
            plain: spell is null && additionalParameterNames is null && !capturesContext && constructorExit is null && construction is null))
        {
            return;
        }

        var previous = EnclosingType;
        var previousWriter = BodyWriter;
        var previousExit = activeConstructorExit;
        EnclosingType = owner ?? method.DeclaringType ?? previous;
        BodyWriter = method.DeclaringType is null ? previousWriter : method.DeclaringType as StructType;
        activeConstructorExit = constructorExit;
        try
        {
            using var call = EnterConstructionCall(construction);
            var receiver = construction is not null && ConstructionLowering.TracksReceiver(method) ? TemporaryName() : null;
            using var receiverScope = receiver is not null ? EnterConstructionReceiver(receiver) : null;
            if(receiver is not null)
            {
                writer.WriteLine($"var {receiver} = {construction}.Receiver;");
            }

            if(construction is not null)
            {
                ConstructionLowering.DeclareParameters(method, construction, writer);
            }
            else if(ConstructionLowering.ReceivesFromClr(method))
            {
                ConstructionLowering.DeclareReceived(method.ParametersList, ConstructionLowering.CallParameter, writer);
            }

            using var defaults = capturesContext ? null : DefaultWitnesses.UsingStored(method, EnclosingType);
            using var borrowedCarriers = EnterBorrowedCarriers(method);
            using var keys = capturesContext ? null : ContextKeyWitnesses.Entering(method);
            using var extension = method.DeclaringBlock is { } block ? ReceiverSpelling.EnterExtension(block) : null;
            using var receiverLambdas = LocalReceiverLambdas.Enter(method, body, EnclosingType);
            using var names = LocalNames.Enter(body, method.ParametersList.Select(parameter => parameter.Name)
                .Concat(method.ContextBindingsList.Select(binding => binding.Identifier))
                .Concat(additionalParameterNames ?? []), method);
            using var capturedReceivers = CapturedReceivers.Enter(body);
            var holder = owner is not ConcreteType concrete ? null
                : method is Constructor constructorMember && concrete.ConstructorsList.Contains(constructorMember) ? concrete
                : DropInsertion.StorageOwner(method, concrete);
            using var lifetimes = LifetimeLowering.Enter(body, method, holder);
            using var reach = UnitHoisting.Enter(body);
            using var handovers = EnterHandovers(method);
            var absorbed = method is Constructor { DeclaringType: StructType ancestor } && EnclosingType is StructType absorber
                && !ReferenceEquals(absorber, ancestor) && UnsafeReach.DerivesFrom(absorber, ancestor);
            var slotOwner = method.Modifiers.IsStatic || (method is Constructor && !absorbed) ? null : method.DeclaringType;
            using var slots = SlotReach.OfStructClosures(SlotReach.StructClosureSlots(slotOwner, body, EnclosingType as StructType), writer);
            var structReceiver = !capturesContext && !method.Modifiers.IsStatic && (method is not Constructor || absorbed) ? EnclosingType as StructType : null;
            using var factories = EnterFactoryCaptures(StructFactoryCaptures(body, structReceiver), writer);
            using var defaultCaptures = CaptureDefaults(StructDefaultCaptures(body, structReceiver), writer);
            EmitContextBindings(method, writer);
            if(method is Constructor constructor)
            {
                foreach(var field in LifetimeLowering.Active.ReplacementFields)
                {
                    _ = LifetimeLowering.Flag(field, field.Initializer is not null || constructor.ChainKind == ConstructorChainKind.This, writer);
                }
            }

            LocalNames.EmitOwnedParameterCells(method, spell, writer);
            var writeBacks = CapturedReceivers.EmitParameters(method, spell, writer);

            var asynchronous = AsyncPromotion.EmitsAsync(method);

            WithCleanupAwaits(asynchronous, body, () => EmitOwing(asynchronous, writer, owing =>
            {
                writeBacks.AddRange(Held(method, body, spell, holder, owing));
                EmitWrapped(writeBacks, 0, () => EmitBlock(body, owing, diagnostics), owing);
                foreach(var parameter in method.ParametersList)
                {
                    _ = replacedTasks?.Remove(parameter);
                }
            }));
        }
        finally
        {
            EnclosingType = previous;
            BodyWriter = previousWriter;
            activeConstructorExit = previousExit;
        }
    }

    public static string UnreachedBody()
    {
        return $"throw new {TypeNames.Of("System.Diagnostics.UnreachableException")}()";
    }

    public static void EmitSynchronousMethodBody(
        Method method, Block body, CSharpWriter writer, DiagnosticBag diagnostics, MemberType? owner = null, string? construction = null)
    {
        var enclosing = blockingAwaits;
        blockingAwaits = true;

        try
        {
            EmitMethodBody(method, body, writer, diagnostics, owner: owner, construction: construction);
        }
        finally
        {
            blockingAwaits = enclosing;
        }
    }

    /// <summary>
    /// An await inside a local function is a real one whatever encloses it -- a sync lambda included --
    /// because <see cref="AsyncPromotion"/> can make the function async on its own.
    /// </summary>
    public static void EmitLocalFunctionBody(
        LocalFunctionStatement function, Func<Parameter, string> spell, CSharpWriter writer, DiagnosticBag diagnostics, string? construction = null)
    {
        var enclosing = blockingAwaits;
        var enclosingReturns = returnsUnit;
        blockingAwaits = false;
        returnsUnit = false;

        try
        {
            EmitMethodBody(function.Function, function.Body, writer, diagnostics, spell, capturesContext: true, construction: construction);
        }
        finally
        {
            blockingAwaits = enclosing;
            returnsUnit = enclosingReturns;
        }
    }

    private static List<(string? Flag, string Release)> Held(
        Method method, Block body, Func<Parameter, string>? spell, ConcreteType? owner, CSharpWriter writer)
    {
        var held = new List<(string?, string)>();

        if(OwnedReceivers.Of(method) is var (self, type) && LifetimeLowering.Active.ReleaseOf(self) is not LifetimeRelease.None and var ending)
        {
            var flag = ending is LifetimeRelease.Guarded ? LifetimeLowering.Flag(self, owned: true, writer) : null;
            var name = self is LocalVariable extended ? LocalNames.Of(extended) : ReceiverSpelling.This;
            held.Add((flag, DropInsertion.EndChain(name, type, blockingAwaits, constructionReceiver)));
        }

        held.AddRange(DeclareReplacedParameters(method, body, writer));
        held.AddRange(HeldParameters(method.ParametersList, body, spell, writer));

        if(owner is not null)
        {
            foreach(var (storage, release) in Enumerable.Reverse(DropInsertion.ReleasedStorage(method, owner, LifetimeLowering.Active)))
            {
                var flag = release is LifetimeRelease.Guarded ? LifetimeLowering.Flag(storage.Member, owned: true, writer) : null;
                held.Add((flag, DropInsertion.StorageDrop(storage, constructionReceiver, AwaitsReleases)));
            }
        }

        return held;
    }

    private static IEnumerable<(string? Flag, string Release)> HeldParameters(
        IEnumerable<Parameter> parameters, object body, Func<Parameter, string>? spell, CSharpWriter writer)
    {
        foreach(var (parameter, release) in DropInsertion.ReleasedParameters(parameters, body, LifetimeLowering.Active))
        {
            var flag = release is LifetimeRelease.Guarded ? LifetimeLowering.EnterFlag(parameter, writer) : null;
            yield return (flag, LifetimeLowering.Active.TaskOf(parameter) is { } task
                ? TaskReleases.Held(slot(parameter), parameter.Type, task, !AwaitsReleases, mayHandOn: LifetimeLowering.Active.MayHandOn(parameter))
                : ConstructionLowering.Guard(parameter, slot(parameter), parameter.Type, blockingAwaits, awaitsDrop: AwaitsReleases));
        }

        string slot(Parameter parameter)
        {
            return CapturedReceivers.ParameterRead(parameter) ?? (LocalNames.ParameterCell(parameter) is { } cell
                ? $"{cell}.Value"
                : spell?.Invoke(parameter) ?? IdentifierSpelling.Of(parameter.Name));
        }
    }

    private static void EmitWrapped(
        IReadOnlyList<(string? Flag, string Release)> held, int index, Action body, CSharpWriter writer)
    {
        if(index >= held.Count)
        {
            body();
            return;
        }

        writer.WriteLine("try");

        using(writer.Block())
        {
            EmitWrapped(held, index + 1, body, writer);
        }

        writer.WriteLine("finally");

        using(writer.Block())
        {
            EmitGuarded(held[index].Flag, held[index].Release, writer);
        }
    }

    private static void EmitGuarded(string? flag, string release, CSharpWriter writer)
    {
        if(flag is null)
        {
            writer.WriteLine(release);
            return;
        }

        writer.WriteLine($"if ({flag})");

        using(writer.Block())
        {
            writer.WriteLine(release);
        }
    }

    /// <summary>
    /// A declaration that owns a droppable value at the end of the scope takes the rest of the block as the body of a try:
    /// the nesting releases in reverse declaration order, and a finally, unlike a trailing statement, survives a return or
    /// a throw.
    /// </summary>
    private static void EmitStatements(
        IReadOnlyList<Statement> statements, int index, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        using var between = BetweenStatements();
        if(AwaitsReleases)
        {
            EmitOwing(true, writer, owing => EmitEach(statements, index, owing, diagnostics));
        }
        else
        {
            EmitEach(statements, index, writer, diagnostics);
        }
    }

    private static void EmitEach(IReadOnlyList<Statement> statements, int index, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        for(var i = index; i < statements.Count; i++)
        {
            var enclosing = suspension;
            using var position = BeforeReading(statements.Skip(i + 1));
            var awaitFollows = statements[i] switch
            {
                LocalDeclarationStatement lease => AwaitPrecedesRead(lease, statements.Skip(i + 1), LifetimeLowering.Active.Tiers),
                ForStatement { Initializer: LocalDeclarationStatement lease } loop => AwaitFollows(loop, lease, LifetimeLowering.Active.Tiers),
                _ => false,
            };
            if(LifetimeLowering.LendToScope(statements[i], writer) is { Count: > 0 } receivers)
            {
                if(statements[i] is ForStatement)
                {
                    EmitWrapped(released(), 0, () => EmitStatements([statements[i]], 0, writer, diagnostics), writer);
                    EmitSettled(writer);
                    continue;
                }

                hoistFunctions(i);
                EmitWrapped(atExit(released), 0, () => emitFrom(i), writer);
                return;

                List<(string?, string)> released()
                {
                    return ScopeReleases(receivers);
                }
            }

            if(LifetimeLowering.Lend(statements[i], writer, awaitFollows) is { Count: > 0 } lent)
            {
                if(statements[i] is IfStatement or WhileStatement or ForStatement or ForEachStatement || EndsWithItsExpression(statements[i]))
                {
                    EmitWrapped(ending(), 0, () => EmitStatements([statements[i]], 0, writer, diagnostics), writer);
                    EmitSettled(writer);
                    continue;
                }

                hoistFunctions(i);
                EmitWrapped(atExit(ending), 0, () => emitFrom(i), writer);
                return;

                List<(string?, string)> ending()
                {
                    return ScopeReleases(lent);
                }
            }

            if(statements[i] is LocalDeclarationStatement declaration)
            {
                var later = Remainder(statements, i + 1);
                var release = LifetimeLowering.ReleaseOf(declaration, later, awaitFollows);
                var replaced = atExit(() => DeclareReplacedTasks(declaration, later, release, writer));
                if(release is not LifetimeRelease.None)
                {
                    string? guard;
                    using(Evaluating(declaration))
                    {
                        EmitRefReplays(declaration, writer);
                        guard = LifetimeLowering.Declare(declaration, release, writer, diagnostics, awaitFollows);
                    }

                    var ended = atExit(() => ReleaseLocal(declaration.Local, dropsResult: EndedValues.IsUnread(declaration, later), absentable: declaration.Initializer is null));
                    hoistFunctions(i);
                    EmitWrapped([.. replaced, (guard, ended)], 0, () =>
                    {
                        EmitRefReplays(declaration, writer, after: true);
                        EndInitializerLoans(declaration.Initializer, writer);
                        EmitSettled(writer);
                        emitFrom(i + 1, held: declaration.Local);
                    }, writer);
                    _ = replacedTasks?.Remove(declaration.Local);
                    return;
                }

                using(Evaluating(declaration))
                {
                    EmitStoredLocal(declaration, writer, diagnostics, awaitFollows, statements.Skip(i + 1));
                }

                EndInitializerLoans(declaration.Initializer, writer);
                EmitSettled(writer);
                if(replaced.Count > 0)
                {
                    hoistFunctions(i);
                    EmitWrapped(replaced, 0, () => emitFrom(i + 1), writer);
                    _ = replacedTasks?.Remove(declaration.Local);
                    return;
                }

                continue;
            }

            if(statements[i] is TupleDeconstructionStatement deconstruction)
            {
                var held = atExit(() => DeclareReplacedTargets(deconstruction, Remainder(statements, i + 1), writer));
                foreach(var target in deconstruction.Targets.Where(target => LifetimeLowering.Active.ReleaseOf(target) is not LifetimeRelease.None))
                {
                    held.Add((LifetimeLowering.Flag(target, owned: true, writer), atExit(() => ReleaseTarget(target, deconstruction, Remainder(statements, i + 1)))));
                }

                EmitStatement(deconstruction, writer, diagnostics);
                if(held.Count == 0)
                {
                    EndReadonlyArguments(deconstruction.Initializer, writer);
                    EmitSettled(writer);
                    continue;
                }

                hoistFunctions(i);
                EmitWrapped(held, 0, () =>
                {
                    EndReadonlyArguments(deconstruction.Initializer, writer);
                    EmitSettled(writer);
                    emitFrom(i + 1);
                }, writer);
                foreach(var target in deconstruction.Targets)
                {
                    _ = replacedTasks?.Remove(target);
                }

                return;
            }

            if(statements[i] is ExpressionStatement discarded
                && DropInsertion.IsDiscardedTask(discarded.Expression))
            {
                hoistFunctions(i);
                EmitDiscardedTask(discarded, discarded.Expression, () => emitFrom(i + 1), writer, diagnostics);
                return;
            }

            EmitStatement(statements[i], writer, diagnostics);
            if(statements[i] is WithBlockStatement scope)
            {
                EndLentValues(LentValues.Receivers(scope.Value), writer);
            }

            if(statements[i] is not (ReturnStatement or BreakStatement))
            {
                EmitSettled(writer);
            }

            void hoistFunctions(int last)
            {
                var needed = LocalFunctionPlacement.NeededThrough(statements, last);
                foreach(var function in needed)
                {
                    EmitStatement(function, writer, diagnostics);
                }

                statements = needed.Count == 0 ? statements : [.. statements.Where(statement => !needed.Contains(statement))];
            }

            T atExit<T>(Func<T> render)
            {
                using var exit = new SuspensionScope(enclosing);
                return render();
            }

            void emitFrom(int next, LocalVariable? held = null)
            {
                using var remaining = new SuspensionScope(enclosing with
                {
                    CrossesScope = enclosing.CrossesScope || (enclosing.HoldsLocations && held is not null && IsLocation(held)),
                });
                EmitStatements(statements, next, writer, diagnostics);
            }
        }
    }

    /// <summary>
    /// A task nobody kept still has to complete, so it is awaited at scope exit rather than left running. A sync context
    /// awaits a call where it stands, so it gets here only with a task it asked for, by the functor or a block, and
    /// <see cref="AsyncPromotion"/> lets it await.
    /// </summary>
    private static void EmitDiscardedTask(object scope, Expression discarded, Action rest, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var task = EndedValues.Owed(discarded);
        using var apart = EvaluateApart(task, writer, diagnostics);
        var name = TemporaryName();
        var (held, type) = (name, task.Type);

        if(scope is ExpressionStatement statement && EndedValues.Discard(task) is not DiscardedLifetime.Scope)
        {
            held = TemporaryName();
            type = ConditionalLowering.DeclareStarted(Operands.Unwrapped(task), name, writer);
            EmitStatement(statement, writer, diagnostics);
        }
        else
        {
            EmitPatternSequenced(scope, task, $"var {name} = ", writer, diagnostics);
        }

        writer.WriteLine("try");

        using(writer.Block())
        {
            rest();
        }

        writer.WriteLine("finally");

        using(writer.Block())
        {
            var release = DropInsertion.EndChain(held, type, blockingAwaits, dropsResult: EndedValues.OwesResult(task));
            writer.WriteLine(held == name ? release : $"if ({name} is {{ }} {held}) {{ {release} }}");
        }
    }

    private static void EmitRelease(string name, IMistType type, CSharpWriter writer)
    {
        writer.WriteLine(ReleasedAtScope(name, type));
    }

    private static string Released(string name, IMistType type)
    {
        return Released(name, type, AwaitsHeldDrop(type));
    }

    private static string ReleasedAtScope(string name, IMistType type)
    {
        return Released(name, type, AwaitsReleases);
    }

    private static string Released(string name, IMistType type, bool awaitsDrop)
    {
        if(LifetimeLowering.StartedAs(name) is var (held, owesResult, mayHandOn))
        {
            return TaskReleases.Held(name, type, held, blocking: !awaitsDrop, owesResult, mayHandOn: mayHandOn);
        }

        var state = LifetimeLowering.ConstructionOf(name);
        var release = DropInsertion.EndChain(name, type, blockingAwaits, state, awaitsDrop: awaitsDrop);
        return state is null ? release : $"if ({state}) {{ {release} }}";
    }

    private static IReadOnlyList<Statement> Remainder(IReadOnlyList<Statement> statements, int from)
    {
        var remainder = new List<Statement>(statements.Count - from);

        for(var i = from; i < statements.Count; i++)
        {
            remainder.Add(statements[i]);
        }

        return remainder;
    }

    internal static void EmitStatement(Statement statement, CSharpWriter writer, DiagnosticBag diagnostics, bool awaitFollows = false)
    {
        using var emission = EmissionDiagnostics.Enter(diagnostics);
        ShiftedPackElements.Refuse(statement, diagnostics);
        if(statement is LocalDeclarationStatement local)
        {
            EmitStoredLocal(local, writer, diagnostics, awaitFollows);
        }
        else if(((statement as ExpressionStatement)?.Expression ?? (statement as ReturnStatement)?.Value) is { } root)
        {
            EmitApart(root, () => EmitEvaluated(statement, writer, diagnostics), writer, diagnostics);
        }
        else
        {
            EmitEvaluated(statement, writer, diagnostics);
        }
    }

    private static void EmitEvaluated(Statement statement, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        using var position = Evaluating(statement);
        using var emitting = Emitting(statement);
        if(statement is not IfStatement)
        {
            EmitRefReplays(statement, writer);
        }

        DeclareKeptLocals(statement, writer);
        using var patterns = EnterStatementPatterns(statement, writer);
        using var evaluating = AtStatement(statement switch
        {
            ExpressionStatement expression => expression.Expression,
            RefRebindStatement rebind => rebind.Source,
            _ => null,
        }, writer, diagnostics);

        switch(statement)
        {
            case RefRebindStatement rebind:
                EmitRefRebind(rebind, writer, diagnostics);
                break;

            case ExpressionStatement { Expression: var call } when DropInsertion.CompletesConditionalTaskImmediately(call):
                EmitImmediateConditionalTask(call, writer, diagnostics);
                break;

            case ExpressionStatement { Expression: InvocationExpression conditional } when NeedsConditionalBranch(conditional):
                EmitConditionalBranch(conditional, writer, diagnostics);
                break;

            case ExpressionStatement exprStmt:
                {
                    using var hoisted = EmitHoisted(exprStmt.Expression, writer, diagnostics, discarded: true);

                    if(hoisted.Consumes(exprStmt.Expression))
                    {
                        break;
                    }

                    using var bound = BindAtStatement(exprStmt.Expression, writer, diagnostics);
                    EmitStatementCall(exprStmt.Expression, () =>
                    {
                        writer.Write(StatementLead(exprStmt.Expression));

                        if(DiscardedCombinator(exprStmt.Expression, diagnostics) is { } direct)
                        {
                            writer.Append(blockingAwaits ? $"{direct}.GetAwaiter().GetResult()" : $"await {direct}");
                        }
                        else
                        {
                            EmitDiscardedExpression(exprStmt.Expression, writer, diagnostics);
                        }

                        writer.Append(";");
                        writer.AppendLine();
                        if(exprStmt.Expression is SwapExpression swap)
                        {
                            LifetimeLowering.EmitSwappedFlags(swap, writer);
                        }
                    }, writer);
                    break;
                }

            case ReturnStatement returnStmt:
                EmitReturn(returnStmt, writer, diagnostics);
                break;

            case TupleDeconstructionStatement deconstruction:
                EmitDeconstruction(deconstruction, writer, diagnostics);
                break;

            case IfStatement ifStmt:
                EmitContained(ifStmt.ConditionBinds, writer, () => EmitIfOrOwning(ifStmt, writer, diagnostics));
                break;

            case WhileStatement whileStmt:
                EmitContained(whileStmt.ConditionBinds, writer, () => EmitWhileOrOwning(whileStmt, writer, diagnostics));
                break;

            case ForStatement forStmt:
                EmitFor(forStmt, writer, diagnostics);
                break;

            case ForEachStatement foreachStmt:
                EmitForEach(foreachStmt, writer, diagnostics);
                break;

            case BreakStatement:
                writer.WriteLine("break;");
                break;

            case WithBlockStatement withBlock:
                EmitWithBlock(withBlock, writer, diagnostics);
                break;

            case LocalFunctionStatement localFunction:
                LocalFunctionEmitter.Emit(localFunction, writer, diagnostics);
                break;

            case Block nestedBlock:
                using(writer.Block())
                {
                    EmitBlock(nestedBlock, writer, diagnostics);
                }

                break;

            case UnsupportedStatement unsupported:
                diagnostics.ReportAtNodeTyped(BackendDiagnostics.UnsupportedStatement, unsupported.Node, null);
                writer.WriteLine($"/* unsupported statement: {unsupported.Node.GetType().Name} */");
                break;

            default:
                EmissionDiagnostics.Report(diagnostics, "statement", statement.GetType().Name);
                writer.WriteLine($"/* unsupported statement: {statement.GetType().Name} */");
                break;
        }

        EmitRefReplays(statement, writer, after: true);
    }

    private static void EmitOperand(
        IReadOnlyList<Expression> operands, int position, Operator? declared, IReadOnlyList<IMistType>? closed, int precedence, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var operand = operands[position];
        var slot = closed?.ElementAtOrDefault(position) ?? declared?.ParametersList.ElementAtOrDefault(position)?.Type;
        var pinned = declared is { IsSupplied: false }
            ? RespelledOperands.Conversion(operands, position, declared, closed)
            : EnumClosings.IsStoredInPlace(operand.Type) ? ClrEnumNumber.Cast(operand.Type, slot) : null;

        if(!JoinsText(declared, slot) && EnteringChain(operand.Type, slot) is var (opening, closing))
        {
            writer.Append($"(({pinned ?? TypeNameEmitter.Emit(slot!)}){opening}");
            EmitSubExpression(operand, PrefixPrecedence, writer, diagnostics);
            writer.Append($"{closing})");
            return;
        }

        pinned ??= DynamicOperands.TypeInGeneric(operand);
        if(pinned is null && (declared is not { IsSupplied: false } || position >= declared.ParametersList.Count))
        {
            EmitSubExpression(operand, precedence, writer, diagnostics);
            return;
        }

        if(pinned is not null)
        {
            EmitPinnedArgument(operand, slot ?? operand.Type, pinned, writer, diagnostics);
            return;
        }

        if(EntersParameter(operand, slot!))
        {
            EmitEntering(operand, slot!, writer, diagnostics);
            return;
        }

        EmitSubExpression(operand, precedence, writer, diagnostics);
    }

    private static string Concatenated(Expression operand, int precedence, DiagnosticBag diagnostics)
    {
        return InvariantCulture.Joins(operand.Type)
            ? DynamicOperands.TypeInGeneric(operand) is { } typed ? $"(({typed}){RenderAt(operand, PrefixPrecedence, diagnostics)})" : RenderAt(operand, precedence, diagnostics)
            : InvariantCulture.Fixes(operand.Type)
            ? $"((object){RenderAt(operand, PrefixPrecedence, diagnostics)})"
            : InvariantCulture.Text(RenderAt(operand, PostfixPrecedence, diagnostics), operand.Type);
    }

    private static void EmitWitnesses(
        InvocationExpression invocation, CSharpWriter writer, DiagnosticBag diagnostics, bool afterReceiver = false,
        IMistType? carrierReceiver = null, IReadOnlyList<Parameter>? parameters = null)
    {
        var typeArguments = invocation.Receiver switch
        {
            MemberAccessExpression access => access.TypeArguments,
            MethodReferenceExpression reference => reference.TypeArguments,
            _ => [],
        };

        if(invocation.Method is not { } method)
        {
            return;
        }

        var receiverType = carrierReceiver ?? WitnessReceiver(invocation);
        var slots = CallSlotArguments(invocation, diagnostics);
        var (witnessed, closed) = QualifiedCall.Witnessed(method, Operands.ReceiverOf(invocation), invocation.DefaultClosing, receiverType);
        var witnesses = DefaultWitnesses.MethodArguments(witnessed, typeArguments, closed, invocation.ContextTypes, DynamicOperands.Dispatches(invocation),
            DefaultWitnesses.DefaultClosing(witnessed, (invocation.Receiver as MemberAccessExpression)?.Receiver.Type,
                ReferenceEquals(witnessed, method) ? invocation.DefaultClosing : null));
        var separator = afterReceiver ? ", " : "";

        if(slots.Count > 0)
        {
            writer.Append(separator + string.Join(", ", slots));
            separator = ", ";
        }

        if(witnesses.Count > 0)
        {
            foreach(var missing in witnesses.Where(witness => witness is null))
            {
                EmissionDiagnostics.Report(diagnostics, "default constraint witness", method.Name, invocation.Node);
            }

            writer.Append(separator + string.Join(", ", witnesses.Select(
                witness => witness ?? "/* unsupported: default constraint */")));
            separator = ", ";
        }

        if(HasArguments(invocation.Arguments, parameters ?? invocation.Parameters))
        {
            writer.Append(separator);
        }
    }

    internal static bool HasArguments(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters)
    {
        return (parameters is not null && FlattenedTupleSlot(parameters) is not null)
            || arguments.Any(argument => argument is not SpreadExpression spread || TupleWidth(spread.Operand.Type) is not 0);
    }

    /// <summary>
    /// A statement wrapped in a braced block when its condition introduced a pattern binding. C# scopes
    /// such a binding to the block CONTAINING the statement, where Mist scopes it to the branch the
    /// condition guards, so without the wrapper a name reused later in the same Mist scope collides
    /// (CS0136) against a binding Mist considers out of scope by then.
    /// </summary>
    private static void EmitContained(bool contain, CSharpWriter writer, Action emit)
    {
        if(!contain)
        {
            emit();
            return;
        }

        using(writer.Block())
        {
            emit();
        }
    }

    private static void EmitWhile(WhileStatement whileStmt, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(LifetimeLowering.OwedApart(whileStmt.Condition) is null && !FreshReceivers.Within(whileStmt.Condition).Any() && GuardChain.Split(whileStmt.Condition).Count == 1
            && UnitHoisting.Plan(whileStmt.Condition).IsEmpty)
        {
            writer.Write("while (");
            EmitExpression(whileStmt.Condition, writer, diagnostics);
            writer.Append(")");
            writer.AppendLine();

            using(writer.Block())
            {
                EmitMatchedBlock(whileStmt.Condition, whileStmt.Body, writer, diagnostics);
            }

            return;
        }

        writer.WriteLine("while (true)");
        using(writer.Block())
        {
            EmitRound(whileStmt.Condition, whileStmt.Body, () =>
            {
                EmitLoopTest(whileStmt.Condition, whileStmt.Body, writer, diagnostics);
                EmitBlock(whileStmt.Body, writer, diagnostics);
            }, writer);
        }
    }

    private static void EmitIf(IfStatement ifStmt, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        using var apart = EvaluateApart(ifStmt.Condition, writer, diagnostics, ifStmt.ThenBranch);
        if(apart is null && GuardChain.Split(ifStmt.Condition) is { Count: > 1 } guards)
        {
            GuardChain.EmitIf(ifStmt, guards, writer, diagnostics);
            return;
        }

        using var hoisted = EmitHoisted(ifStmt.Condition, writer, diagnostics);
        writer.Write("if (");
        EmitExpression(ifStmt.Condition, writer, diagnostics);
        writer.Append(")");
        writer.AppendLine();
        using(writer.Block())
        {
            EmitMatchedBlock(ifStmt.Condition, ifStmt.ThenBranch, writer, diagnostics);
        }

        if(ifStmt.ElseBranch is IfStatement bindingElseIf
            && (bindingElseIf.ConditionBinds || !UnitHoisting.Plan(bindingElseIf.Condition).IsEmpty || LocalNames.RefReplays(bindingElseIf, after: false).Any()
                || LifetimeLowering.Renewed(bindingElseIf).Count > 0 || LifetimeLowering.OwedApart(bindingElseIf.Condition) is not null))
        {
            writer.WriteLine("else");
            using(writer.Block())
            {
                EmitIfOrOwning(bindingElseIf, writer, diagnostics);
            }
        }
        else if(ifStmt.ElseBranch is IfStatement elseIf)
        {
            writer.Write("else ");
            EmitIfOrOwning(elseIf, writer, diagnostics);
        }
        else if(ifStmt.ElseBranch is Block elseBlock)
        {
            writer.WriteLine("else");
            using(writer.Block())
            {
                EmitBlock(elseBlock, writer, diagnostics);
            }
        }
    }

    private static void EmitLoop(ForStatement forStmt, bool initialized, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(ForLowering.Applies(forStmt, initialized))
        {
            ForLowering.Emit(forStmt, initialized, writer, diagnostics);
            return;
        }

        var initializer = initialized ? null : forStmt.Initializer;

        if(initializer is LocalDeclarationStatement declared)
        {
            DeclareKeptLocals(declared, writer);
            EvaluateAhead(declared.Captures, writer, diagnostics);
        }

        writer.Write("for (");

        if(initializer is LocalDeclarationStatement initDecl)
        {
            using var emitting = Emitting(initDecl);
            var typeName = TypeNameEmitter.Emit(initDecl.Local.Type);
            writer.Append($"{typeName} {LocalNames.Of(initDecl.Local)}");
            if(initDecl.Initializer is not null)
            {
                writer.Append(" = ");
                EmitEntering(initDecl.Initializer, initDecl.Local.Type, writer, diagnostics);
            }
        }
        else if(initializer is ExpressionStatement initExpr)
        {
            using var emitting = Emitting(initExpr);
            EmitStatementCall(initExpr.Expression, () =>
            {
                writer.Append(StatementLead(initExpr.Expression));
                EmitDiscardedExpression(initExpr.Expression, writer, diagnostics);
            }, writer, inline: true);
        }

        writer.Append("; ");

        var discard = (forStmt.Initializer as LocalDeclarationStatement)?.Local;
        if(discard is { IsDiscard: true })
        {
            writer.Append($"{LocalNames.Of(discard)} is var _");
            if(forStmt.Condition is not null)
            {
                writer.Append(" && (");
            }
        }

        if(forStmt.Condition is not null)
        {
            EmitExpression(forStmt.Condition, writer, diagnostics);
            if(discard is { IsDiscard: true })
            {
                writer.Append(")");
            }
        }

        writer.Append("; ");

        if(forStmt.Iterator is not null)
        {
            EmitStatementCall(forStmt.Iterator, () =>
            {
                writer.Append(StatementLead(forStmt.Iterator));
                EmitDiscardedExpression(forStmt.Iterator, writer, diagnostics);
            }, writer, inline: true);
        }

        writer.Append(")");
        writer.AppendLine();
        using(writer.Block())
        {
            EmitBlock(forStmt.Body, writer, diagnostics);
        }
    }

    [ThreadStatic]
    private static Expression? spelledEntry;

    internal static void EmitExpression(Expression expression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(!ReferenceEquals(expression, spelledEntry) && SlotPredicates.Entering(expression, expression.Type) is var (opening, closing))
        {
            var enclosing = spelledEntry;
            spelledEntry = expression;
            writer.Append(opening);
            EmitSubExpression(expression, PrefixPrecedence, writer, diagnostics);
            writer.Append(closing);
            spelledEntry = enclosing;
            return;
        }

        if(EmitConstructorStorage(expression, writer, diagnostics))
        {
            return;
        }

        using var patterns = LocalNames.EnterPatterns();
        if(BoundPart(expression, writer) || TryEmitEndingValue(expression, writer, diagnostics) || EmitOwnerRead(expression, writer, diagnostics))
        {
            return;
        }

        using var emission = EmissionDiagnostics.Enter(diagnostics, expression.Node);
        MissingPackElements.Refuse(expression, diagnostics);
        ShiftedPackElements.Refuse(expression, diagnostics);

        if(EmitEvaluatingCaptures(expression, writer, diagnostics))
        {
            return;
        }

        if(LifetimeLowering.Captured(expression) is { } receiver)
        {
            writer.Append($"{TypeNames.Of("MistOwnership")}.Present(");
            EmitExpression(expression, writer, diagnostics);
            writer.Append($", out var {receiver})");
            return;
        }

        if(LifetimeLowering.LentAt(expression) is var (temp, flag))
        {
            var payload = LifetimeLowering.Active.HoldsForAccessors(expression) && ConstructionLowering.MayHoldValue(expression.Type)
                ? ConstructionLowering.PayloadOf(expression.Type, temp) : null;
            writer.Append($"{TypeNames.Of("MistOwnership")}.{(payload is null ? "Taken" : "TakenReference")}({temp} = ");
            EmitHeldValue(expression, temp, writer, diagnostics);
            writer.Append(payload is null ? $", ref {flag})" : $", {payload}, ref {flag})");
            return;
        }

        EmitMarked(expression, writer, diagnostics);
    }

    private static void EmitMarked(Expression expression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var recorded = RecordsHandover(expression) is { } record ? $"{TaskCombinators.Member(record)}(" : "";
        writer.Append(recorded);
        var choice = LifetimeLowering.ChoiceAt(expression);
        if(choice is not null)
        {
            var type = expression is DefaultExpression or VoidLiteralExpression or LiteralExpression { Value: null }
                ? $"<{TypeNameEmitter.Emit(expression.Type)}>" : "";
            writer.Append($"{TypeNames.Of("MistOwnership")}.Selected{type}(");
        }

        // An implied receiver is handed on where the callee writes it, a method's name being no value to wrap.
        var marks = expression is MethodReferenceExpression ? [] : LifetimeLowering.MarksAfter(expression);
        LifetimeLowering.Open(marks, writer);
        var element = LastingReads.ElementType(expression);
        writer.Append(element is null ? "" : $"(new {element}[] {{ ");
        EmitUnmarked(expression, writer, diagnostics);
        writer.Append(element is null ? "" : " })[0]");
        LifetimeLowering.Close(marks, writer);
        if(choice is { } selected)
        {
            writer.Append($", ref {selected.Slot}, {selected.Index})");
        }

        writer.Append(recorded.Length == 0 ? "" : ")");
    }

    private static string HandedReceiver(Expression callee, string receiver)
    {
        var marks = LifetimeLowering.MarksAfter(callee);
        var handed = new CSharpWriter();
        LifetimeLowering.Open(marks, handed);
        handed.Append(receiver);
        LifetimeLowering.Close(marks, handed);
        return handed.ToString();
    }

    private static string RenderUnmarked(Expression expression, DiagnosticBag diagnostics)
    {
        var scratch = new CSharpWriter();
        EmitUnmarked(expression, scratch, diagnostics);
        return scratch.ToString();
    }

    private static void EmitUnmarked(Expression expression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(UnitHoisting.Substitution(expression) is { } substituted)
        {
            writer.Append(substituted);
            return;
        }

        using var lifetimes = EnterLifetimes(expression);

        if(QueriedValues.Enter(expression) is { } query)
        {
            using(query)
            {
                var written = new CSharpWriter();
                EmitUnmarked(expression, written, diagnostics);
                writer.Append(query.Around(written.ToString()));
            }

            return;
        }

        if(EmitAfterEmptySpreads(expression, writer, diagnostics))
        {
            return;
        }

        RefuseSuspendedWrite(expression, diagnostics);
        RefuseSuspendedReceiver(expression, diagnostics);
        RefuseSuspendedArgument(expression, diagnostics);
        using var viewed = ThroughAncestor(expression);

        if(!blockingAwaits && UnsafeReach.SuspendsWithinAccess(expression))
        {
            blockingAwaits = true;
            try
            {
                EmitUnmarked(expression, writer, diagnostics);
            }
            finally
            {
                blockingAwaits = false;
            }

            return;
        }

        if(blockingAwaits && AsyncPromotion.RequiresSpecialAwait(expression))
        {
            AsyncMemberPosition.Refuse(expression.Node, "a synchronous delegate or contract", diagnostics);
            writer.Append("default!");
            return;
        }

        if(AsyncOperatorEmitter.EmitUse(expression, writer, diagnostics))
        {
            return;
        }

        if(expression is InvocationExpression { Receiver: MemberAccessExpression { IsConditional: true } } conditional
            && (NeedsConditionalBranch(conditional) || UnitHoisting.RunsInline(conditional)))
        {
            EmitConditionalValue(conditional, writer, diagnostics);
            return;
        }

        if(!EmitRestoredAssociatedResult(expression, writer, diagnostics))
        {
            EmitUnmarkedValue(expression, writer, diagnostics);
        }
    }

    private static void EmitUnmarkedValue(Expression expression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(IsFlagChange(expression) || !CompletesPromoted(expression))
        {
            EmitUnchecked(expression, writer, diagnostics);
        }
        else if(blockingAwaits)
        {
            EmitDirect(expression, writer, diagnostics);
            writer.Append(".GetAwaiter().GetResult()");
        }
        else
        {
            EmitAwait(writer, operand => EmitDirect(expression, operand, diagnostics));
        }
    }

    /// <summary>
    /// Whether the expression calls a PROMOTED callee. Its task exists only in the emitted C#, so the
    /// model carries no await for it and <see cref="EmitExpression"/> writes one, blocking where
    /// <see cref="EmitTaskDrop"/> would. <see cref="GetPrecedence(Expression)"/> asks the same question,
    /// so an operator applied to the call parenthesizes an await the model cannot show it. See
    /// <see cref="AsyncPromotion"/>.
    /// </summary>
    private static bool CompletesPromoted(Expression expression)
    {
        return expression switch
        {
            _ when AsyncAccessors.IsUse(expression) || AsyncOperators.Applies(AsyncOperators.Called(expression)) => true,
            NewExpression creation => AsyncConstruction.Applies(creation.Constructor),
            InvocationExpression invocation => QualifiedCall.RunsPromoted(invocation.Method, Operands.ReceiverOf(invocation)),
            IndexExpression { Slice.Method: { } slice } => AsyncPromotion.IsPromoted(slice),
            _ => false,
        };
    }

    private static void EmitDirect(Expression expression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(EmitViewCopy(expression, writer, diagnostics))
        {
            return;
        }

        EmitDirectCore(expression, writer, diagnostics);
        if(expression is InvocationExpression call && ReturnedLoanCall(call) is not null)
        {
            writer.Append(".Value");
        }
    }

    private static void EmitDirectCore(Expression expression, CSharpWriter writer, DiagnosticBag diagnostics, bool nativeSetter = false)
    {
        if(expression is InvocationExpression query && ConstructionLowering.IsWrittenTwice(query))
        {
            EmitQueryPerExecutor(query, writer, diagnostics);
            return;
        }

        if(!nativeSetter && AsyncAccessorEmitter.EmitUse(expression, writer, diagnostics))
        {
            return;
        }

        if(EmitStaticDispatch(expression, writer, diagnostics) || EmitTupleCopy(expression, writer, diagnostics))
        {
            return;
        }

        if(expression is InvocationExpression call && EmitAsyncRestoringCall(call, writer, diagnostics))
        {
            return;
        }

        EmitDirectValue(expression, writer, diagnostics);
    }

    private static void EmitDirectValue(Expression expression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        switch(expression)
        {
            case ResultIdentityExpression identity:
                EmitExpression(identity.Operand, writer, diagnostics);
                break;

            case ResultConstructionExpression construction:
                ResultLowering.EmitConstruction(construction, writer, diagnostics);
                break;

            // The operand is already the task; the suppression only kept the sync context from awaiting it.
            case AsyncExpression { IsLift: false } suppression:
                EmitExpression(suppression.Operand, writer, diagnostics);
                break;

            case AsyncExpression lift:
                var needsAwait = AsyncLifts.NeedsAwait(lift.Operand);
                if(TryEmitConstructionLift(lift, needsAwait, writer, diagnostics))
                {
                    break;
                }

                writer.Append(needsAwait
                    ? $"{TypeNames.Of("System.Threading.Tasks.Task")}.Run(async () => "
                    : $"{TypeNames.Of("System.Threading.Tasks.Task")}.Run{TaskProjection.RunArgument(lift.Type)}(() => ");
                var enclosingBlocking = blockingAwaits;
                blockingAwaits = false;
                try
                {
                    using(Emitting(lift.Operand))
                    {
                        if(!EmitScopedLift(lift, constructs: false, writer, diagnostics))
                        {
                            EmitExpression(lift.Operand, writer, diagnostics);
                        }
                    }
                }
                finally
                {
                    blockingAwaits = enclosingBlocking;
                }

                writer.Append(")");
                break;

            // A sync lambda cannot be made async, the position it fills having fixed its delegate type, so a wait inside one
            // blocks, which is safe only because nothing installs a synchronization context. A value task is constructed
            // from the task because ValueTask has no Run of its own.
            case AsyncBlockExpression asyncBlock:
                var awaits = !blockingAwaits && AsyncPromotion.EmitsAsync(asyncBlock);
                writer.Append(asyncBlock.IsValueTask ? $"new {TypeNameEmitter.Emit(asyncBlock.Type)}(" : "");
                writer.Append($"{TypeNames.Of("System.Threading.Tasks.Task")}.Run{(awaits ? "" : TaskProjection.RunArgument(asyncBlock.Type))}({(awaits ? "async " : "")}() =>");
                writer.AppendLine();

                using(writer.Block())
                {
                    WithCleanupAwaits(awaits, asyncBlock.Body, () => EmitOwing(awaits, writer, owing => EmitReturningUnit(false, asyncBlock.Body, owing, diagnostics)));
                }

                writer.Append(asyncBlock.IsValueTask ? "))" : ")");
                break;

            case CloneExpression clone:
                EmitClone(clone, writer, diagnostics);
                break;

            case InvocationExpression filling when ClrOutEnums.Unsettled(filling) is { Count: > 0 } filled:
                writer.Append(ClrOutEnums.Settling(filled, () => RenderUnmarked(filling, diagnostics)));
                break;

            case InvocationExpression when TaskResult.Dropped(expression) is { } task:
                EmitTaskDrop(task, writer, diagnostics);
                break;

            case InvocationExpression caught when ClrCatch.Is(caught.Method):
                ClrCatchEmitter.Emit(caught, writer, diagnostics);
                break;

            case InvocationExpression { Type: ConstructedType { TypeArguments: [var element, var capacity] }, Arguments: [var sourceArray] } resize
                when BorrowedElements.IsRelocation(resize.Method) && SlotValue(capacity, diagnostics) is { } lengthValue:
                EmitRelocation(resize, element, lengthValue, sourceArray, writer, diagnostics);
                break;

            case InvocationExpression respelled when IntrinsicCalls.Respells(respelled.Method):
                {
                    var access = respelled.Receiver as MemberAccessExpression;

                    writer.Append(IntrinsicCalls.Rewrite(
                        respelled.Method!,
                        access is null ? null : RenderAt(access.Receiver, PostfixPrecedence, diagnostics),
                        StoredLists.IsMember(respelled.Method) ? StoredLists.Receiver(access?.Receiver) : access?.Receiver.Type,
                        [.. respelled.Arguments.Select(argument => RenderAt(argument, PostfixPrecedence, diagnostics))],
                        access is { IsConditional: true }));
                    break;
                }

            case InvocationExpression { Method: { IsSupplied: true } unsupplied } missing
                when !IntrinsicSupply.Supplies(unsupplied):
                ReportMissingIntrinsic(DiagnosticSnapshot.Symbol(unsupplied, IntrinsicSupply.Describe(unsupplied)), missing.Node, writer, diagnostics);
                break;

            case InvocationExpression losing when AsyncStructReceiver.LosesWrites(losing) && !SuppliesStorageForm(losing):
                AsyncStructReceiver.RefuseDefault(losing.Method!, losing.Node, diagnostics);
                writer.Append("default!");
                break;

            case InvocationExpression held when LosesHeldStorage(held):
                AsyncStructReceiver.RefuseHeld(held.Method!, held.Node, diagnostics);
                writer.Append("default!");
                break;

            case InvocationExpression located when AsyncStructReceiver.NeedsCell(QualifiedCall.Callee(located)) || SuppliesStorageForm(located) || CellDefaults.Called(located) is not null:
                EmitAsyncStructCall(located, writer, diagnostics);
                break;

            case InvocationExpression sibling when IsBlockSibling(sibling):
                EmitSiblingCall(sibling, writer, diagnostics);
                break;

            case InvocationExpression { Receiver: MemberAccessExpression { IsConditional: false } extended } extension
                when ExtensionCalls.Carrier(extension.Method) is { } carrier:
                EmitCarrierCall(extension, extended, carrier, writer, diagnostics);
                break;

            case InvocationExpression { Receiver: MemberAccessExpression { IsConditional: false } formatted } formatting
                when InvariantCulture.FormatsItself(formatting.Method):
                writer.Append(InvariantCulture.ObjectText(RenderAt(formatted.Receiver, PostfixPrecedence, diagnostics), formatted.Receiver.Type));
                break;

            case InvocationExpression { Receiver: MemberAccessExpression { IsConditional: true } conditioned } conditionalFormatting
                when InvariantCulture.FormatsItself(conditionalFormatting.Method) && !InvariantCulture.FixesPresent(conditioned.Receiver.Type):
                writer.Append(InvariantCulture.ConditionalText(RenderAt(conditioned.Receiver, PostfixPrecedence, diagnostics), conditioned.Receiver.Type));
                break;

            case InvocationExpression invocation:
                if(UnsafeReach.Call(invocation, receiver => RenderAt(receiver, PostfixPrecedence, diagnostics)) is { } reached)
                {
                    writer.Append(reached.Open);
                    if(UnsafeReach.PassesWitnesses(invocation))
                    {
                        EmitWitnesses(invocation, writer, diagnostics, afterReceiver: true);
                    }

                    EmitArguments(invocation.Arguments, invocation.Parameters, invocation.ParameterTypes, writer, diagnostics, invocation.Method);
                    writer.Append(reached.Close);
                    break;
                }

                EmitCallWithBindings(invocation, () => EmitCall(invocation, writer, diagnostics), writer, diagnostics);
                break;

            case MemberAccessExpression read when InlinedVariant(read) is { Value: { } inlined }:
                writer.Append($"(({TypeNameEmitter.Emit(EnumClosings.Underlying(read.Type)!)})(");
                EmitUnderlying(inlined, EnumClosings.Underlying(read.Type), writer, diagnostics);
                writer.Append("))");
                break;

            case MemberAccessExpression read when(DemandedVariant(read) ?? AwaitedVariant(read)) is { } made:
                writer.Append(made);
                break;

            case MemberAccessExpression when EmitRelayedAccess(expression, writer, diagnostics):
                break;

            case MemberAccessExpression memberAccess:
                EmitMemberAccess(
                    memberAccess, (memberAccess.TypeArguments, null), writer, diagnostics,
                    memberAccess.Member is PropertyResult { Property: var accessed } ? QualifiedCall.Name(QualifiedCall.Receiver(memberAccess.Receiver), accessed) : null,
                    QualifiedCall.ThroughConstraint(memberAccess.Receiver.Type, (memberAccess.Member as PropertyResult)?.Property));
                break;

            case ExtensionPropertyAccessExpression closedProperty when ExtensionPropertyCalls.Getter(closedProperty) is { } getter:
                EmitExpression(getter, writer, diagnostics);
                break;

            // Named on the carrier rather than written as dot-notation, which is what the extension
            // METHOD case relies on. That is not available here: `get_IsEmpty` is a name the user
            // never wrote, so C#'s own extension lookup has nothing to find.
            case ExtensionPropertyAccessExpression extensionProperty:
                var propertyCarrier = TypeNames.Of(extensionProperty.Block?.NamespaceName ?? "", extensionProperty.CarrierName);
                writer.Append($"{propertyCarrier}.get_{extensionProperty.Property.Name}(");
                if(!extensionProperty.Property.Modifiers.IsStatic)
                {
                    _ = EmitReceiverEntering(extensionProperty.Receiver, extensionProperty.Block?.ResolvedReceiverType, writer, diagnostics);
                }

                writer.Append(")");
                break;

            case CoalesceExpression coalesce:
                EmitCoalesce(coalesce, writer, diagnostics);
                break;

            case BinaryExpression binary when BitwiseOperators.IsBinary(binary.OperatorKind):
                writer.Append(RenderBitwise(binary, diagnostics));
                break;

            case BinaryExpression binary when CarriedOperator.Applies(binary):
                writer.Append(CarriedOperator.Call(binary, diagnostics));
                break;

            case BinaryExpression binary
                when AnonymousEquality.Applies(binary.OperatorKind, binary.Left.Type, binary.Right.Type):
                writer.Append(AnonymousEquality.Call(
                    binary.OperatorKind,
                    Render(binary.Left, diagnostics),
                    Render(binary.Right, diagnostics)));
                break;

            case BinaryExpression binary when EnumObjects.Compares(binary):
                writer.Append(EnumObjects.Comparison(binary, Render(binary.Left, diagnostics), Render(binary.Right, diagnostics)));
                break;

            case BinaryExpression concatenation when InvariantCulture.Concatenates(concatenation):
                writer.Append(
                    $"{Concatenated(concatenation.Left, GetPrecedence(concatenation.OperatorKind), diagnostics)} + "
                    + Concatenated(concatenation.Right, GetPrecedence(concatenation.OperatorKind) + 1, diagnostics));
                break;

            case BinaryExpression { Operator: null or { IsSupplied: true } } comparison
                when EmitNumberComparison(comparison, writer, diagnostics):
                break;

            case BinaryExpression division when ConstantArithmetic.DividesByZero(division):
                writer.Append(DividedByZero(division, diagnostics));
                break;

            // Every binary operator Mist has is left-associative, so a right operand of the same precedence is
            // one the source parenthesized: `a - (b - c)` written bare is `(a - b) - c`.
            case BinaryExpression binary when NarrowArithmetic.Promotes(binary.Type):
                writer.Append(NarrowArithmetic.Spell(
                    binary.Type,
                    RenderOperation(binary, diagnostics)));
                break;

            case BinaryExpression binary when RespelledOperands.Result(binary) is { } spelling:
                writer.Append($"(({spelling})({RenderOperation(binary, diagnostics)}))");
                break;

            case BinaryExpression { OperatorKind: BinaryOperatorKind.LogicalAnd or BinaryOperatorKind.LogicalOr, Operator: null or { IsSupplied: true } } chain
                when DynamicOperands.Is(chain.Left) || DynamicOperands.Is(chain.Right):
                EmitCondition(chain.Left, GetPrecedence(chain.OperatorKind), writer, diagnostics);
                writer.Append($" {MapBinaryOperator(chain.OperatorKind)} ");
                EmitCondition(chain.Right, GetPrecedence(chain.OperatorKind) + 1, writer, diagnostics);
                break;

            case BinaryExpression binary:
                EmitOperand([binary.Left, binary.Right], 0, binary.Operator, binary.ParameterTypes, GetPrecedence(binary.OperatorKind), writer, diagnostics);
                writer.Append($" {MapBinaryOperator(binary.OperatorKind)} ");
                EmitOperand([binary.Left, binary.Right], 1, binary.Operator, binary.ParameterTypes, GetPrecedence(binary.OperatorKind) + 1, writer, diagnostics);
                break;

            case UnaryExpression { OperatorKind: UnaryOperatorKind.BitwiseNot } complemented:
                writer.Append(RenderComplement(complemented, diagnostics));
                break;

            case UnaryExpression unary when CarriedOperator.Applies(unary):
                writer.Append(CarriedOperator.Call(unary, diagnostics));
                break;

            case UnaryExpression unary when NarrowArithmetic.Promotes(unary.Type):
                writer.Append(NarrowArithmetic.Spell(
                    unary.Type, Prefixed(unary.OperatorKind, RenderAt(unary.Operand, PrefixPrecedence, diagnostics))));
                break;

            case UnaryExpression unary:
                writer.Append(Prefixed(
                    unary.OperatorKind, RenderOperand([unary.Operand], 0, unary.Operator, unary.ParameterTypes, PrefixPrecedence, diagnostics)));
                break;

            case IsPatternExpression or AsExpression when QueriedTest(expression, diagnostics) is { } queried:
                writer.Append(queried);
                break;

            case IsPatternExpression isPattern:
                EmitPatternTest(isPattern, writer, diagnostics);
                break;

            case SwitchExpression switchExpression:
                EmitSwitch(switchExpression, writer, diagnostics);
                break;

            case CastExpression { Operator: null } cast when PackedCasts.Packed(TypeNameEmitter.Closed(cast.Operand.Type), TypeNameEmitter.Closed(cast.TargetType)) is not null:
                writer.Append(PackedCast(cast, diagnostics));
                break;

            case CastExpression { Operator: { } called, IsConditional: false } cast when CastLowering.ByLocation(called):
                writer.Append(LocationConversionCall(called, cast, diagnostics));
                break;

            // A cast TO regex constructs rather than converts: the CLR type has no operator from
            // string, the conversion being Mist's own.
            case CastExpression toRegex when RegexLowering.Is(toRegex.Type):
                writer.Append(RegexLowering.Construct(Render(toRegex.Operand, diagnostics)));
                break;

            case CastExpression { Operator: { } called } toString when CastLowering.ReadsPattern(called, toString.ParameterType):
                writer.Append(CastLowering.Pattern(Render(toString.Operand, diagnostics)));
                break;

            // A conversion that replaced a `?.Clone()` keeps that access's short-circuit: C# lifts a
            // user-defined operator only over a nullable value type, so an absent reference operand
            // would otherwise be handed to the operator instead of answering absence. The lift is
            // written only where it spells differently from the result, which is where the operand
            // is a value type and the branches would have no common type.
            case CastExpression { IsConditional: true } lifted:
                {
                    var present = $"__converted{lifted.Node.Span.Start}";
                    var target = TypeNameEmitter.Emit(lifted.TargetType);
                    var result = TypeNameEmitter.Emit(lifted.Type);
                    var converted = $"({target})({present})";

                    writer.Append(
                        $"({Render(lifted.Operand, diagnostics)} is {{ }} {present} ? "
                        + (string.Equals(TypeNameEmitter.EmitUnannotated(lifted.Type), target, StringComparison.Ordinal) ? converted : $"({result})({converted})")
                        + " : null)");
                }

                break;

            case CastExpression { ParameterType: null, Operand: not TupleLiteralExpression { UnionEntry: not null } } cast
                when HasErasedUnionEntry(cast.Operand, cast.Type):
                writer.Append(Evaluating([.. cast.Captures.Where(Evaluates)], cast, cast.Operand,
                    () => RenderExplicitUnionEntry(cast.Operand, cast.Type, diagnostics), diagnostics));
                break;

            case CastExpression { ParameterType: null, Operator: null, IsConditional: false } cast when EntersSpelled(cast.Operand, cast.Type):
                writer.Append(Evaluating([.. cast.Captures.Where(Evaluates)], cast, cast.Operand,
                    () => RenderExplicitUnionEntry(cast.Operand, cast.Type, diagnostics), diagnostics));
                break;

            case CastExpression { Operator: null, IsConditional: false } cast when IsDecomposed(cast.Operand, cast.Type):
                writer.Append(Evaluating([.. cast.Captures.Where(Evaluates)], cast, cast.Operand,
                    () => $"(({TypeNameEmitter.Emit(cast.Type)}){RenderDecomposed(cast.Operand, cast.Type, diagnostics)})", diagnostics));
                break;

            case CastExpression { ParameterType: null, Operand: not TupleLiteralExpression { UnionEntry: not null } } cast
                when UnionEntry.Factory(cast.Operand.Type, cast.Type) is { } entry && EnteringBase(cast.Operand.Type, cast.Type) is null:
                writer.Append($"{entry}({Render(cast.Operand, diagnostics)})");
                break;

            case CastExpression cast when OperatorMethods.Applies(cast.Operator):
                writer.Append(ConversionCall(cast, diagnostics));
                break;

            case CastExpression { Operator: null, IsConditional: false } cast when TrackedBoxTarget(cast.Operand, cast.Type) is { } boxed:
                writer.Append(Evaluating([.. cast.Captures.Where(Evaluates)], cast, cast.Operand,
                    () => RenderTrackedBox(cast.Operand, boxed, diagnostics), diagnostics));
                break;

            case CastExpression { Operator: null } cast when EnteringBase(cast.Operand.Type, cast.Type) is var (opening, closing):
                writer.Append(Evaluating([.. cast.Captures.Where(Evaluates)], cast, cast.Operand,
                    () => $"{opening}{RenderAt(cast.Operand, PrefixPrecedence, diagnostics)}{closing}", diagnostics));
                break;

            case CastExpression { Operator: null } cast when EnumClosings.CopyParameter(cast.Operand.Type, cast.TargetType) is { } source:
                writer.Append(OperatorChains.Copy(source, cast.TargetType, CastLowering.Argument(cast, Render(cast.Operand, diagnostics))));
                break;

            case CastExpression cast when PackedEnumNumberEmitter.Cast(cast, diagnostics) is { } packedEnumNumber:
                writer.Append(packedEnumNumber);
                break;

            case CastExpression { LookupParameterType: not null } lookup
                when ClrEnumNumber.Has(lookup.TargetType) && EnumClosings.Declared(lookup.TargetType) is { IsFlags: false }:
                writer.Append(Evaluating([.. lookup.Captures.Where(Evaluates)], lookup, lookup.Operand,
                    () => CastLowering.ClrEnumLookup(lookup, LentOperand(lookup.Operator, lookup.Operand, diagnostics)), diagnostics));
                break;

            case CastExpression cast:
                // The operand is parenthesized whatever it is. Parentheses written in source bind the
                // expression inside them and reach the model as nothing, so `(double)(a / b)` arrives as
                // a cast of a division, which C# would read back bare as a division of a cast; and C#
                // reads `(Kelvin)-a` as a subtraction unless the type is a keyword. An operand whose type
                // parameter reaches one a restated default released converts through `object`, as it does
                // when it enters implicitly: C# knows no conversion from it to the closed type.
                writer.Append(Evaluating([.. cast.Captures.Where(Evaluates)], cast, cast.Operand,
                    () =>
                    {
                        var (operand, entered) = Converted(cast.Operator, cast.Operand, cast.ParameterType, () => LentOperand(cast.Operator, cast.Operand, diagnostics), diagnostics);
                        var argument = CastLowering.Argument(cast, operand, entered);
                        return ViewConversions.Leave(cast.Operator, cast.Type, cast.ParameterType, argument) ?? CoincidingConversions.Call(cast.Operator, cast.Type, cast.OperatorClosing, argument)
                            ?? $"(({TypeNameEmitter.Emit(cast.Type)}){(cast.Operator is null && ReleasedEntering(cast.Operand, cast.Type) is not null ? "(object)" : "")}({argument}))";
                    }, diagnostics));
                break;

            case ImplicitConversionExpression { Operator: { } called } conversion when CastLowering.ByLocation(called):
                writer.Append(CastLowering.Widen(conversion,
                    CastLowering.LocationCall(called, conversion.Operand, conversion.ParameterType, conversion.Type, conversion.OperatorClosing, diagnostics)));
                break;

            case ImplicitConversionExpression conversion:
                {
                    var (operand, entered) = Converted(conversion.Operator, conversion.Operand, conversion.ParameterType,
                        () => LentOperand(conversion.Operator, conversion.Operand, diagnostics), diagnostics);
                    writer.Append(CastLowering.Implicit(conversion, operand, diagnostics, entered));
                }

                break;

            case AsExpression asExpression:
                EmitAs(asExpression, writer, diagnostics);
                break;

            case AssignmentExpression { IsCoalescing: true } assignment when IsClosedPresent(assignment.Target.Type):
                writer.Append("_ = ");
                EmitExpression(assignment.Target, writer, diagnostics);
                break;

            case AssignmentExpression assignment
                when ReachedAssignment(assignment, diagnostics) is { } written:
                writer.Append(written);
                break;

            case AssignmentExpression assignment when UnsafeReach.StoredLater(assignment, diagnostics) is { } storedLater:
                writer.Append(storedLater);
                break;

            case AssignmentExpression or CompoundAssignmentExpression or IndexExpression when SuspendedHiddenAccess(expression, diagnostics) is { } suspended:
                writer.Append(suspended);
                break;

            case CompoundAssignmentExpression compound when PackedWrite(compound.Target, null, compound, diagnostics) is { } update:
                writer.Append(update);
                break;

            case AssignmentExpression assignment when PackedWrite(assignment.Target, assignment.Value, null, diagnostics) is { } write:
                writer.Append(write);
                break;

            case CompoundAssignmentExpression compound:
                writer.Append(CompoundAssignment(compound, diagnostics));
                break;

            case SwapExpression swap:
                EmitSwap(swap, writer, diagnostics);
                break;

            case ReplaceExpression replace:
                EmitReplace(replace, writer, diagnostics);
                break;

            case AssignmentExpression assignment when EmitConstructionAssignment(assignment, writer, diagnostics):
                break;

            case AssignmentExpression assignment when LifetimeLowering.Active.Replaces(assignment, out var oldOwner):
                EmitReplacingAssignment(assignment, oldOwner, writer, diagnostics);
                break;

            case AssignmentExpression assignment when UnsafeReach.ConditionalAssignment(assignment, diagnostics) is { } selected:
                writer.Append(selected);
                break;

            case AssignmentExpression assignment when EmitPlaceStore(assignment, writer, diagnostics) || EmitConfinedStore(assignment, writer, diagnostics):
                break;

            case AssignmentExpression { IsCoalescing: false, Target: IndexExpression { Indexer: { } element } stored } assignment
                when element.DeclaringType is ConcreteType { IsTargetStored: true } && StoredLists.OwnedElement(stored.Receiver.Type) is not null:
                EmitListStore(assignment, stored, writer, diagnostics);
                break;

            case AssignmentExpression assignment:
                if(EmitCapturedRebind(assignment, writer, diagnostics) || EmitTaskReplacement(assignment, writer, diagnostics))
                {
                    break;
                }

                if(assignment.Target is LocalReferenceExpression assigned)
                {
                    writer.Append(LocalSlot(assigned.Local));
                }
                else
                {
                    using var element = assignment.Target is MemberAccessExpression { Member: PropertyResult }
                        ? Locating(assignment.Target)
                        : LocatingElement(assignment.Target);
                    using var storing = UnsafeReach.Storing(assignment.Target);
                    EmitExpression(assignment.Target, writer, diagnostics);
                }

                writer.Append(assignment.IsCoalescing ? " ??= " : " = ");
                if(EmitTypedForBinder(assignment, writer, diagnostics))
                {
                    break;
                }

                EmitEntering(assignment.Value, assignment.IsCoalescing ? OptionalUnion.InnerType(assignment.Target.Type) ?? assignment.Target.Type : assignment.Target.Type, writer, diagnostics);
                break;

            case IndexExpression { Slice.Method: { } slicing } index when AsyncStructReceiver.NeedsCell(slicing):
                AsyncLentLocations.Refuse(slicing, index.Node, "the implicit slice call cannot supply a receiver cell", diagnostics);
                writer.Append("default!");
                break;

            case IndexExpression elementAccess
                when UnsafeReach.Index(elementAccess, RenderReached(elementAccess, diagnostics)) is { } reachedIndex:
                writer.Append(reachedIndex);
                break;

            case IndexExpression elementAccess when Based(elementAccess) is var indexed && (indexed is not null || CountsByClosing(elementAccess)):
                EmitReachedIndex(elementAccess, indexed, writer, diagnostics);
                break;

            case IndexExpression when EmitRelayedAccess(expression, writer, diagnostics):
                break;

            case IndexExpression elementAccess:
                ReportUnreachedSlice(elementAccess.Slice, elementAccess.Receiver.Type, elementAccess.Node, diagnostics);

                if(!EmitHiddenIndexReceiver(elementAccess, writer, diagnostics) && !EmitLentElementReceiver(elementAccess, writer, diagnostics))
                {
                    using var inPlace = LocatingValue(elementAccess.Receiver);
                    EmitTypedReceiver(elementAccess.Receiver, writer, diagnostics);
                }

                writer.Append("[");

                if(OverloadNames.Marker(elementAccess.Indexer) is { } indexMarker)
                {
                    writer.Append($"{OverloadNames.MarkerArgument(indexMarker)}, ");
                }

                EmitIndexPosition(elementAccess, writer, diagnostics);
                writer.Append(CopiesElement(elementAccess) && !IsLocated(elementAccess) ? $"].{SlotBases.Copy}" : "]");
                break;

            case RangeExpression range:
                if(range.Start is { } rangeStart)
                {
                    EmitSubExpression(rangeStart, PrefixPrecedence, writer, diagnostics);
                }

                writer.Append("..");

                if(range.End is { } rangeEnd)
                {
                    EmitSubExpression(rangeEnd, PrefixPrecedence, writer, diagnostics);
                }

                break;

            case ArrayCreationExpression arrayCreation when ConstructionLowering.Carries(TypeNameEmitter.Closed(arrayCreation.ElementType)):
                writer.Append($"{ConstructionLowering.Runtime()}.ArrayDefault(");
                EmitStorage("new", arrayCreation.ElementType, arrayCreation.Size, writer, diagnostics);
                writer.Append(")");
                break;

            case ArrayCreationExpression arrayCreation:
                EmitStorage("new", arrayCreation.ElementType, arrayCreation.Size, writer, diagnostics);
                break;

            case StackallocExpression allocation:
                EmitStorage("stackalloc", allocation.ElementType, allocation.Size, writer, diagnostics);
                break;

            case ArrayLiteralExpression arrayLiteral when ConstructionLowering.Carries(TypeNameEmitter.Closed(arrayLiteral.ElementType)):
                EmitConstructedArray(arrayLiteral, writer, diagnostics);
                break;

            case ArrayLiteralExpression arrayLiteral:
                // Emitted with an explicit element type rather than as a C# collection
                // expression so the target type is never required at the use site. An element that is or
                // holds an ANONYMOUS value is the exception it cannot be: C# has no name for that type, so the
                // only spelling is the implicit one, which reads the element type back off the elements.
                var inferred = AnonymousReach.Mentions(arrayLiteral.ElementType);
                writer.Append(inferred
                    ? "new[]"
                    : $"new {TypeNameEmitter.Emit(arrayLiteral.ElementType)}[]");
                writer.Append(arrayLiteral.Elements.Count == 0 ? " { }" : " { ");
                EmitList.Separated(arrayLiteral.Elements, ", ", writer, element => EmitArgumentHandoff(
                    element, arrayLiteral.ElementType, "", () =>
                    {
                        using var spelled = inferred ? SpellingSlots(element) : null;
                        EmitArrayElement(element, arrayLiteral.ElementType, writer, diagnostics);
                    }, writer));

                if(arrayLiteral.Elements.Count > 0)
                {
                    writer.Append(" }");
                }

                break;

            case FlagsLiteralExpression flags:
                EmitFlagsLiteral(flags, writer, diagnostics);
                break;

            case FlagReadExpression flag:
                EmitFlagRead(flag, writer, diagnostics);
                break;

            case TupleLiteralExpression tupleLiteral:
                EmitTupleLiteral(tupleLiteral, writer, diagnostics,
                    tupleLiteral.ContextualSlots ?? (enteringTuple is { } entering && ReferenceEquals(entering.Literal, tupleLiteral)
                        ? entering.Slots
                        : null));
                break;

            case AnonymousObjectExpression anonymous:
                EmitAnonymousObject(anonymous, writer, diagnostics);
                break;

            case LambdaExpression lambda:
                EmitLambda(lambda, writer, diagnostics);
                break;

            case InterpolatedStringExpression interpolated:
                writer.Append(InterpolationEmitter.Emit(interpolated, hole => RenderHole(hole, diagnostics)));
                break;

            // Outside an argument list a spread stands for the whole value: `Item... = values...` moves one tuple to
            // another of the same shape.
            case SpreadExpression spread:
                EmitExpression(spread.Operand, writer, diagnostics);
                break;

            case SpreadSourceExpression source:
                writer.Append(KeepSpreadSource(source, source.Operand, diagnostics));
                break;

            case SpreadSourceReadExpression read:
                writer.Append(KeptSpreadSource(read.Source));
                break;

            case TypeReferenceExpression typeRef:
                writer.Append(
                    PackValues.Read(typeRef.ReferencedType)
                        ?? AbstractDispatch.CopiedSlot(typeRef.ReferencedType, diagnostics)
                        ?? DependentCarrierNames.ValueRead(typeRef.ReferencedType)
                        ?? TypeNameEmitter.EmitNamed(typeRef.ReferencedType));
                break;

            case MethodReferenceExpression methodRef:
                EmitMethodReference(methodRef, writer);
                break;

            case FunctionReferenceExpression group when RememberConstructionGroup(group, writer, diagnostics):
                break;

            case FunctionReferenceExpression evaluating when sequenced?.Contains(evaluating) != true && evaluating.Captures.Any(Evaluates):
                writer.Append(Evaluating(
                    [.. evaluating.Captures.Where(Evaluates)], evaluating, evaluating.Receiver ?? evaluating,
                    () => $"(({TypeNameEmitter.Emit(evaluating.Type)})({Render(evaluating, diagnostics)}))", diagnostics, fresh: true));
                break;

            case FunctionReferenceExpression functionRef
                when !AsyncLentLocations.NeedsLocationArgument(functionRef.Method) && UnsafeReach.Function(functionRef, operand => RenderAt(operand, PostfixPrecedence, diagnostics)) is { } reachedFunction:
                writer.Append(reachedFunction);
                break;

            case FunctionReferenceExpression functionRef when EmitCapturedMethodGroup(functionRef, writer, diagnostics):
                break;

            case FunctionReferenceExpression respelledGroup when RespelledGroups.Applies(respelledGroup):
                writer.Append(RespelledGroups.Lambda(
                    respelledGroup,
                    respelledGroup.Receiver is { } groupReceiver && !respelledGroup.Method.Modifiers.IsStatic ? Render(groupReceiver, diagnostics) : null,
                    diagnostics));
                break;

            case FunctionReferenceExpression { Method.Modifiers.IsStatic: true } lending when ConstructionLowering.LentElement(lending) is not null:
                writer.Append($"{ConstructionLowering.Runtime()}.{FunctionName(lending)}");
                break;

            case FunctionReferenceExpression functionRef:
                var qualifiedGroup = false;
                if(CopiedStaticReceiver(functionRef.Method, functionRef.Receiver) is { } copiedReceiver)
                {
                    writer.Append(TypeNameEmitter.Emit(copiedReceiver) + ".");
                }
                else if(functionRef.Receiver is { } functionTarget
                    && !functionRef.Method.Modifiers.IsStatic
                    && (QualifiedCall.ThroughSelectedDefault(functionTarget.Type, functionRef.Method, functionRef.DefaultClosing, target: functionTarget)
                        ?? HiddenSlot.Closing(functionRef)
                        ?? HiddenBaseCall.ReceiverType(functionTarget, functionRef.Method)
                        ?? NativeDefaultCall.ReceiverType(functionTarget.Type, functionRef.Method, spellsQualified: true)) is { } baseTarget)
                {
                    writer.Append($"(({TypeNameEmitter.Emit(baseTarget)})");
                    EmitSubExpression(functionTarget, PrefixPrecedence, writer, diagnostics);
                    writer.Append(").");
                }
                else if(functionRef.Receiver is { } reachedTarget && Based(functionRef) is { } reachedFunction)
                {
                    EmitReachReceiver(reachedTarget, reachedFunction, writer, diagnostics, methodGroup: true);
                    writer.Append(".");

                    if(BaseMembers.Owner(reachedFunction) is null)
                    {
                        writer.Append(SlotBases.Forwarder((MemberType)reachedFunction.Closing.Definition, reachedFunction.Member)
                            + EmitTypeArguments(functionRef.TypeArguments, functionRef.Method.TypeParametersList));
                        break;
                    }
                }
                else if(functionRef.Receiver is { } closingTarget
                    && QualifiedCall.Through(functionRef.Receiver is ThisExpression ? ImplicitReceiver : closingTarget.Type, functionRef.Method, closingTarget, functionRef.ReceiverPath) is { } closingOwner)
                {
                    qualifiedGroup = true;
                    writer.Append($"(({TypeNameEmitter.Emit(closingOwner)})");
                    EmitSubExpression(closingTarget, PrefixPrecedence, writer, diagnostics);
                    writer.Append(").");
                }
                else if(functionRef.Receiver is { } view && !functionRef.Method.Modifiers.IsStatic && TypeNameEmitter.Emit(view.Type) == "dynamic")
                {
                    writer.Append(RespelledGroups.Lambda(functionRef, Render(view, diagnostics), diagnostics));
                    break;
                }
                else if(functionRef.Receiver is { } plainTarget)
                {
                    EmitExpression(plainTarget, writer, diagnostics);
                    writer.Append(".");
                }
                else if(ImplicitReceiver is { } functionOwner
                    && !functionRef.Method.Modifiers.IsStatic
                    && (QualifiedCall.ThroughSelectedDefault(functionOwner, functionRef.Method, functionRef.DefaultClosing, ImplicitWriter)
                        ?? HiddenBaseCall.ReceiverType(functionOwner, functionRef.Method)
                        ?? NativeDefaultCall.ReceiverType(functionOwner, functionRef.Method, spellsQualified: true)) is { } functionBase)
                {
                    writer.Append($"(({TypeNameEmitter.Emit(functionBase)}){ReceiverSpelling.This}).");
                }
                else if(QualifiedCall.Through(ImplicitReceiver, functionRef.Method) is { } closingOwnerForGroup)
                {
                    qualifiedGroup = true;
                    writer.Append($"(({TypeNameEmitter.Emit(closingOwnerForGroup)}){ReceiverSpelling.This}).");
                }
                else
                {
                    writer.Append(ReceiverSpelling.Qualifier(functionRef.Method.DeclaringType, functionRef.Method.Modifiers.IsStatic, functionRef.Method.Name));
                }

                writer.Append(FunctionName(functionRef, qualifiedGroup));
                break;

            case MethodGroupExpression methodGroup:
                diagnostics.ReportAtNodeTyped(
                    BackendDiagnostics.MethodGroupReachedEmission, methodGroup.Node, null, new NameValue(methodGroup.MemberName));
                writer.Append($"/* unresolved method group: {methodGroup.MemberName} */");
                break;

            case LocalReferenceExpression localRef when IsLocated(localRef):
                writer.Append(LocalPlace(localRef));
                break;

            case LocalReferenceExpression localRef:
                writer.Append(LocalRead(localRef));
                break;

            case ThisExpression self:
                writer.Append(ReferenceEquals(self, ancestral) ? $"(({TypeNameEmitter.Emit(self.Type)}){ReceiverSpelling.This})" : ReceiverSpelling.This);
                break;

            case FieldReferenceExpression { Through: not null } or PropertyReferenceExpression { Through: not null }:
                EmitExpression(WrittenStatic.Of(expression), writer, diagnostics);
                break;

            case FieldReferenceExpression fieldRef:
                writer.Append(
                    UnsafeReach.Implicit(fieldRef)
                    ?? HeldStorage(fieldRef.Field, null, diagnostics)
                    ?? AbsorbedStorage.Place(fieldRef.Field)
                    ?? FieldReceiver.Of(StoredField.Of(fieldRef.Field)) + StoredField.Name(fieldRef.Field));
                break;
            case PropertyReferenceExpression projected when ProjectedValueAccess.Declaring(projected) is { } declaring:
                writer.Append(ProjectedValue(declaring, projected.Property.ProjectedParameter, diagnostics)
                    ?? $"{TypeNameEmitter.Emit(declaring)}.{DependentCarrierNames.ValuePropertyName(projected.Property.ProjectedParameter!)}");
                break;

            case PropertyReferenceExpression keyedRef when ClosingProperties.Access(keyedRef.Property, null, EnclosingType, diagnostics) is { } keyedAccess:
                writer.Append(ReceiverSpelling.This + keyedAccess);
                break;

            case PropertyReferenceExpression propertyRef:
                writer.Append(
                    UnsafeReach.Implicit(propertyRef)
                    ?? HeldStorage(propertyRef.Property, null, diagnostics)
                    ?? AbsorbedStorage.Place(propertyRef.Property)
                    ?? (QualifiedCall.Name(ImplicitReceiver, propertyRef.Property, writer: ImplicitWriter) is { } answering
                        ? $"{ReceiverSpelling.This}.{answering}"
                        : ReceiverSpelling.Qualifier(propertyRef.Property.DeclaringType, propertyRef.Property.Modifiers.IsStatic, propertyRef.Property.Name) + IdentifierSpelling.Of(propertyRef.Property.Name)));
                break;
            case BackingFieldReferenceExpression backing:
                var storage = BackingStorage.DeclaredField(backing.Property);
                writer.Append(AbsorbedStorage.Declared(backing.Property) is { } absorbed ? absorbed
                    : storage is not null && ReceiverSpelling.QualifiesBackingStorage
                    ? ReceiverSpelling.Qualifier(backing.Property.DeclaringType, backing.Property.Modifiers.IsStatic, backing.Property.Name) + storage
                    : storage ?? "field");
                break;

            case NewExpression newExpression:
                EmitNew(newExpression, writer, diagnostics);
                break;

            case LiteralExpression literal:
                writer.Append(EmitLiteral(literal));
                break;

            case VoidLiteralExpression voidLiteral:
                writer.Append(
                    voidLiteral.Reading == VoidReading.Absence && OptionalUnion.IsOptional(TypeNameEmitter.Closed(voidLiteral.Type))
                        ? SlotOptionals.Empty(TypeNameEmitter.Closed(voidLiteral.Type))
                        : $"{TypeNames.Of("Standard.Void")}.Instance");
                break;

            case RegexLiteralExpression regexLiteral:
                writer.Append(RegexLowering.Construct(RegexLowering.Quote(regexLiteral.Pattern)));
                break;


            case TypeLiteralExpression typeLiteral:
                if(RoutedTypeValue(TypeNameEmitter.Closed(typeLiteral.ReferencedType)) is { } routed)
                {
                    diagnostics.ReportAtNodeTyped(
                        BackendDiagnostics.TypeValueOfValueRoutedClosing, typeLiteral.Node, null,
                        DiagnosticSnapshot.Type(typeLiteral.ReferencedType), new NameValue(routed.Name));
                }

                writer.Append($"typeof({TypeNameEmitter.EmitUnannotated(typeLiteral.ReferencedType)})");
                break;

            case DefaultExpression @default when DefaultSynthesis.Expression(@default.Type) is { } value:
                writer.Append(value);
                break;

            default:
                // Written though it is invalid C#, so the emitted file stays readable for whoever is diagnosing the gap. A
                // sentinel's own type says only that it is a sentinel, so its AST node names the construct.
                var unsupportedKind = expression is UnresolvedExpression
                    ? expression.Node.GetType().Name
                    : expression.GetType().Name
                    ;

                diagnostics.ReportAtNodeTyped(BackendDiagnostics.UnsupportedExpression, expression.Node, null);
                writer.Append($"/* unsupported: {unsupportedKind} */");
                break;
        }
    }

    /// <summary>
    /// The default of a type as C# text, or null where it is a constructed value, which
    /// <see cref="DefaultSynthesis.Expression"/> builds: that of a class or struct, or of a wider union with void, which
    /// enters its carrier. An optional defaults to absence rather than to a defaulted inner value, since absence exists
    /// for every inner type.
    /// </summary>
    internal static string? EmitTypeDefault(IMistType type)
    {
        if(OptionalUnion.IsOptional(type))
        {
            return SlotOptionals.Empty(TypeNameEmitter.Closed(type));
        }

        if(type is not ConcreteType { IsSupplied: true })
        {
            return null;
        }

        // Mist's string default is the empty string where C#'s is null; every other intrinsic's default agrees with C#'s.
        return type switch
        {
            { FullyQualifiedName: var name } when name == WellKnownTypes.String.FullyQualifiedName => "\"\"",
            ConcreteType { CloneSource: { } source } when source.FullyQualifiedName == WellKnownTypes.String.FullyQualifiedName
                => $"new {TypeNameEmitter.Emit(type)}(\"\")",
            _ => $"default({TypeNameEmitter.Emit(type)})",
        };
    }

    private static void EmitCall(
        InvocationExpression invocation, CSharpWriter writer, DiagnosticBag diagnostics,
        bool returnsConstruction = false, string? referenceConstruction = null)
    {
        LifetimeLowering.Capture(invocation);
        if(EmitLocalReceiverLambdaCall(invocation, writer, diagnostics, returnsConstruction)
            || TryEmitConstructionDelegateCall(invocation, writer, diagnostics, returnsConstruction))
        {
            return;
        }

        if(EmitAsyncSlotReceiverCall(invocation, writer, diagnostics))
        {
            return;
        }

        referenceConstruction ??= invocation.Method is { } made && TracksConstructionCall(invocation, made) ? OwnerCall(invocation) : null;
        var tracksTask = invocation.Method is { } producer && TracksConstructionCall(invocation, producer)
            && AsyncPromotion.EmitsAsync(producer) && ConstructionLowering.TracksReturn(producer);
        var capturesResult = returnsConstruction || tracksTask;
        var receiverConstruction = invocation.Method is { } instance && ConstructionLowering.TracksReceiver(instance)
            ? ReceiverConstruction(invocation, diagnostics) : null;
        using var pairedReceiver = receiverConstruction is null
            ? BindConstructionReceiver(invocation, diagnostics, out receiverConstruction) : null;
        var construction = referenceConstruction ?? (invocation.Method is { } called && TracksConstructionCall(invocation, called)
            && (capturesResult || receiverConstruction is not null || ConstructionLowering.TracksAbstractReceiver(called)
                || called.ParametersList.Any(parameter => ConstructionLowering.TracksProjectedParameter(parameter) || ConstructionLowering.TracksOwnerArgument(parameter))
                || (ConstructionLowering.TracksParameters(called)
                && ConstructionLowering.States(invocation.Arguments)))
            ? TemporaryName() : null);
        var existingCall = capturesResult || referenceConstruction is not null;
        using var entered = referenceConstruction is null ? EnterCall(construction, writer) : null;
        if(capturesResult)
        {
            var runtime = ConstructionLowering.Runtime();
            writer.Append($"{runtime}.{(tracksTask ? "Track" : "Result")}({BeginCall(construction!)}, ");
        }

        string? marker = null;
        UnknownLocationRelay? relay = null;
        var awaitFollows = invocation.Arguments.Any(ContainsAwait);
        var lendSelectedReceiver = LendsInPlace(invocation)
            && (invocation.Receiver is not MemberAccessExpression lent || !ContainsAwait(lent.Receiver) || LendsCalledReceiver(invocation));

        if(invocation.Method is { } local && ConstructionLowering.TracksLocalFunction(local))
        {
            EmitConstructionLocalCall(invocation, local, construction, existingCall, writer, diagnostics);
            writer.Append(capturesResult ? "))" : ")");
            return;
        }

        var constrained = construction is not null && EmitConstrainedConstructionCallee(invocation, writer, diagnostics);
        var access = invocation.Receiver as MemberAccessExpression;
        var ending = StoredLists.Ending(invocation.Method, StoredLists.Receiver(access?.Receiver));
        var lentElement = access is null ? null : ConstructionLowering.LentElement(invocation);
        if(constrained)
        {
            writer.Append(", ");
        }
        else if(ending is { } stored)
        {
            var conditional = access is { IsConditional: true };
            EmitListReceiver(stored.Storage, access?.Receiver, conditional, writer, diagnostics);
            writer.Append($"{(conditional ? "?." : ".")}{invocation.Method!.Name}");
        }
        else if(lentElement is not null)
        {
            EmitLendingCallee(invocation, access!, writer, diagnostics);
        }
        else if(EnumObjects.Exchange(invocation) is { } exchange)
        {
            var filled = invocation.Receiver is MemberAccessExpression { TypeArguments: { Count: > 0 } written } ? $"<{TypeNameEmitter.Emit(written[0])}>" : "";
            writer.Append($"{exchange}{filled}");
        }
        else if(invocation.Receiver is MemberAccessExpression copied
            && CopiedStaticReceiver(invocation.Method, copied.Receiver) is { } copiedReceiver)
        {
            EmitMemberAccess(copied, ExtensionBlockEmitter.CallTypeArguments(invocation.Method, copied.TypeArguments),
                writer, diagnostics, CollidingName(invocation.Method, copiedReceiver, copied.Receiver), copiedReceiver, staticReceiver: true);
        }
        else if(EmitViewedExtension(invocation, writer, diagnostics) is { } viewed)
        {
            marker = viewed;
        }
        else if(invocation.Receiver is MemberAccessExpression extended
            && (ConvertedReceivers.Of(invocation.Method, extended.Receiver.Type) ?? DynamicOperands.ExtendedAs(invocation.Method, extended.Receiver)) is { } taken)
        {
            EmitMemberAccess(extended, ExtensionBlockEmitter.CallTypeArguments(invocation.Method, extended.TypeArguments), writer, diagnostics, receiverAs: taken);
        }
        else if(DynamicOperands.NamesReceiver(invocation) && invocation.Receiver is MemberAccessExpression named)
        {
            EmitMemberAccess(named, ExtensionBlockEmitter.CallTypeArguments(invocation.Method, named.TypeArguments), writer, diagnostics, receiverAs: named.Receiver.Type, namesReceiver: true);
        }
        else if(invocation.Receiver is MemberAccessExpression based && Based(invocation) is { } reach)
        {
            EmitReachedCallee(invocation, based, reach, writer, diagnostics);
            marker = BaseMembers.MarkerArgument(reach);
        }
        else if((relay = EmitRelayedCallee(invocation, lendSelectedReceiver, awaitFollows, writer, diagnostics)) is not null)
        {
            marker = UnknownLocationRelays.StatedArguments(relay, invocation);
        }
        else if(invocation.Receiver is MemberAccessExpression selectedCallee
            && QualifiedCall.ThroughSelectedDefault(selectedCallee.Receiver.Type, invocation.Method, invocation.DefaultClosing, target: selectedCallee.Receiver) is { } selectedClosing)
        {
            EmitMemberAccess(selectedCallee, ExtensionBlockEmitter.CallTypeArguments(invocation.Method, selectedCallee.TypeArguments),
                writer, diagnostics, OvertakenDefaults.Name(selectedCallee.Receiver.Type, invocation.Method, selectedClosing)
                    ?? CollidingName(invocation.Method, selectedClosing, selectedCallee.Receiver, throughClosing: true), selectedClosing,
                invocation.Method?.Modifiers.IsStatic == true);
        }
        else if(EmitHiddenCallee(invocation, writer, diagnostics))
        {
            constrained = true;
        }
        else if(invocation.Receiver is MemberAccessExpression hiddenCallee
            && (HiddenSlot.Closing(invocation) ?? HiddenBaseCall.ReceiverType(hiddenCallee.Receiver, invocation.Method)
                ?? NativeDefaultCall.ReceiverType(hiddenCallee.Receiver.Type, invocation.Method)) is { } baseType)
        {
            EmitMemberAccess(hiddenCallee,
                ExtensionBlockEmitter.CallTypeArguments(invocation.Method, hiddenCallee.TypeArguments),
                writer, diagnostics,
                QualifiedCall.PlainName(QualifiedCall.Receiver(hiddenCallee.Receiver), invocation.Method) ?? CollidingName(invocation.Method, baseType, hiddenCallee.Receiver), baseType,
                invocation.Method?.Modifiers.IsStatic == true);
        }
        else if(invocation.Receiver is MemberAccessExpression throughClosing
            && QualifiedCall.Through(QualifiedCall.Receiver(throughClosing.Receiver), invocation.Method, throughClosing.Receiver, invocation.ReceiverPath) is { } closing)
        {
            EmitMemberAccess(throughClosing, ExtensionBlockEmitter.CallTypeArguments(invocation.Method, throughClosing.TypeArguments),
                writer, diagnostics, OverloadNames.Of(invocation.Method) ?? ViewSlots.CallName(invocation.Method, closing) ?? invocation.Method!.Name, closing);
        }
        else if(invocation.Receiver is MemberAccessExpression qualified
            && QualifiedCall.Name(QualifiedCall.Receiver(qualified.Receiver), invocation.Method, invocation.DefaultClosing, target: qualified.Receiver, path: invocation.ReceiverPath) is { } hidden)
        {
            EmitMemberAccess(qualified, ExtensionBlockEmitter.CallTypeArguments(invocation.Method, qualified.TypeArguments), writer, diagnostics, hidden,
                lendSelectedReceiver: lendSelectedReceiver, awaitFollows: awaitFollows);
        }
        else if(invocation.Receiver is MemberAccessExpression callee
            && (callee.TypeArguments is { Count: > 0 } || (invocation.Method is { } extension && UnionSpecialization.BlockCopyParameters(extension) is not null)
                || CollidingName(invocation.Method, callee.Receiver.Type, callee.Receiver) is not null
                || (lendSelectedReceiver && (awaitFollows || SelectsLocation(callee.Receiver)))))
        {
            // Only the invocation knows which overload the type arguments fill, and a dependent slot is spelled by its carrier
            // rather than by its domain.
            EmitMemberAccess(
                callee, ExtensionBlockEmitter.CallTypeArguments(invocation.Method, callee.TypeArguments), writer, diagnostics,
                CollidingName(invocation.Method, callee.Receiver.Type, callee.Receiver), lendSelectedReceiver: lendSelectedReceiver, awaitFollows: awaitFollows);
        }
        else if(invocation.Receiver is LambdaExpression invoked)
        {
            writer.Append($"(({TypeNameEmitter.Emit(invoked.Type)})(");
            EmitLambda(invoked, writer, diagnostics);
            writer.Append("))");
        }
        else
        {
            EmitSubExpression(invocation.Receiver, PostfixPrecedence, writer, diagnostics);
        }

        if(!constrained)
        {
            writer.Append("(");
        }

        if(marker is not null)
        {
            writer.Append(marker);
        }

        if(construction is not null)
        {
            writer.Append(ConstructionCallArgument(construction, existingCall));
            if(receiverConstruction is not null)
            {
                writer.Append($".WithReceiver({ConstructionLowering.Runtime()}.State.Share(ref {receiverConstruction}))");
            }
        }

        EmitWitnesses(invocation, writer, diagnostics, afterReceiver: marker is not null || construction is not null || constrained);
        EmitArguments(invocation.Arguments, invocation.Parameters, invocation.ParameterTypes, writer, diagnostics, invocation.Method, construction,
            relay: relay, receiver: (invocation.Receiver as MemberAccessExpression)?.Receiver);
        if(ending is { Release: var release })
        {
            writer.Append(invocation.Arguments.Count == 0 ? release : $", {release}");
        }

        writer.Append(lentElement is not null && ConstructionLowering.MarksElements(invocation) && ConstructionLowering.HoldsPayload(lentElement) ? ", static union => union.Payload" : "");
        writer.Append(capturesResult ? "))" : ")");
        writer.Append(relay is null ? "" : UnknownReturns.Closing(relay.Returned));
    }

    private static void EmitAnonymousObject(
        AnonymousObjectExpression anonymous, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var names = anonymous.AnonymousType.MemberNames;

        writer.Append("new { ");

        for(var i = 0; i < anonymous.Values.Count; i++)
        {
            if(i > 0)
            {
                writer.Append(", ");
            }

            writer.Append($"{IdentifierSpelling.Of(names[i])} = ");
            var value = anonymous.Values[i];
            using var untyped = WithoutTarget(value);
            var cast = Typed(value, value.Type);
            writer.Append(cast?.Opening ?? "");
            EmitExpression(value, writer, diagnostics);
            writer.Append(cast?.Closing ?? "");
        }

        writer.Append(" }");
    }

    // An element typed by the tuple it initializes (TupleLiteralSlots) enters that element type, as its own initializer would.
    private static IMistType? Retyped(TupleLiteralExpression tupleLiteral, int i)
    {
        return tupleLiteral.Type is ITupleType { ElementTypes: var elements } && !ReferenceEquals(tupleLiteral.Elements[i].Type, elements[i])
            ? elements[i]
            : null;
    }

    private static void EmitIsPattern(
        IsPatternExpression isPattern, Pattern pattern, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var held = isPattern.Scrutinee.Type;
        var optionalBoxed = IsOptionalBoxedStruct(held);
        var copyBindings = (optionalBoxed || IsBoxedStruct(held)) && ReadsPatternMembers(pattern);
        var copyOptional = optionalBoxed && copyBindings;
        using var subject = Subject(held, copyOptional);
        var owned = Evaluated(isPattern.Pattern);

        if(TypeNameEmitter.Closed(held) is UnionType union && !OptionalUnion.IsOptional(union) && !HeldUnions.Decides(pattern, held))
        {
            EmitUnionNarrowing(isPattern, pattern, union, owned, writer, diagnostics);
            return;
        }

        if(EnumVariantTested(pattern) is { } variant)
        {
            EmitVariantComparison(isPattern.Scrutinee, variant, writer, diagnostics);
            return;
        }

        var retainOptional = copyOptional && RetainsOptionalSubject(pattern, held);
        var (members, original, guardReceiver) = OptionalReceiverPatterns(pattern, held, retainOptional);
        if(owned.Count > 0)
        {
            writer.Append("(");
            EmitScrutinee(isPattern.Scrutinee, RelationalPrecedence, writer, diagnostics, copyOptional: copyOptional, retainOptional: retainOptional, tested: [pattern]);
            var bound = TemporaryName();
            writer.Append($" is var {bound}");
            using var prelude = EmitPrelude(owned, " && ", writer, diagnostics);
            var (text, tests) = RenderPattern(members, diagnostics, copyBindings: copyBindings, optionalGuardReceiver: guardReceiver);
            writer.Append($" && {bound} is {OptionalReceiverText(original, text)}");
            EmitHoistedTests(tests, " && ", writer, diagnostics);
            writer.Append(")");
            return;
        }

        using var elements = CopyChangedElements(isPattern.Scrutinee, diagnostics);
        var readReceiver = copyBindings && PatternReceiver(isPattern.Scrutinee) is not null;
        var (patternText, hoisted) = RenderPattern(members, diagnostics, copyBindings: copyBindings, optionalGuardReceiver: guardReceiver);

        // Parenthesized only when there are hoisted tests to need it, so an `is` without them keeps the
        // shape and the precedence the surrounding expression was emitted against. With them the whole
        // thing binds as a conjunction, which C# ranks BELOW the equality an `is` may sit under.
        if(hoisted.Count > 0)
        {
            writer.Append("(");
        }

        EmitScrutinee(isPattern.Scrutinee, RelationalPrecedence, writer, diagnostics, readReceiver, copyOptional, retainOptional, [pattern]);
        writer.Append($" is {OptionalReceiverText(original, patternText)}");

        if(hoisted.Count > 0)
        {
            EmitHoistedTests(hoisted, " && ", writer, diagnostics);
            writer.Append(")");
        }
    }

    private static string OptionalReceiverText(string? original, string pattern)
    {
        return original is null ? pattern : $"({original}, {pattern})";
    }

    /// <summary>
    /// A pattern written to a writer of its own, so a caller can learn what the walk hoisted out of it
    /// before committing anything ahead of the pattern. Safe because pattern emission never indents or
    /// breaks a line -- it only appends.
    /// </summary>
    private static (string Text, List<HoistedTest> Hoisted) RenderPattern(
        Pattern pattern, DiagnosticBag diagnostics, UnionType? carrier = null, bool copyBindings = false, string? optionalGuardReceiver = null)
    {
        var reads = SharedReads.Plan([pattern]);
        using var sharing = reads?.Enter();
        var scratch = new CSharpWriter();
        var hoisted = new List<HoistedTest>();
        var tested = reads?.Hoist(hoisted);

        // Bind independent snapshots after structural reads and before the guards that can use them.
        using var bindings = copyBindings ? new BindingCopies(hoisted, optionalGuardReceiver) : null;

        if(carrier is null)
        {
            EmitPattern(pattern, 0, hoisted, scratch, diagnostics);
        }
        else
        {
            EmitUnionArmPattern(pattern, carrier, hoisted, scratch, diagnostics);
        }

        return (string.IsNullOrEmpty(tested) ? scratch.ToString() : $"{tested}({scratch})", hoisted);
    }

    private static string RenderPatternCondition(Pattern pattern, string value, DiagnosticBag diagnostics, UnionType? carrier = null)
    {
        if(EnumVariantTested(pattern) is { } variant)
        {
            return $"({VariantTest(value, variant, diagnostics)})";
        }

        var (text, hoisted) = RenderPattern(pattern, diagnostics, carrier);
        return $"({value} is {text}{string.Concat(hoisted.Select(test => $" && {test.Text}"))})";
    }

    private static void EmitHoistedTests(
        List<HoistedTest> hoisted, string lead, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        foreach(var test in hoisted)
        {
            writer.Append($"{lead}{test.Text}");
            lead = " && ";
        }

        _ = diagnostics;
    }

    private static void EmitVariantComparison(
        Expression scrutinee, ComparisonPattern variant, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var precedence = ClrEnumNumber.ComparedVariant(variant) is CastExpression || ComparesOpen(variant) ? PrefixPrecedence : GetPrecedence(BinaryOperatorKind.Equal);
        writer.Append("(");
        writer.Append(VariantTest(RenderAt(scrutinee, precedence, diagnostics), variant, diagnostics));
        writer.Append(")");
    }

    private static string VariantTest(string value, ComparisonPattern comparison, DiagnosticBag diagnostics)
    {
        if(ClosedPatterns.IsOfAnotherType(comparison))
        {
            return BooleanPatternConditions.OfItsOwnType(comparison, value, bound => Render(bound, diagnostics));
        }

        if(FlagPatternEmitter.Test(comparison, value, bound => Render(bound, diagnostics)) is { } flags)
        {
            return flags;
        }

        var variant = ClrEnumNumber.ComparedVariant(comparison);

        if(ComparesOpen(comparison))
        {
            var held = TemporaryName();
            return $"(object){value} is {TypeNameEmitter.EmitAsPatternType(variant.Type)} {held} && {held} == {Render(variant, diagnostics)}";
        }

        if(SteppedVariantTest(value, comparison, variant, diagnostics) is { } stepped)
        {
            return stepped;
        }

        var number = variant is CastExpression cast ? $"({TypeNameEmitter.Emit(cast.Type)}?)" : "";
        return $"{number}{value} == {Render(variant, diagnostics)}";
    }

    private static bool ComparesOpen(ComparisonPattern comparison)
    {
        var compared = Unaliased(TypeNameEmitter.Closed(comparison.NarrowedType));
        return (OptionalUnion.InnerType(compared) ?? compared) is TypeParameter or UnknownType || EnumObjects.IsRoot(OptionalUnion.InnerType(compared) ?? compared);
    }

    private static bool ComparesOnlyPresent(ComparisonPattern comparison)
    {
        var compared = Unaliased(TypeNameEmitter.Closed(comparison.NarrowedType));

        return OptionalUnion.InnerType(compared) is { } present
            && ConversionRelation.CloneSourceOf(ConversionRelation.Unrefined(present)) is not null
            && !EmittedEquality.Exists(compared, comparison.Bound.Type, interner: null);
    }

    /// <summary>
    /// A condition written beside a pattern because no C# pattern can express it: an enum variant, for one, lowers to a
    /// static readonly field, where a C# pattern admits only a compile-time constant.
    /// </summary>
    private readonly record struct HoistedTest(string Text, bool ReadsSlot = false, bool Binds = false);

    private static void EmitSwitch(
        SwitchExpression switchExpression, CSharpWriter writer, DiagnosticBag diagnostics, bool construction = false)
    {
        var storage = EmitSwitchSubject(switchExpression, SwitchPrecedence + 1, writer, diagnostics, out var live, native: true);
        var widened = WidenedArms.Of(switchExpression);
        writer.Append(" switch { ");
        var arms = PackTuplePatterns.Reached(switchExpression).ToList();
        var unsettled = !live && LeavesRefStructUnmatched(switchExpression);
        EmitList.Separated(arms, ", ", writer, arm =>
        {
            var settles = unsettled && arm.Guard is null && ReferenceEquals(arm, arms[^1]);
            EmitArmTest(arm, switchExpression, storage, writer, diagnostics, live,
                emitGuard: settles ? lead => writer.Append($"{lead}true is var _") : null, forceGuard: settles);
            writer.Append(" => ");
            if(construction)
            {
                EmitConstructionValue(arm.Result, switchExpression.Type, writer, diagnostics);
            }
            else if(!EmitClrDelegate(arm.Result, switchExpression.Type, writer, diagnostics))
            {
                EmitArmResult(arm, switchExpression, widened.Contains(arm), writer, diagnostics);
            }
        });

        if(live || unsettled || (RetainsCoveredFallback(switchExpression) && !arms.Any(arm => arm.Pattern is CatchAllPattern && arm.Guard is null)))
        {
            writer.Append($", _ => throw new {TypeNames.Of("System.Runtime.CompilerServices.SwitchExpressionException")}()");
        }

        writer.Append(" }");
    }

    internal static UnionType? NarrowedUnion(SwitchExpression switchExpression)
    {
        var held = switchExpression.Scrutinee.Type;
        return TypeNameEmitter.Closed(held) is UnionType union && !OptionalUnion.IsOptional(union)
            && !switchExpression.Arms.All(arm => HeldUnions.Decides(arm.Pattern, held))
            ? union
            : null
            ;
    }

    internal static string Render(Expression expression, DiagnosticBag diagnostics)
    {
        var scratch = new CSharpWriter();
        EmitExpression(expression, scratch, diagnostics);
        return scratch.ToString();
    }

    /// <summary>
    /// The CLR completes a task by awaiting it, and no CLR task has a Drop, so the call is written as an await.
    /// </summary>
    private static void EmitTaskDrop(Expression task, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(blockingAwaits)
        {
            EmitSubExpression(task, PostfixPrecedence, writer, diagnostics);
            writer.Append(".GetAwaiter().GetResult()");
            return;
        }

        EmitAwait(writer, operand => EmitSubExpression(task, PrefixPrecedence, operand, diagnostics));
    }

    private static string? DiscardedCombinator(Expression statement, DiagnosticBag diagnostics)
    {
        return TaskResult.Dropped(statement) is InvocationExpression { Method: { } callee, Arguments: [{ } tasks] }
            && TaskCombinators.Combines(callee)
            ? TaskCombinators.Discarded(callee, Render(tasks, diagnostics))
            : null;
    }

    internal static string RenderAt(Expression expression, int operatorPrecedence, DiagnosticBag diagnostics)
    {
        var scratch = new CSharpWriter();
        EmitSubExpression(expression, operatorPrecedence, scratch, diagnostics);
        return scratch.ToString();
    }

    private static string RenderOperation(BinaryExpression binary, DiagnosticBag diagnostics)
    {
        IReadOnlyList<Expression> operands = [binary.Left, binary.Right];
        var precedence = GetPrecedence(binary.OperatorKind);
        var left = RenderOperand(operands, 0, binary.Operator, binary.ParameterTypes, precedence, diagnostics);
        var right = RenderOperand(operands, 1, binary.Operator, binary.ParameterTypes, precedence + 1, diagnostics);
        return $"{left} {MapBinaryOperator(binary.OperatorKind)} {right}";
    }

    private static string RenderOperand(
        IReadOnlyList<Expression> operands, int position, Operator? declared, IReadOnlyList<IMistType>? closed, int precedence, DiagnosticBag diagnostics)
    {
        var scratch = new CSharpWriter();
        EmitOperand(operands, position, declared, closed, precedence, scratch, diagnostics);
        return scratch.ToString();
    }

    /// <summary>
    /// C# lexes two adjacent minus signs as a decrement, so a negated operand that opens with a minus of
    /// its own, a nested negation or a negative literal, is parenthesized rather than written bare.
    /// </summary>
    private static string Prefixed(UnaryOperatorKind kind, string operand)
    {
        var symbol = MapUnaryOperator(kind);

        return symbol == "-" && operand.StartsWith('-') ? $"-({operand})" : symbol + operand;
    }

    private static void ReportMissingIntrinsic(
        SymbolValue member, Storm.Runtime.SyntaxNode node, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        diagnostics.ReportAtNodeTyped(BackendDiagnostics.MissingIntrinsicEmissionTemplate, node, null, member);
        writer.Append($"/* missing intrinsic: {member.Spelling} */");
    }

    [ThreadStatic]
    private static int temporaries;

    /// <summary>
    /// Counted rather than derived from a node, because one node can be emitted at many sites: a refinement's predicate is
    /// written once in its alias and reached by every test of that refinement, so a name taken from its span repeats within
    /// one scope. The count starts over for each program, so what a process emitted before leaves no mark, and is
    /// thread-static so parallel emissions cannot disturb each other's.
    /// </summary>
    internal static string TemporaryName()
    {
        return $"__e{++temporaries}";
    }

    public static void ResetTemporaries()
    {
        temporaries = 0;
        captureLocals = 0;
        spreadSources = null;
        ViewedStructs.Reset();
    }

    /// <summary>
    /// The enum variant a pattern tests bare. An <c>is</c> becomes the comparison outright; an arm admits only a pattern,
    /// so it binds the scrutinee, which is not evaluated twice, and compares in its guard.
    /// <para>
    /// The <c>is</c> form is parenthesized because equality ranks below the type test it replaces:
    /// <c>flag == d is Direction.North</c> written bare would re-associate to <c>(flag == d) == Direction.North</c>.
    /// </para>
    /// </summary>
    private static ComparisonPattern? EnumVariantTested(Pattern pattern)
    {
        return pattern is ComparisonPattern { Kind: ComparisonKind.Equal } comparison && EnumClosings.Declared(comparison.Bound.Type) is not null ? comparison : null;
    }

    /// <summary>
    /// Parenthesized when it binds looser than the combinator applying to it, because the model
    /// carries no grouping: <c>(a or b) and c</c> arrives as a conjunction of a disjunction and written
    /// bare would be C# for <c>a or (b and c)</c>. Mist and C# rank these identically: or, then and,
    /// then not.
    /// </summary>
    private static void EmitPattern(
        Pattern pattern,
        int combinatorPrecedence,
        List<HoistedTest>? hoisted,
        CSharpWriter writer,
        DiagnosticBag diagnostics,
        bool matchCarrier = true)
    {
        pattern = pattern is ConjunctionPattern every ? ClosedPatterns.Narrowed(every) : pattern;
        pattern = matchCarrier && matchedSubject is { } within && !HeldUnions.Decides(pattern, within) ? ClosedCarriers.Restated(pattern, within) : pattern;

        if(matchCarrier && PatternUnion(pattern) is { } union && !AsksHeldUnion(pattern))
        {
            EmitUnionArmPattern(pattern, union, hoisted, writer, diagnostics);
            return;
        }

        if(EmitHeldUnionTest(pattern, hoisted, writer, diagnostics))
        {
            return;
        }

        if(hoisted is not null && BooleanPatternConditions.Requires(pattern, matchedSubject, patternSubject))
        {
            var bound = TemporaryName();
            writer.Append($"var {bound}");
            hoisted.Add(RenderBooleanPatternGuard(pattern, bound, hoisted, diagnostics));
            return;
        }

        if(EmitAncestorTest(pattern, hoisted, writer, diagnostics))
        {
            return;
        }

        if((pattern is ConjunctionPattern or PropertyPattern or TypeTestPattern { Refinement: not null }) && EmitBoxedMemberPattern(pattern, hoisted, writer, diagnostics))
        {
            return;
        }

        using var kept = KeepReads(pattern is ConjunctionPattern or PropertyPattern && WritesTestedCopy(pattern));
        var parenthesize = PatternPrecedence(pattern) < combinatorPrecedence;

        if(parenthesize)
        {
            writer.Append("(");
        }

        switch(pattern)
        {
            case TypeTestPattern typeTest when EmitBoundCopy(typeTest, hoisted, writer, diagnostics):
                break;

            case TypeTestPattern typeTest:
                EmitTypeTest(typeTest, hoisted, writer, diagnostics);
                break;

            case RegexPattern regex:
                EmitRegexPattern(regex, hoisted, writer);
                break;

            case CatchAllPattern catchAll:
                var caught = DeferPatternCopy(catchAll.Binding, hoisted) ?? (catchAll.Binding is { } binding ? LocalNames.Designation(binding) : "_");
                writer.Append($"var {caught}");
                break;

            case ComparisonPattern comparison:
                EmitComparison(comparison, writer, diagnostics);
                break;

            case NegatedPattern negated:
                writer.Append("not ");
                EmitPattern(negated.Operand, NegationPrecedence, hoisted: null, writer, diagnostics);
                break;

            case ConjunctionPattern conjunction when EmitAncestorConjunction(conjunction, hoisted, writer, diagnostics):
                break;

            case ConjunctionPattern conjunction when EmitViewedConjunction(conjunction, hoisted, writer, diagnostics):
                break;

            case ConjunctionPattern conjunction when EmitUnknownUnionConjunction(conjunction, hoisted, writer, diagnostics):
                break;

            case ConjunctionPattern conjunction when EmitUnknownClosingConjunction(conjunction, hoisted, writer, diagnostics):
                break;

            case ConjunctionPattern conjunction when EmitStructBesideSlot(conjunction, hoisted, writer, diagnostics):
                break;

            case ConjunctionPattern conjunction:
                EmitBindingLast(conjunction, hoisted, () => EmitList.Separated(conjunction.Operands, " and ", writer, operand =>
                {
                    writer.Append(Restated(conjunction, operand) is { } narrower ? $"{TypeNameEmitter.EmitUnannotated(narrower)} and " : "");
                    EmitPattern(operand, ConjunctionPrecedence, hoisted, writer, diagnostics);
                }));
                break;

            case DisjunctionPattern disjunction:
                EmitList.Separated(disjunction.Operands, " or ", writer, operand =>
                    EmitPattern(operand, DisjunctionPrecedence, hoisted: null, writer, diagnostics));
                break;

            case PropertyPattern property:
                EmitBindingLast(property, hoisted, () => EmitPropertyPattern(property, hoisted, writer, diagnostics));
                break;

            case TuplePattern tuple:
                EmitTuplePattern(tuple, hoisted, writer, diagnostics);
                break;

            case ListPattern list when ClosingProperties.IsKeyed(list.CountMember, list.NarrowedType)
                || QualifiedCall.IsConstrainedInCopy(list.NarrowedType, list.CountMember?.Property) || (hoisted is not null && ReadsClosingProperty(list)):
                EmitListByClosing(list, hoisted, writer, diagnostics);
                break;

            case ListPattern list when hoisted is not null && SlotTested(hoisted):
                EmitListAfterSlot(list, hoisted, writer, diagnostics);
                break;

            case ListPattern list:
                EmitListPattern(list, hoisted, writer, diagnostics);
                break;
        }

        if(parenthesize)
        {
            writer.Append(")");
        }
    }

    /// <summary>
    /// A refinement's predicate cannot be erased here, though the type name everywhere else can: `x is AdultAge` spelled as
    /// its base becomes `x is int`, which is true of every int. It is emitted as a conjunction because a declaration pattern
    /// cannot carry a relational predicate: `int >= 18 age` is not C#, while `int and >= 18 and var age` is, at every shape
    /// of predicate.
    /// </summary>
    private static void EmitTypeTest(
        TypeTestPattern typeTest, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        ReportUnboundRefinement(typeTest.NarrowedType, typeTest.Refinement, typeTest.Node, diagnostics);

        if(typeTest.TestsAbsence || ClosedArmTests.PresentBeside(typeTest) is not null)
        {
            writer.Append("null");
            return;
        }

        if(typeTest is { Constituent: null, Binding: null } && OptionalUnion.IsVoid(typeTest.NarrowedType))
        {
            var holdsUnit = heldSubject is { } held && OptionalUnion.IsVoid(Unaliased(TypeNameEmitter.Closed(held)));
            writer.Append(holdsUnit ? TypeNames.Of("Standard.Void") : $"(null or {TypeNames.Of("Standard.Void")})");
            return;
        }

        if(EmitTupleSlotTest(typeTest, property: null, hoisted, writer, diagnostics) || EmitOpenedTupleTest(typeTest, hoisted, writer, diagnostics)
            || EmitViewedTest(typeTest, hoisted, writer, diagnostics) || EmitErasedTest(typeTest, hoisted, writer, diagnostics)
            || EmitWitnessMembership(typeTest, hoisted, writer) || EmitUnknownClosingTest(typeTest, property: null, hoisted, writer, diagnostics))
        {
            return;
        }

        // An optional naming the subject's own type holds every value the subject can, absence included, and C#
        // has no nullable type pattern to spell it with.
        if(patternSubject is { } whole && ((OptionalUnion.IsOptional(whole) && DeferredSwitchTail.IsSubjectType(typeTest, whole, allowBinding: true)) || ClosedArmTests.HoldsWholeOptional(typeTest, whole)))
        {
            var held = DeferPatternCopy(typeTest.Binding, hoisted, "var");
            writer.Append($"var {held ?? (typeTest.Binding is { } named ? LocalNames.Designation(named) : "_")}");
            return;
        }

        if(!EmitEnteredUnion(typeTest, hoisted, writer, (tests, entered) => EmitBoundTypeTest(typeTest, tests, entered, diagnostics)))
        {
            var foreign = ClosedCarriers.IsForeign(typeTest.NarrowedType, matchedSubject);
            writer.Append(foreign ? "(object and " : "");
            EmitBoundTypeTest(typeTest, hoisted, writer, diagnostics);
            writer.Append(foreign ? ")" : "");
        }
    }

    private static void EmitBoundTypeTest(
        TypeTestPattern typeTest, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        EmitBoxedPatternState(typeTest.Binding, hoisted, writer);
        writer.Append(SlotBases.Answered(typeTest.NarrowedType) is null ? "" : "object and ");
        writer.Append(TestedType(typeTest.NarrowedType, typeTest.Node, diagnostics));

        // A runtime slot is compared beside the pattern through the binding, so a test that binds
        // nothing binds a temporary for the comparison's sake.
        var compared = Compared(typeTest.NarrowedType);
        var deferred = DeferPatternCopy(typeTest.Binding, hoisted, Declaring(typeTest));
        var designation = BindPresentOnly(typeTest.Binding, typeTest.NarrowedType, hoisted)
            ?? (typeTest.Binding is { } binding ? LocalNames.Designation(binding) : null);
        var bound = deferred ?? (compared && designation is null or "_" ? TemporaryName() : designation);
        var copied = deferred is null ? CopiedBinding(typeTest) : $"var {deferred}";

        if(compared && hoisted is null)
        {
            EmissionDiagnostics.Report(diagnostics, "runtime slot comparison", TypeDisplay.Mist(typeTest.NarrowedType), typeTest.Node);
        }
        else if(compared)
        {
            hoisted!.AddRange(RuntimeComparisons(typeTest.NarrowedType, BoundRead(typeTest, bound!), diagnostics).Select(test => new HoistedTest(test)));
        }

        if(typeTest.Refinement is { } predicate)
        {
            writer.Append(" and ");

            // The predicate's hoists leave the pattern with everything else's: a regex has no pattern form, so dropping them
            // would leave a type test that is true of every value of the base type.
            using var subject = Subject(patternSubject, typeTest.NarrowedType);
            EmitPattern(predicate, ConjunctionPrecedence, hoisted, writer, diagnostics);

            if(bound is not null)
            {
                writer.Append($" and {copied ?? $"{Declaring(typeTest)} {bound}"}");
            }

            return;
        }

        if(copied is not null)
        {
            writer.Append($" and {copied}");
        }
        else if(bound is not null)
        {
            writer.Append(typeTest.Binding is { } held && SlotBases.Holds(held) ? $" and object {bound}" : $" {bound}");
        }
    }

    private static string? CopiedBinding(TypeTestPattern typeTest)
    {
        return typeTest.Binding is { } binding && LocalNames.PatternLocation(binding) is null
            && SlotBases.Copies(binding) && SlotBases.Answered(typeTest.NarrowedType) is { } based
            ? $"{SlotBases.Spelled(based)} {{ {SlotBases.Copy}: {Declaring(typeTest)} {LocalNames.Of(binding)} }}"
            : null;
    }

    private static string Declaring(TypeTestPattern typeTest)
    {
        return typeTest.Binding is { } binding && SlotBases.Holds(binding) ? "object" : "var";
    }

    private static string TestedType(IMistType type, Storm.Runtime.SyntaxNode node, DiagnosticBag diagnostics)
    {
        ReportUnstatedElements(type, node, diagnostics);
        return ErasedShape.Tested(type);
    }

    private static void ReportUnstatedElements(IMistType type, Storm.Runtime.SyntaxNode node, DiagnosticBag diagnostics)
    {
        if(Unstated(type) is { } unstated)
        {
            ReportSizedElementTest(unstated, node, diagnostics);
        }
    }

    private static IMistType? Unstated(IMistType type)
    {
        var shared = SharesUnionEntry(patternSubject, type);
        return ErasedShape.UnstatedElements(type, shared) ?? ErasedArguments.Unstated(type, shared ? null : heldSubject);
    }

    private static void ReportUnstatedArguments(IMistType type, IMistType? subject, Storm.Runtime.SyntaxNode node, DiagnosticBag diagnostics)
    {
        if(ErasedArguments.Unstated(type, subject) is { } closing)
        {
            ReportSizedElementTest(closing, node, diagnostics);
        }
    }

    private static void ReportSizedElementTest(IMistType type, Storm.Runtime.SyntaxNode node, DiagnosticBag diagnostics)
    {
        diagnostics.ReportAtNodeTyped(BackendDiagnostics.UnsupportedSizedElementTest, node, null, DiagnosticSnapshot.Type(type));
    }

    private static void EmitRegexPattern(RegexPattern regex, List<HoistedTest>? hoisted, CSharpWriter writer)
    {
        var bound = TemporaryName();
        writer.Append($"var {bound}");

        hoisted?.Add(new HoistedTest(
            RegexLowering.IsFullMatch(bound, RegexLowering.Quote(regex.Pattern))));
    }

    private static void ReportUnreachedSlice(CountedSlice? slice, IMistType receiverType, Storm.Runtime.SyntaxNode node, DiagnosticBag diagnostics)
    {
        if(slice is not null && UnsafeReach.Unreached(slice, receiverType) is { } member)
        {
            diagnostics.ReportAtNodeTyped(
                BackendDiagnostics.UnsupportedImplicitSlice, node, null,
                DiagnosticSnapshot.Type(receiverType), BackendFacts.Symbol(receiverType, member), new EnumValue("a conversion run through a Clone body cannot reach it from the newtype"));
        }
    }

    /// <summary>
    /// Only a positional element lifts an enum variant into a hoisted test, because it binds one item;
    /// a slice binds a sub-sequence, which the frontend already refuses to compare with a variant. A
    /// slice still threads <paramref name="hoisted"/>, so a test from a list nested inside it reaches
    /// the guard: with null, <see cref="EmitRegexPattern"/> would drop its test.
    /// </summary>
    private static void EmitListPattern(
        ListPattern list, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        using var elements = Subject(null);

        CheckListSlice(list, diagnostics);

        writer.Append("[");

        for(var i = 0; i < list.Elements.Count; i++)
        {
            if(i > 0)
            {
                writer.Append(", ");
            }

            var element = list.Elements[i];

            if(element.IsSlice)
            {
                writer.Append("..");

                if(element.Subpattern is { } slice)
                {
                    writer.Append(" ");
                    EmitPattern(slice, 0, hoisted, writer, diagnostics);
                }

                continue;
            }

            if(element.Subpattern is not { } positional)
            {
                continue;
            }

            if(hoisted is not null && EnumVariantTested(positional) is { } variant)
            {
                var bound = TemporaryName();
                writer.Append($"var {bound}");
                hoisted.Add(new HoistedTest(VariantTest(bound, variant, diagnostics)));
                continue;
            }

            using var held = Subject(null, element.ScrutineeType);
            EmitStoredElementPattern(positional, hoisted, writer, diagnostics);
        }

        writer.Append("]");
    }

    private static void EmitComparison(
        ComparisonPattern comparison, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(EnumClosings.Declared(comparison.Bound.Type) is not null)
        {
            diagnostics.ReportAtNodeTyped(
                BackendDiagnostics.UnsupportedEnumPattern, comparison.Node, null,
                BackendFacts.Symbol(comparison.Bound.Type, VariantName(comparison.Bound)));
            writer.Append("/* unsupported: enum variant in a C# pattern */");
            return;
        }

        if(BooleanPatternConditions.MistEnum(comparison.NarrowedType) is { UnderlyingType: { } underlying })
        {
            diagnostics.ReportAtNodeTyped(
                BackendDiagnostics.UnsupportedUnionPattern, comparison.Node, null, DiagnosticSnapshot.Type(underlying));
            writer.Append("var _");
            return;
        }

        if(matchedSubject is { } matched && UnknownUnions.Carrier(TypeNameEmitter.Closed(matched)) is not null
            && UnknownUnions.Carrier(TypeNameEmitter.Closed(comparison.NarrowedType)) is { } union)
        {
            diagnostics.ReportAtNodeTyped(
                BackendDiagnostics.UnsupportedUnionPattern, comparison.Node, null, DiagnosticSnapshot.Type(union));
            writer.Append("var _");
            return;
        }

        if(comparison.Kind != ComparisonKind.Equal)
        {
            writer.Append($"{MapComparison(comparison.Kind)} ");
        }

        if(ClrEnumNumber.ComparedConstant(comparison) is { } compared)
        {
            writer.Append($"({compared})({Render(comparison.Bound, diagnostics)})");
            return;
        }

        EmitExpression(comparison.Bound, writer, diagnostics);
    }

    private static string VariantName(Expression variant)
    {
        return variant is MemberAccessExpression access
            ? $"{access.Receiver.Type.Name}.{access.MemberName}"
            : variant.Type.Name
            ;
    }

    private static void EmitPropertyPattern(
        PropertyPattern property,
        List<HoistedTest>? hoisted,
        CSharpWriter writer,
        DiagnosticBag diagnostics)
    {
        if(property.Subpatterns.Count > 0 && (property.NarrowedType is UnknownType || (property.TypeTest is null && UnknownClosings.ReadsMembers(property))))
        {
            EmitUnknownPropertyPattern(property, hoisted, writer, diagnostics);
            return;
        }

        if((property.TypeTest is { } tupleTest
                && (EmitTupleSlotTest(tupleTest, property, hoisted, writer, diagnostics) || EmitUnknownClosingTest(tupleTest, property, hoisted, writer, diagnostics)))
            || EmitViewedProperty(property, hoisted, writer, diagnostics))
        {
            return;
        }

        if(!EmitEnteredUnion(property, hoisted, writer, (tests, entered) => EmitHeadedProperty(property, tests, entered, diagnostics)))
        {
            var foreign = property.TypeTest is { TestsAbsence: false } heading && ClosedCarriers.IsForeign(heading.NarrowedType, matchedSubject);
            using var widened = foreign ? Subject(patternSubject, UnknownType.Instance) : null;
            writer.Append(foreign ? "(object and " : "");
            EmitHeadedProperty(property, hoisted, writer, diagnostics);
            writer.Append(foreign ? ")" : "");
        }
    }

    private static void EmitHeadedProperty(
        PropertyPattern property, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var bound = DeferPatternCopy(property.Binding, hoisted)
            ?? (property.TypeTest is { } heading ? BindPresentOnly(property.Binding, heading.NarrowedType, hoisted) : null)
            ?? (property.Binding is { } whole && LocalNames.PatternLocation(whole) is null ? LocalNames.Of(whole) : null);
        if(property.TypeTest is not null)
        {
            EmitBoxedPatternState(property.Binding, hoisted, writer);
        }

        if(property.TypeTest is { Refinement: null, TestsAbsence: false, Binding: null, NarrowedType: not RefinedType } merged)
        {
            var compared = Compared(merged.NarrowedType);
            var shape = ErasedShape.Members(merged.NarrowedType);
            if(compared || shape.Count > 0)
            {
                ReportUnstatedElements(merged.NarrowedType, merged.Node, diagnostics);
                writer.Append($"{TypeNameEmitter.EmitAsPatternType(merged.NarrowedType)} ");
                if(compared && bound is null or "_")
                {
                    bound = TemporaryName();
                }

                EmitPropertyClause(property, shape, bound, hoisted, writer, diagnostics);
                if(compared && hoisted is null)
                {
                    EmissionDiagnostics.Report(diagnostics, "runtime slot comparison", TypeDisplay.Mist(merged.NarrowedType), property.Node);
                }
                else if(compared)
                {
                    hoisted!.AddRange(RuntimeComparisons(merged.NarrowedType, bound!, diagnostics).Select(test => new HoistedTest(test)));
                }

                return;
            }
        }

        if(property.TypeTest is { } typeTest)
        {
            EmitTypeTest(typeTest, hoisted, writer, diagnostics);
            writer.Append(typeTest.Refinement is null && !typeTest.TestsAbsence ? " " : " and ");
        }

        EmitPropertyClause(property, [], bound, hoisted, writer, diagnostics);
    }

    private static void EmitPropertyClause(
        PropertyPattern? property, IReadOnlyList<string> shape, string? bound,
        List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var clause = new List<string>(shape);
        var next = EmitNativeSubpatterns(property, 0, clause, hoisted, diagnostics);
        writer.Append(clause.Count == 0 ? "{ }" : $"{{ {string.Join(", ", clause)} }}");
        if(property is not null && next < property.Subpatterns.Count)
        {
            bound = bound is null or "_" ? TemporaryName() : bound;
            HoistFromSlot(property, next, bound, hoisted, diagnostics);
        }

        if(bound is not null)
        {
            writer.Append($" {bound}");
        }
    }

    /// <summary>
    /// C# resolves a property pattern's member names at compile time, and an object has none, so the scrutinee is bound and
    /// each member is read from the binding through <c>dynamic</c>, which defers the whole subpattern to the runtime binder.
    /// Every subpattern shape survives, including the relational and constant ones C# would refuse against an object.
    /// <para>
    /// Each member test goes into the condition rather than ahead of the branch, so a later conjunct may read the binding.
    /// A missing member throws rather than failing the match, there being no shape to check against.
    /// </para>
    /// </summary>
    private static void EmitUnknownPropertyPattern(
        PropertyPattern property,
        List<HoistedTest>? hoisted,
        CSharpWriter writer,
        DiagnosticBag diagnostics)
    {
        if(hoisted is null)
        {
            diagnostics.ReportAtNodeTyped(
                BackendDiagnostics.UnsupportedUnknownPropertyPattern, property.Node, null);
            writer.Append("/* unsupported: property pattern on unknown under or/not */");
            return;
        }

        var bound = property.Binding is { } whole ? LocalNames.Of(whole) : TemporaryName();
        writer.Append($"not null and var {bound}");

        AddDynamicMemberTests(property, bound, hoisted, diagnostics);
    }

    private static int PatternPrecedence(Pattern pattern)
    {
        return pattern switch
        {
            DisjunctionPattern => DisjunctionPrecedence,
            ConjunctionPattern => ConjunctionPrecedence,
            TypeTestPattern { Refinement: not null } => ConjunctionPrecedence,
            TypeTestPattern based when SlotBases.Answered(based.NarrowedType) is not null => ConjunctionPrecedence,
            PropertyPattern { TypeTest.Refinement: not null } => ConjunctionPrecedence,
            NegatedPattern => NegationPrecedence,
            _ => int.MaxValue,
        };
    }

    private static string MapComparison(ComparisonKind kind)
    {
        return kind switch
        {
            ComparisonKind.LessThan => "<",
            ComparisonKind.GreaterThan => ">",
            ComparisonKind.LessThanOrEqual => "<=",
            ComparisonKind.GreaterThanOrEqual => ">=",
            _ => "==",
        };
    }

    private static void EmitStorage(string keyword, IMistType element, Expression size, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(StructStamp.Of(element, diagnostics) is not { } stamp)
        {
            EmitBareStorage(keyword, element, size, writer, diagnostics);
            return;
        }

        writer.Append($"{ArrayLowering.Stamp()}({keyword} {TypeNameEmitter.Emit(element)}[");
        EmitSize(keyword, size, writer, diagnostics);
        writer.Append($"], {stamp})");
    }

    private static void EmitNew(NewExpression newExpression, CSharpWriter writer, DiagnosticBag diagnostics, string? existingConstruction = null,
        bool initialize = true, string? constructionAccessor = null)
    {
        using var recording = MadeClosings.Recording(newExpression, writer);
        existingConstruction ??= OwnerCall(newExpression);

        if(AsyncConstruction.Applies(newExpression.Constructor))
        {
            if(newExpression.Initializer.Count > 0)
            {
                AsyncMemberPosition.Refuse(newExpression.Node, "an object initializer on an async construction", diagnostics);
            }

            var constructed = CreationSlotValues(newExpression.Type, diagnostics);
            var supplies = HasArguments(newExpression.Arguments, newExpression.Constructor!.ParametersList);
            writer.Append(UnsafeReach.Factory(newExpression, supplies || constructed.Count > 0) ?? $"{TypeNameEmitter.EmitNamed(newExpression.Type)}.{AsyncConstruction.Factory(newExpression.Constructor!)}(");
            writer.Append(string.Join(", ", constructed) + (supplies && constructed.Count > 0 ? ", " : ""));
            EmitArguments(newExpression.Arguments, newExpression.Constructor!.ParametersList, newExpression.ParameterTypes, writer, diagnostics, newExpression.Constructor);
            writer.Append(")");
            return;
        }

        if(ArrayLowering.Generated(newExpression.Type, newExpression.Arguments.Count, length => SlotValue(length, diagnostics)) is { } generated)
        {
            writer.Append(
                $"{TypeNames.Of("MistArray")}.Generate<{generated.Element}>({generated.Length}, "
                + $"{Render(newExpression.Arguments[0], diagnostics)})");
            return;
        }

        if(newExpression.Constructor is { IsSupplied: true } constructor
            && !IntrinsicSupply.Supplies(constructor))
        {
            ReportMissingIntrinsic(DiagnosticSnapshot.Symbol(constructor, IntrinsicSupply.Describe(constructor)), newExpression.Node, writer, diagnostics);
            return;
        }

        if(RegexLowering.Is(newExpression.Type) && newExpression.Arguments is [var pattern])
        {
            writer.Append(RegexLowering.Construct(Render(pattern, diagnostics)));
            return;
        }

        RefuseSuspendedConstruction(newExpression, diagnostics);
        newExpression = ConstructorWitnesses.WithFilledInputs(newExpression);

        var product = newExpression.Type is TypeParameter ? Unaliased(TypeNameEmitter.Closed(newExpression.Type)) : newExpression.Type;
        if((newExpression.Initializer.Count > 0 ? TupleNewtypeInitialization.Seed(product) : DefaultSynthesis.UnwrittenDefault(product)) is { } unwritten)
        {
            writer.Append(initialize && newExpression.Initializer.Count > 0
                ? ConstructorInitializers.Apply(newExpression, expression => Render(expression, diagnostics), entry => RenderInitialized(entry, diagnostics), unwritten)
                : unwritten);
            return;
        }

        var restated = ConstructorWitnesses.Restated(newExpression);
        var constructionFactory = restated?.Witness ?? ConstructorWitnesses.ForCreation(newExpression);
        var declaration = constructionFactory is null ? ProgramModel.Construction.Defaultability.DeclarationOf(product) : null;
        var selected = newExpression.Constructor ?? ConstructorWitnesses.ClosedConstructor(newExpression, product, declaration);
        var splitConstructor = initialize || constructionFactory is not null ? null
            : constructionAccessor ?? InitializerConstructors.Accessor(newExpression, product, declaration, selected);
        if(splitConstructor is not null && selected is null)
        {
            writer.Append(splitConstructor);
            return;
        }

        var reachedConstructor = splitConstructor ?? UnsafeReach.Construction(newExpression);
        var construction = splitConstructor is null && TrackedConstructor(newExpression)
            && (existingConstruction is not null || !ConstructionLowering.WithinQuery || ConstructionLowering.States(newExpression.Arguments)) ? existingConstruction ?? TemporaryName() : null;
        using var entered = existingConstruction is null ? EnterCall(construction, writer) : null;
        // Static initialization has no instance or method to supply a factory, so a type parameter left without one
        // is built through its emitted C# constraint.
        var constraintFactory = constructionFactory is null && product is TypeParameter && newExpression.Arguments.Count > 0;
        var creatingMethod = splitConstructor is null && reachedConstructor is null && constructionFactory is null && product is not TypeParameter
            && ReferenceEquals(declaration, selected?.DeclaringType) ? ChainGuards.Factory(selected) : null;
        var target = creatingMethod is not null
            ? $"{TypeNameEmitter.EmitNamed(newExpression.Type)}.{creatingMethod}("
            : constructionFactory is not null
            ? $"{restated?.Source ?? ConstructorWitnesses.Callable(constructionFactory, ReadFactory(constructionFactory))}("
            : constraintFactory
            ? $"{ConstructorWitnesses.FromInterface(newExpression, product)}("
            : reachedConstructor is not null
                ? $"{reachedConstructor}("
                : $"new {TypeNameEmitter.EmitNamed(newExpression.Type)}("
            ;

        var initialized = initialize ? UnsafeReach.Initializer(newExpression, !blockingAwaits && newExpression.Initializer.Any(entry => ContainsAwait(entry.Value))) : null;

        var callsFactory = constructionFactory is not null || constraintFactory || creatingMethod is not null;

        if(initialize && newExpression.Initializer.Count > 0 && initialized is null && (callsFactory || HiddenBaseCall.AddsThroughBase(newExpression) || AddsWithoutEnumerator(newExpression)))
        {
            writer.Append(ConstructorInitializers.Apply(newExpression, expression => Render(expression, diagnostics), entry => RenderInitialized(entry, diagnostics, nativeInitSetter: ReadonlySetters.InitializedBy(newExpression, entry) is not null)));
            return;
        }

        if(initialized is { } helper)
        {
            writer.Append(helper.Open);
        }

        writer.Append(target);
        var slots = constructionFactory is null && product is not TypeParameter
            ? CreationSlotValues(product, diagnostics)
            : [];
        var witnesses = declaration is null ? [] : DefaultWitnesses.ConstructionArguments(declaration, product, newExpression.Arguments.Any(DynamicOperands.Is));
        if(selected is not null && witnesses is not null)
        {
            var closing = TypeSubstitution.ForReceiver(product as ConstructedType);
            var keys = newExpression.Constructor is not null
                ? newExpression.ContextTypes : ContextBinding.TypesOf(selected, key => closing.Apply(key, interner: null));
            witnesses.AddRange(ContextKeyWitnesses.Arguments(selected, keys));
        }

        // A creation with no semantic default witness calls the compatibility constructor, which still takes the
        // hidden slot values first.
        witnesses ??= [];
        witnesses.InsertRange(0, slots);

        if(constructionFactory is null && OverloadNames.Marker(selected) is { } marker)
        {
            witnesses.Insert(0, OverloadNames.MarkerArgument(marker));
        }

        if(construction is not null)
        {
            witnesses.Insert(0, ConstructionCallArgument(construction, existingConstruction is not null));
        }

        if(witnesses is { Count: > 0 })
        {
            writer.Append(string.Join(", ", witnesses));

            if(HasArguments(newExpression.Arguments, newExpression.Constructor?.ParametersList))
            {
                writer.Append(", ");
            }
        }

        var tupleFactory = constructionFactory is not null && ConstructorWitnesses.UsesTuple(constructionFactory);

        if(tupleFactory)
        {
            writer.Append("(");
        }

        var emittedConstructor = splitConstructor is null && !GenericReadonlyLoan.AppliesTo(selected) ? newExpression.Constructor : selected;
        EmitArguments(
            newExpression.Arguments, emittedConstructor?.ParametersList, newExpression.ParameterTypes,
            writer, diagnostics, emittedConstructor, construction);

        if(tupleFactory)
        {
            writer.Append(")");
        }

        writer.Append(")");

        if(initialized is { } entries)
        {
            writer.Append(entries.Lead);

            foreach(var entry in newExpression.Initializer)
            {
                var value = RenderInitialized(entry, diagnostics, existingConstruction ?? construction, nativeInitSetter: ReadonlySetters.InitializedBy(newExpression, entry) is not null);
                writer.Append(entries.Value is null ? "" : $", {value}");
                writer.Append(entries.Write(InitializerWrites.Entry(newExpression, entry, entries.Target, entries.Value ?? value)));
            }

            writer.Append(entries.Close);
            return;
        }

        if(initialize)
        {
            EmitObjectInitializer(newExpression.Initializer, writer, diagnostics, existingConstruction ?? construction);
        }
    }

    private static string? CollidingName(Method? method, IMistType? receiverType, Expression? receiverExpression, bool throughClosing = false)
    {
        var held = receiverExpression is null or ThisExpression ? ImplicitReceiver : receiverType;

        if((ConfinedDefaultRelays.Name(receiverType, method, selectedClosing: null) ?? BoxedSlotName(method, receiverType, receiverExpression)) is { } relay)
        {
            return relay;
        }

        if(AbstractDispatch.RouteName(method, receiverExpression) is { } route)
        {
            return route;
        }

        if((AbstractDispatch.AnswerName(method, held, receiverExpression) ?? AbstractDispatch.RenamedAnswerName(method, held)) is { } answered)
        {
            return answered;
        }

        var copying = receiverExpression is ThisExpression && !throughClosing ? ImplicitReceiver ?? receiverType : receiverType ?? (receiverExpression is null ? ImplicitReceiver : null);
        if(AbstractDispatch.RestatedCallName(method, copying) is { } restated)
        {
            return restated;
        }

        if(DefaultMemberDuplication.ClosingCallName(method, copying) is { } copied)
        {
            return copied;
        }

        return AbstractDispatch.DistinctName(method) ?? ViewSlots.CallName(method, receiverType is null ? null : TypeNameEmitter.Closed(receiverType));
    }

    private static void EmitMemberAccess(
        MemberAccessExpression memberAccess,
        (IReadOnlyList<IMistType> Arguments, IReadOnlyList<TypeParameter>? Parameters) typeArguments,
        CSharpWriter writer,
        DiagnosticBag diagnostics,
        string? memberName = null,
        IMistType? receiverAs = null,
        bool staticReceiver = false,
        bool lendSelectedReceiver = false,
        bool awaitFollows = false,
        bool namesReceiver = false)
    {
        using var tupleReceiver = LocatingTupleReceiver(memberAccess);

        // The specialization fixes the pack's width, so its arity is a constant, and no C# value stands for the pack to read
        // it off.
        if(PackArity(memberAccess) is { } arity)
        {
            writer.Append(arity.ToString(CultureInfo.InvariantCulture));
            return;
        }

        if(ProjectedValueAccess.Supplied(memberAccess) is { } supplied
            && (DependentCarrierNames.ValueOf(supplied, memberAccess.Type) ?? SlotValue(supplied, diagnostics)) is { } value)
        {
            writer.Append(value);
            return;
        }

        if(ProjectedValueAccess.Declaring(memberAccess) is { } declaring)
        {
            writer.Append(ProjectedValue(declaring, memberAccess.Member, diagnostics)
                ?? $"{TypeNameEmitter.Emit(declaring)}.{DependentCarrierNames.ValuePropertyName(((PropertyResult)memberAccess.Member!).Property.ProjectedParameter!)}");
            return;
        }

        if(InstanceSlotReads.Through(memberAccess) is var (closing, slot))
        {
            EmitSlotRead(memberAccess, closing, slot, writer, diagnostics);
            return;
        }

        if(IntrinsicCalls.RespellsProperty(memberAccess.MemberName, memberAccess.Receiver.Type))
        {
            writer.Append(IntrinsicCalls.RewriteProperty(RenderAt(memberAccess.Receiver, PostfixPrecedence, diagnostics)));
            return;
        }

        if(memberAccess.Member is PropertyResult { Property: { IsSupplied: true } property }
            && !IntrinsicSupply.Supplies(property))
        {
            ReportMissingIntrinsic(BackendFacts.Symbol(property.DeclaringType, property.Name, IntrinsicSupply.Describe(property)), memberAccess.Node, writer, diagnostics);
            return;
        }

        if(memberAccess.Receiver is TypeReferenceExpression && HeldStorage(memberAccess.Member, memberAccess.Receiver, diagnostics) is { } held)
        {
            writer.Append(held);
            return;
        }

        if(UnsafeReach.Access(memberAccess, () => RenderAt(memberAccess.Receiver, PostfixPrecedence, diagnostics)) is { } reached)
        {
            writer.Append(reached);
            return;
        }

        if(receiverAs is null && memberAccess is { Receiver: ThisExpression, IsConditional: false } && !IsBoundCallOperand(memberAccess.Receiver) && AbsorbedStorage.Place(memberAccess.Member switch
        {
            FieldResult own => own.Field,
            PropertyResult own => own.Property,
            _ => null,
        }) is { } absorbed)
        {
            writer.Append(absorbed);
            return;
        }

        if(receiverAs is null && Based(memberAccess) is { } reach)
        {
            EmitReachedMember(memberAccess, reach, typeArguments, memberName, writer, diagnostics);
            return;
        }

        if(receiverAs is { } boundBase)
        {
            if(staticReceiver)
            {
                writer.Append(TypeNameEmitter.Emit(boundBase));
            }
            else
            {
                writer.Append("((");
                writer.Append(namesReceiver ? TypeNameEmitter.EmitNamed(boundBase) : TypeNameEmitter.Emit(boundBase));
                writer.Append(")");
                EmitSubExpression(memberAccess.Receiver, PrefixPrecedence, writer, diagnostics);
                writer.Append(")");
            }
        }
        else if(!EmitLentReceiver(memberAccess.Receiver, writer, diagnostics, lendSelectedReceiver || LendsPropertyReceiver(memberAccess), awaitFollows))
        {
            using var inPlace = memberAccess.IsConditional ? null : LocatingValue(memberAccess.Receiver);
            EmitTypedReceiver(memberAccess.Receiver, writer, diagnostics);
        }

        if(ClosingProperties.Access((memberAccess.Member as PropertyResult)?.Property, memberAccess.Receiver, EnclosingType, diagnostics) is { } keyed)
        {
            writer.Append(memberAccess.IsConditional ? "?" + keyed : keyed);
            return;
        }

        writer.Append(memberAccess.IsConditional ? "?." : ".");
        writer.Append(EnumMemberSpelling.Of(memberAccess)
            ?? (memberName is null && memberAccess.Member is FieldResult { Field: { StorageSource: not null } element } ? StoredField.Name(element) : null)
            ?? CalleeName(memberName ?? TupleMemberNames.For(memberAccess), typeArguments.Arguments, typeArguments.Parameters));
        writer.Append(AbstractDispatch.RouteTypeArguments(memberName, EmitTypeArguments(typeArguments.Arguments, typeArguments.Parameters)));
    }

    private static void EmitSlotRead(
        MemberAccessExpression memberAccess, ConstructedType closing, TypeParameter slot, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(SlotRoutes.IsValueRouted(slot) && AbstractClosingEmitter.Closing(closing) is { } held && AbstractClosingEmitter.Slots(held.Definition).Contains(slot) && !memberAccess.IsConditional)
        {
            var receiver = RenderAt(memberAccess.Receiver, PostfixPrecedence, diagnostics);
            var value = AbstractClosingEmitter.OneValue(held, slot, diagnostics);

            writer.Append(value is null ? AbstractClosingEmitter.Read(held, slot, receiver, diagnostics)
                : InstanceSlotReads.IsPlainRead(memberAccess.Receiver) ? value
                : $"({receiver} switch {{ _ => {value} }})");
            return;
        }

        if(SlotRoutes.IsValueRouted(slot))
        {
            if(memberAccess is { Receiver: ThisExpression, IsConditional: false } && slot.DeclaringType is StructType)
            {
                writer.Append((SlotReach.IsContested(slot) ? SlotReach.Typed(slot, ProjectedValue(closing, slot, diagnostics)) : null) ?? SlotReach.Read(slot, $"{ReceiverSpelling.This}.{SlotRoutes.Hidden(slot)}"));
                return;
            }

            EmitSubExpression(memberAccess.Receiver, PostfixPrecedence, writer, diagnostics);
            writer.Append(memberAccess.IsConditional ? "?." : ".");
            writer.Append(SlotRoutes.Hidden(slot));
            return;
        }

        if(SlotBases.Answered(closing) is { } based)
        {
            writer.Append($"(({SlotBases.Spelled(based)})");
            EmitBaseReceiver(memberAccess.Receiver, writer, diagnostics);
            writer.Append($"){(memberAccess.IsConditional ? "?." : ".")}{(based.Definition is AbstractType ? SlotBaseEmitter.Reading(based, slot, argument => SlotValue(argument, diagnostics)) : SlotBases.Getter(slot))}");
            return;
        }

        if(slot.Ordinal < closing.TypeArguments.Count && closing.TypeArguments[slot.Ordinal] is UnknownType or UnknownValueType)
        {
            writer.Append(EmissionDiagnostics.Fallback("slot read", $"{TypeDisplay.Mist(closing)}.{slot.Name}", "default!"));
            return;
        }

        var read = $"{TypeNameEmitter.Emit(closing)}.{DependentCarrierNames.ValuePropertyName(slot)}";

        if(InstanceSlotReads.IsPlainRead(memberAccess.Receiver))
        {
            writer.Append(read);
            return;
        }

        writer.Append($"({RenderAt(memberAccess.Receiver, PostfixPrecedence, diagnostics)} switch {{ _ => {read} }})");
    }

    /// <summary>
    /// The parameter a flat argument list collapses into, when it is a value PACK -- the
    /// homogeneous `params T[]` form collects into an array instead and is not this.
    /// </summary>
    internal static int? FlattenedTupleSlot(IReadOnlyList<Parameter> parameters)
    {
        for(var i = 0; i < parameters.Count; i++)
        {
            if(parameters[i].IsFlattened && parameters[i].Type is TupleType or NamedTupleType)
            {
                return i;
            }
        }

        return null;
    }

    private static int? PackArity(MemberAccessExpression memberAccess)
    {
        return memberAccess.MemberName == "Length"
            && memberAccess.Receiver is TypeReferenceExpression { ReferencedType: TypeParameter { IsPack: true } pack }
                ? MonomorphReference.Width(TypeNameEmitter.Closed(pack))
                : null;
    }

    internal static string FunctionName(FunctionReferenceExpression reference, bool throughClosing = false)
    {
        if(ConstructionLowering.LentElement(reference) is not null)
        {
            _ = ConstructionLowering.Runtime();
            var (closing, declared) = ExtensionBlockEmitter.CallTypeArguments(reference.Method, reference.TypeArguments);
            return ConstructionLowering.LendingAny + EmitTypeArguments(closing, declared);
        }

        var (arguments, parameters) = ExtensionBlockEmitter.CallTypeArguments(reference.Method, reference.TypeArguments);
        var receiverType = CopiedStaticReceiver(reference.Method, reference.Receiver) ?? reference.Receiver?.Type;
        var name = throughClosing ? OverloadNames.Of(reference.Method) : QualifiedCall.Name(
                reference.Receiver is { } receiver ? QualifiedCall.Receiver(receiver) : ImplicitReceiver, reference.Method, reference.DefaultClosing,
                reference.Receiver is null ? ImplicitWriter : null, reference.Receiver, reference.ReceiverPath)
            ?? CollidingName(reference.Method, reference.DefaultClosing ?? receiverType, reference.Receiver, throughClosing: reference.DefaultClosing is not null);
        return CalleeName(name ?? LocalNames.Of(reference.Method), arguments, parameters) + AbstractDispatch.RouteTypeArguments(name, EmitTypeArguments(arguments, parameters));
    }

    private static string CalleeName(
        string declaredName, IReadOnlyList<IMistType> typeArguments, IReadOnlyList<TypeParameter>? parameters)
    {
        if(TypeNameEmitter.SpecializedCallName(typeArguments, parameters, out _, declaredName) is { } specialized)
        {
            return specialized;
        }

        return MonomorphReference.MethodWidths([.. typeArguments.Select(TypeNameEmitter.Closed)], parameters) is { } widths
            ? MonomorphSet.SpecializedName(declaredName, widths)
            : IdentifierSpelling.Of(declaredName);
    }

    internal static string EmitTypeArguments(
        IReadOnlyList<IMistType> typeArguments, IReadOnlyList<TypeParameter>? parameters = null)
    {
        IReadOnlyList<IMistType> opened = [];
        if(TypeNameEmitter.SpecializedCallName(typeArguments, parameters, out var specializedCount) is not null)
        {
            opened = UnionSpecialization.OpenedIn(UnionSpecialization.MethodDeclaring(parameters)!, [.. typeArguments.TakeLast(specializedCount).Select(TypeNameEmitter.Closed)]);
            typeArguments = [.. typeArguments.SkipLast(specializedCount)];
            parameters = [.. parameters!.SkipLast(specializedCount)];
        }

        if(typeArguments.Count == 0)
        {
            return ConfinedParts.Arguments(opened);
        }

        // A pack argument is not written: the specialization already fixed the width, and its
        // elements stand where the pack did.
        var closed = typeArguments.Select(TypeNameEmitter.Closed).ToList();

        if(MonomorphReference.MethodWidths(closed, parameters) is not null)
        {
            return MonomorphReference.SpecializedArguments(closed, parameters!, TypeNameEmitter.Emit);
        }

        var spelled = typeArguments
            .Select((argument, ordinal) => (Argument: argument, Closed: closed[ordinal], Parameter: parameters is not null && ordinal < parameters.Count ? parameters[ordinal] : null))
            .Where(slot => slot.Parameter is null || !SlotRoutes.IsValueRouted(slot.Parameter))
            .Select(slot =>
            {
                if(slot.Closed is LiftedType lifted && slot.Parameter?.Domain is { } domain
                    && DependentCarrierNames.Carrier(domain, lifted) is { } carrier)
                {
                    return TypeNames.Of("", carrier);
                }

                return slot.Parameter is { } parameter && TypeNameEmitter.ContainsUnknown(slot.Closed) && AbstractCallTypes.DependsOnAbstractParameter(parameter)
                    ? TypeNameEmitter.EmitNominal(slot.Argument)
                    : TypeNameEmitter.Emit(slot.Argument);
            });

        var fillers = parameters is null
            ? []
            : SlotLift.Fillers(typeArguments, parameters).Select(TypeNameEmitter.Emit);
        var written = spelled.Concat(fillers).Concat(opened.Select(TypeNameEmitter.Emit)).ToList();

        return written.Count == 0 ? "" : $"<{string.Join(", ", written)}>";
    }

    internal static string EmitLiteral(LiteralExpression literal)
    {
        if(literal.Value is null)
        {
            return "null";
        }

        return literal.Value switch
        {
            string s => $"\"{s}\"",
            float f => $"{f.ToString("R", CultureInfo.InvariantCulture)}f",
            double d => EmitDoubleLiteral(d),
            decimal m => $"{m.ToString(CultureInfo.InvariantCulture)}m",
            bool b => b ? "true" : "false",
            char c => c is >= ' ' and <= '~' and not ('\'' or '\\' or '"')
                ? $"'{c}'"
                : DependentCarrierNames.Literal(c),
            var value when IntegralConstant.Of(value) is { } integral => EmitIntegerLiteral(integral, literal.Type),
            _ => Convert.ToString(literal.Value, CultureInfo.InvariantCulture)!,
        };
    }

    /// <summary>
    /// Suffixed because C# reads a bare integer literal as <c>int</c>, which fails to compile where the
    /// target type requires a wider or unsigned representation.
    /// </summary>
    private static string EmitIntegerLiteral(Int128 value, IMistType type)
    {
        var digits = value.ToString(CultureInfo.InvariantCulture);
        var typeName = type is MemberType mt ? mt.Name : "";
        return typeName switch
        {
            "UInt64" => $"{digits}UL",
            "Int64" => $"{digits}L",
            "UInt32" => $"{digits}U",
            _ => digits,
        };
    }

    private static string EmitDoubleLiteral(double d)
    {
        var text = d.ToString("R", CultureInfo.InvariantCulture);
        if(!text.Contains('.') && !text.Contains('E'))
        {
            return text + ".0";
        }

        return text;
    }

    /// <summary>
    /// Binding drops the parentheses source wrote, so they have to be re-derived here: a negated
    /// conjunction arrives as a negation OF a conjunction, and written bare it is C# for a
    /// conjunction of a negation. A type test is ranked with C#'s relational operators, the
    /// precedence no <see cref="BinaryOperatorKind"/> names.
    /// </summary>
    private static void EmitSubExpression(
        Expression child, int operatorPrecedence, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(GetPrecedence(child) < operatorPrecedence || (IsBareStorage(child) && boundParts?.ContainsKey(child) != true))
        {
            writer.Append("(");
            EmitExpression(child, writer, diagnostics);
            writer.Append(")");
            return;
        }

        EmitExpression(child, writer, diagnostics);
    }

    internal static string RenderCondition(Expression condition, int operatorPrecedence, DiagnosticBag diagnostics)
    {
        var scratch = new CSharpWriter();
        EmitCondition(condition, operatorPrecedence, scratch, diagnostics);
        return scratch.ToString();
    }

    private static void EmitCondition(Expression condition, int operatorPrecedence, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(!DynamicOperands.Is(condition))
        {
            EmitSubExpression(condition, operatorPrecedence, writer, diagnostics);
            return;
        }

        writer.Append("(bool)");
        EmitSubExpression(condition, PrefixPrecedence, writer, diagnostics);
    }

    private static int GetPrecedence(Expression expression)
    {
        return expression switch
        {
            BinaryExpression or UnaryExpression when NarrowArithmetic.Promotes(expression.Type) => int.MaxValue,
            BinaryExpression binary => GetPrecedence(binary.OperatorKind),
            UnaryExpression => PrefixPrecedence,
            ResultIdentityExpression identity => GetPrecedence(identity.Operand),
            CloneExpression clone when CloneDemand.IsSkipped(clone) => GetPrecedence(clone.Source),
            LiteralExpression negative when EmitLiteral(negative).StartsWith('-') => PrefixPrecedence,
            InvocationExpression drop when TaskResult.Dropped(drop) is not null => PrefixPrecedence,
            _ when IsFlagChange(expression) => int.MaxValue,
            _ when CompletesPromoted(expression) && !blockingAwaits => PrefixPrecedence,
            IsPatternExpression => RelationalPrecedence,
            AsExpression { Kind: AsConversionKind.Identity } identity => GetPrecedence(identity.Operand),
            SwitchExpression => SwitchPrecedence,
            CoalesceExpression => CoalescePrecedence,
            FlagsLiteralExpression { Elements.Count: 0 } => PrefixPrecedence,
            FlagReadExpression => GetPrecedence(BinaryOperatorKind.Equal),
            LambdaExpression or AssignmentExpression or CompoundAssignmentExpression { IncrementForm: IncrementForm.None } => AssignmentPrecedence,
            CompoundAssignmentExpression { IncrementForm: IncrementForm.Prefix } => PrefixPrecedence,
            _ => int.MaxValue,
        };
    }

    internal static int GetPrecedence(BinaryOperatorKind kind)
    {
        return kind switch
        {
            BinaryOperatorKind.LogicalOr => 2,
            BinaryOperatorKind.LogicalAnd => 3,
            BinaryOperatorKind.BitwiseOr => 3,
            BinaryOperatorKind.ExclusiveOr => 3,
            BinaryOperatorKind.BitwiseAnd => 3,
            BinaryOperatorKind.LeftShift or BinaryOperatorKind.RightShift => 5,
            BinaryOperatorKind.Equal or BinaryOperatorKind.NotEqual => 4,
            BinaryOperatorKind.LessThan or BinaryOperatorKind.GreaterThan or
            BinaryOperatorKind.LessThanOrEqual or BinaryOperatorKind.GreaterThanOrEqual => RelationalPrecedence,
            BinaryOperatorKind.Add or BinaryOperatorKind.Subtract or
            BinaryOperatorKind.Concatenate => 6,
            BinaryOperatorKind.Multiply or BinaryOperatorKind.Divide or
            BinaryOperatorKind.Modulo => 7,
            _ => 0,
        };
    }

    private static string MapBinaryOperator(BinaryOperatorKind kind)
    {
        return kind switch
        {
            BinaryOperatorKind.Add => "+",
            BinaryOperatorKind.Subtract => "-",
            BinaryOperatorKind.Multiply => "*",
            BinaryOperatorKind.Divide => "/",
            BinaryOperatorKind.Modulo => "%",
            BinaryOperatorKind.BitwiseAnd => "&",
            BinaryOperatorKind.BitwiseOr => "|",
            BinaryOperatorKind.ExclusiveOr => "^",
            BinaryOperatorKind.LeftShift => "<<",
            BinaryOperatorKind.RightShift => ">>",
            BinaryOperatorKind.Equal => "==",
            BinaryOperatorKind.NotEqual => "!=",
            BinaryOperatorKind.LessThan => "<",
            BinaryOperatorKind.GreaterThan => ">",
            BinaryOperatorKind.LessThanOrEqual => "<=",
            BinaryOperatorKind.GreaterThanOrEqual => ">=",
            BinaryOperatorKind.LogicalAnd => "&&",
            BinaryOperatorKind.LogicalOr => "||",
            BinaryOperatorKind.Concatenate => "+",
            _ => EmissionDiagnostics.Fallback("binary operator", kind.ToString(), "/* unknown op */"),
        };
    }

    private static string MapUnaryOperator(UnaryOperatorKind kind)
    {
        return kind switch
        {
            UnaryOperatorKind.BitwiseNot => "~",
            UnaryOperatorKind.Negate => "-",
            UnaryOperatorKind.LogicalNot => "!",
            UnaryOperatorKind.FromEnd => "^",
            _ => EmissionDiagnostics.Fallback("unary operator", kind.ToString(), "/* unknown unary */"),
        };
    }
}