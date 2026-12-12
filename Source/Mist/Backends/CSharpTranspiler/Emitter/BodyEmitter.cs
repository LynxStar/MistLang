using System.Globalization;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// Emission is where an unresolved node becomes a user-facing problem, which is why a
/// <see cref="DiagnosticBag"/> travels with the writer: the binder parks sentinels deliberately, and
/// writing one out is the moment that turns into C# that will not compile. See
/// <see cref="BackendDiagnostics.UnsupportedExpression"/>.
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

    public static void EmitBlock(Block block, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        EmitBlock(block, [], writer, diagnostics);
    }

    public static void EmitBlock(
        Block block, IEnumerable<string> parameterNames, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        using var emission = EmissionDiagnostics.Enter(diagnostics, block.Node);
        using var names = LocalNames.Enter(block, parameterNames);
        using var capturedReceivers = CapturedReceivers.Enter(block);
        using var lifetimes = LifetimeLowering.Enter(block);
        using var reach = UnitHoisting.Enter(block);
        using var locals = EnterCaptureLocals(block);
        using var receivers = LocalReceiverReach.Enter(block, EnclosingType);
        using var stamps = RegisterStamps(block, writer);

        foreach(var (temp, flag, type) in LifetimeLowering.Renewed(block))
        {
            writer.WriteLine($"if ({flag})");

            using(writer.Block())
            {
                writer.WriteLine($"{flag} = false;");
                EmitRelease(temp, type, writer);
            }
        }

        EmitStatements(block.Statements, 0, writer, diagnostics);
    }

    /// <summary>
    /// A method body, with the drops its OWNED parameters oblige. The caller handed those values over,
    /// so the body owes the release; the nesting gives the same reverse order a block's own bindings
    /// get, for the same reason.
    /// </summary>
    public static void EmitMethodBody(
        Method method, Block body, CSharpWriter writer, DiagnosticBag diagnostics, Func<Parameter, string>? spell = null,
        MemberType? owner = null, IEnumerable<string>? additionalParameterNames = null, bool capturesContext = false)
    {
        var previous = EnclosingType;
        EnclosingType = owner ?? method.DeclaringType ?? previous;
        try
        {
            using var keys = capturesContext ? null : ContextKeyWitnesses.Entering(method);
            using var extension = method.DeclaringBlock is { } block ? ReceiverSpelling.EnterExtension(block) : null;
            using var names = LocalNames.Enter(body, method.ParametersList.Select(parameter => parameter.Name)
                .Concat(method.ContextBindingsList.Select(binding => binding.Identifier))
                .Concat(additionalParameterNames ?? []));
            using var capturedReceivers = CapturedReceivers.Enter(body);
            var holder = owner is ConcreteType concrete && concrete.MethodsList.Contains(method) ? concrete : null;
            using var lifetimes = LifetimeLowering.Enter(body, method, holder);
            using var reach = UnitHoisting.Enter(body);
            EmitContextBindings(method, writer);
            var writeBacks = CapturedReceivers.EmitParameters(method, spell, writer);
            writeBacks.AddRange(Held(method, body, spell, holder, writer));
            EmitWrapped(writeBacks, 0, () => EmitBlock(body, writer, diagnostics), writer);
        }
        finally
        {
            EnclosingType = previous;
        }
    }

    public static void EmitSynchronousMethodBody(
        Method method, Block body, CSharpWriter writer, DiagnosticBag diagnostics, MemberType? owner = null)
    {
        var enclosing = blockingAwaits;
        blockingAwaits = true;

        try
        {
            EmitMethodBody(method, body, writer, diagnostics, owner: owner);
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
        LocalFunctionStatement function, Func<Parameter, string> spell, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var enclosing = blockingAwaits;
        var enclosingReturns = returnsUnit;
        blockingAwaits = false;
        returnsUnit = false;

        try
        {
            EmitMethodBody(function.Function, function.Body, writer, diagnostics, spell, capturesContext: true);
        }
        finally
        {
            blockingAwaits = enclosing;
            returnsUnit = enclosingReturns;
        }
    }

    /// <summary>
    /// A `with Type name` clause read at body entry. Emitted whether the body uses the name or not:
    /// the clause is what makes the method a context CONSUMER, and a transparent intermediate declares
    /// one precisely so the value stays reachable through it.
    /// </summary>
    private static void EmitContextBindings(Method method, CSharpWriter writer)
    {
        if(method.ContextBindingsList.Count > 0)
        {
            ContextLowering.Require();
        }

        foreach(var binding in method.ContextBindingsList)
        {
            var type = TypeNameEmitter.Emit(binding.ContextType);
            var peek = ContextKeyWitnesses.Held(binding.ContextType) is { } held
                ? $"MistContext.Peek({held})"
                : $"MistContext.Peek<{TypeNameEmitter.EmitContextKey(binding.ContextType)}>()";

            writer.WriteLine($"var {IdentifierSpelling.Of(binding.Identifier)} = ({type}){peek};");
        }
    }

    private static List<(string? Flag, string Release)> Held(
        Method method, Block body, Func<Parameter, string>? spell, ConcreteType? owner, CSharpWriter writer)
    {
        var held = new List<(string?, string)>();

        foreach(var (parameter, release) in DropInsertion.ReleasedParameters(method, body, LifetimeLowering.Active))
        {
            var flag = release is LifetimeRelease.Guarded ? LifetimeLowering.Flag(parameter, owned: true, writer) : null;
            var name = spell?.Invoke(parameter) ?? IdentifierSpelling.Of(parameter.Name);
            held.Add((flag, Released(CapturedReceivers.ParameterRead(parameter) ?? name, parameter.Type)));
        }

        if(owner is not null)
        {
            foreach(var (field, release) in Enumerable.Reverse(DropInsertion.ReleasedFields(method, owner, LifetimeLowering.Active)))
            {
                var flag = release is LifetimeRelease.Guarded ? LifetimeLowering.Flag(field, owned: true, writer) : null;
                held.Add((flag, DropInsertion.FieldDrop(field)));
            }
        }

        return held;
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
    /// A declaration that still owns a droppable value at the end of the scope takes the REST OF THE
    /// BLOCK as the body of a try, with the drop in its finally, so the emission recurses rather than
    /// looping.
    /// <para>
    /// The nesting is what gives reverse declaration order, each drop sitting inside the try of every
    /// binding declared before it. try/finally rather than a trailing statement because the drop has to
    /// survive a return or a throw from inside, which no trailing statement does.
    /// </para>
    /// </summary>
    private static void EmitStatements(
        IReadOnlyList<Statement> statements, int index, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        for(var i = index; i < statements.Count; i++)
        {
            var awaitFollows = statements[i] switch
            {
                LocalDeclarationStatement lease => AwaitPrecedesRead(lease, statements.Skip(i + 1)),
                ForStatement { Initializer: LocalDeclarationStatement lease } loop => AwaitFollows(loop, lease),
                _ => false,
            };
            if(LifetimeLowering.Lend(statements[i], writer, awaitFollows) is { Count: > 0 } lent)
            {
                List<(string?, string)> held = [.. lent.Select(value => ((string?)value.Flag, Released(value.Temp, value.Type)))];

                if(statements[i] is ReturnStatement or IfStatement or WhileStatement or ForStatement or ForEachStatement
                    || (statements[i] is ExpressionStatement evaluated && !DropInsertion.IsDiscardedTask(evaluated.Expression)))
                {
                    EmitWrapped(held, 0, () => EmitStatements([statements[i]], 0, writer, diagnostics), writer);
                    continue;
                }

                EmitWrapped(held, 0, () => EmitStatements(statements, i, writer, diagnostics), writer);
                return;
            }

            if(statements[i] is LocalDeclarationStatement declaration)
            {
                if(LifetimeLowering.ReleaseOf(declaration, Remainder(statements, i + 1), awaitFollows) is not LifetimeRelease.None and var release)
                {
                    var guard = LifetimeLowering.Declare(declaration, release, writer, diagnostics, awaitFollows);
                    EmitWrapped([(guard, Released(LocalNames.Of(declaration.Local), declaration.Local.Type))], 0, () => EmitStatements(statements, i + 1, writer, diagnostics), writer);
                    return;
                }

                EmitStatement(declaration, writer, diagnostics, awaitFollows);
                continue;
            }

            if(statements[i] is TupleDeconstructionStatement deconstruction
                && deconstruction.Targets.Any(target => LifetimeLowering.Active.ReleaseOf(target) is not LifetimeRelease.None))
            {
                EmitStatement(deconstruction, writer, diagnostics);
                var held = new List<(string?, string)>();

                foreach(var target in deconstruction.Targets.Where(target => LifetimeLowering.Active.ReleaseOf(target) is not LifetimeRelease.None))
                {
                    held.Add((LifetimeLowering.Flag(target, owned: true, writer), Released(LocalNames.Of(target), target.Type)));
                }

                EmitWrapped(held, 0, () => EmitStatements(statements, i + 1, writer, diagnostics), writer);
                return;
            }

            if(statements[i] is ExpressionStatement discarded
                && DropInsertion.IsDiscardedTask(discarded.Expression))
            {
                EmitDiscardedTask(discarded, statements, i, writer, diagnostics);
                return;
            }

            EmitStatement(statements[i], writer, diagnostics);
        }
    }

    /// <summary>
    /// A task nobody kept still has to complete, so it is bound to a temporary and awaited at scope
    /// exit rather than left running -- the same obligation a named binding carries, and the reason it
    /// takes the same shape. Only reachable in an ASYNC context: a sync one awaits the call where it
    /// stands, so the statement is an await by the time it arrives here and never a bare task.
    /// </summary>
    private static void EmitDiscardedTask(
        ExpressionStatement discarded,
        IReadOnlyList<Statement> statements,
        int index,
        CSharpWriter writer,
        DiagnosticBag diagnostics)
    {
        var name = TemporaryName();

        EmitPatternSequenced(discarded, discarded.Expression, $"var {name} = ", writer, diagnostics);
        writer.WriteLine("try");

        using(writer.Block())
        {
            EmitStatements(statements, index + 1, writer, diagnostics);
        }

        writer.WriteLine("finally");

        using(writer.Block())
        {
            EmitRelease(name, discarded.Expression.Type, writer);
        }
    }

    /// <summary>
    /// What a scope owes a binding on the way out. A task is completed rather than dropped -- that is
    /// what dropping a task means -- and the wait blocks in a sync lambda for the same reason any other
    /// does there.
    /// </summary>
    private static void EmitRelease(string name, IMistType type, CSharpWriter writer)
    {
        writer.WriteLine(Released(name, type));
    }

    private static string Released(string name, IMistType type)
    {
        return DropInsertion.EndChain(name, type, blockingAwaits);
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
        DeclareKeptLocals(statement, writer);
        using var patterns = EnterStatementPatterns(statement, writer);
        using var evaluating = AtStatement((statement as ExpressionStatement)?.Expression, writer, diagnostics);

        switch(statement)
        {
            case ExpressionStatement { Expression: InvocationExpression { Receiver: MemberAccessExpression { IsConditional: true } } conditional }
                when CompletesPromoted(conditional):
                ConditionalAsyncCalls.Emit(conditional, blockingAwaits, statement: true, writer, diagnostics, EmitDirect);
                break;

            case ExpressionStatement { Expression: InvocationExpression { Receiver: MemberAccessExpression { IsConditional: true } } drop }
                when TaskResult.Dropped(drop) is { } task:
                {
                    var present = PresentName(drop);
                    writer.WriteLine($"if ({RenderAt(task, PrefixPrecedence, diagnostics)} is {{ }} {present})");
                    using(writer.Block())
                    {
                        writer.WriteLine($"{Awaited(present)};");
                    }

                    break;
                }

            case ExpressionStatement exprStmt:
                {
                    using var hoisted = EmitHoisted(exprStmt.Expression, writer, diagnostics, discarded: true);

                    if(hoisted.Consumes(exprStmt.Expression))
                    {
                        break;
                    }

                    writer.Write(StatementLead(exprStmt.Expression));

                    if(DiscardedCombinator(exprStmt.Expression, diagnostics) is { } direct)
                    {
                        writer.Append(blockingAwaits ? $"{direct}.GetAwaiter().GetResult()" : $"await {direct}");
                    }
                    else
                    {
                        EmitExpression(exprStmt.Expression, writer, diagnostics);
                    }

                    writer.Append(";");
                    writer.AppendLine();
                    break;
                }

            case ReturnStatement returnStmt:
                EmitReturn(returnStmt, writer, diagnostics);
                break;

            case LocalDeclarationStatement localDecl:
                EmitLocalDeclaration(localDecl, writer, diagnostics, awaitFollows);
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
    }

    private static void EmitOperand(
        Expression operand, Operator? declared, IReadOnlyList<IMistType>? closed, int position, int precedence, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(declared is { Modifiers.IsIntrinsic: false } && position < declared.ParametersList.Count
            && (OverloadPinning.CastFor(operand, declared.ParametersList[position], closed?[position] ?? declared.ParametersList[position].Type, declared)
                ?? InheritedStructOperands.Conversion(operand.Type, closed?[position] ?? declared.ParametersList[position].Type)) is { } pinned)
        {
            writer.Append($"(({pinned})");
            EmitSubExpression(operand, PrefixPrecedence, writer, diagnostics);
            writer.Append(")");
            return;
        }

        EmitSubExpression(operand, precedence, writer, diagnostics);
    }

    private static string Concatenated(Expression operand, int precedence, DiagnosticBag diagnostics)
    {
        return InvariantCulture.Fixes(operand.Type)
            ? RenderAt(operand, precedence, diagnostics)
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

        var receiverType = carrierReceiver ?? (invocation.Receiver is MemberAccessExpression reached ? reached.Receiver.Type : method.DeclaringType);
        var witnesses = DefaultWitnesses.MethodArguments(method, typeArguments, receiverType, invocation.ContextTypes);
        var slots = CallSlotArguments(invocation, diagnostics);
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

    internal static void EmitArguments(
        IReadOnlyList<Expression> arguments,
        IReadOnlyList<Parameter>? parameters,
        IReadOnlyList<IMistType>? parameterTypes,
        CSharpWriter writer,
        DiagnosticBag diagnostics,
        Method? callee = null)
    {
        EmitLocalReceiver(callee, HasArguments(arguments, parameters), writer);

        // The call site is FLAT and the parameter is one tuple, which is the whole of what `params`
        // means on the value side. C# has no such convention, so the arguments the pack absorbs are
        // packed here -- the one place that knows both how many there are and where they end.
        if(parameters is not null && FlattenedTupleSlot(parameters) is { } flattened)
        {
            EmitFlattened(arguments, parameters, parameterTypes, flattened, writer, diagnostics, callee);
            return;
        }

        var collected = Collected(arguments, parameters, parameterTypes);

        for(var i = 0; i < arguments.Count; i++)
        {
            if(i > 0)
            {
                writer.Append(", ");
            }

            if(parameters is not null && i < parameters.Count)
            {
                writer.Append(ArgumentKeywords.For(parameters[i]));
            }

            // A spread that survived binding was PROVABLE rather than expandable: its pack was
            // still symbolic then, and only the specialization fixes the width it stands for.
            if(arguments[i] is SpreadExpression spread && TupleWidth(spread.Operand.Type) is { } width)
            {
                EmitTupleElements(spread.Operand, width, writer, diagnostics);
                continue;
            }

            EmitArgument(arguments[i],
                parameters is not null && i < parameters.Count ? parameters[i] : null,
                collected is var (slot, element) && i >= slot ? element : parameterTypes is not null && i < parameterTypes.Count ? parameterTypes[i] : null,
                writer, diagnostics, callee);
        }
    }

    /// <summary>
    /// The params collection's slot and element when the call passes its arguments one by one, as the binder decides it
    /// (<see cref="ImplicitConversions.AtParameters"/>), so each enters the element rather than the collection.
    /// </summary>
    internal static (int Slot, IMistType Element)? Collected(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, IReadOnlyList<IMistType>? parameterTypes)
    {
        if(parameters is null || ValuePack.FlattenedSlot(parameters) is not { } flattened || flattened != parameters.Count - 1)
        {
            return null;
        }

        var collection = parameterTypes is not null && flattened < parameterTypes.Count ? parameterTypes[flattened] : parameters[flattened].Type;

        return ParamsCollection.ElementOf(collection) is { } element
            && (arguments.Count != parameters.Count || !ParamsCollection.IsHandedWhole(arguments[flattened].Type))
                ? (flattened, element)
                : null;
    }

    internal static void EmitArgument(
        Expression argument, Parameter? parameter, IMistType? closedTarget,
        CSharpWriter writer, DiagnosticBag diagnostics, Method? callee)
    {
        using var throughBase = parameter?.Modifier.Direction is null or ByRefDirection.None ? null : LocatingThroughBase(argument);

        if(EmitTrackedArgument(argument, parameter, callee, writer, diagnostics))
        {
            return;
        }

        if(parameter is not null && LendingConvention.ByLocation(parameter))
        {
            EmitLocation(argument, writer, diagnostics);
            return;
        }

        if(EmitLentCopy(argument, parameter, writer, diagnostics))
        {
            return;
        }

        if(parameter is not null && InvariantCulture.Writes(callee, parameter) && InvariantCulture.WritesText(argument.Type))
        {
            writer.Append(InvariantCulture.Written(RenderAt(argument, PostfixPrecedence, diagnostics), argument.Type));
            return;
        }

        if(callee?.Modifiers.IsIntrinsic == true || callee?.Modifiers.IsClrProjected == true)
        {
            // A projected CLR member may expect a nominal delegate where its Mist target is func.
            var arrayStorage = parameter is not null && LendingConvention.PassesLocation(parameter)
                ? null : CapturedReceivers.ArrayViewStorage(argument.Type, callee.ReturnType);
            var tracking = StartTrackingArray(arrayStorage, writer);
            EmitCoerced(argument, parameter?.Type, writer, diagnostics, entered: closedTarget);
            FinishTrackingArray(tracking, writer);
            return;
        }

        if(EmitUnitResult(argument, parameter, closedTarget, writer, diagnostics))
        {
            return;
        }

        if(parameter is not null
            && OverloadPinning.CastFor(argument, parameter, closedTarget ?? parameter.Type, callee) is { } pinned)
        {
            writer.Append($"(({pinned})");
            if(argument is LambdaExpression)
            {
                writer.Append("(");
            }

            EmitSubExpression(argument, PrefixPrecedence, writer, diagnostics);
            if(argument is LambdaExpression)
            {
                writer.Append(")");
            }

            writer.Append(")");
            return;
        }

        EmitCoerced(argument, closedTarget ?? parameter?.Type, writer, diagnostics);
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

    /// <summary>
    /// <c>with(x) { ... }</c>: the value is made ambient for the block and dropped on the way out,
    /// whichever way the block leaves -- hence try/finally, which is the only C# that survives a
    /// return or a throw from inside.
    /// <para>
    /// Evaluated into a temporary first, because the same instance is pushed, popped and dropped and
    /// the expression must run once.
    /// </para>
    /// <para>
    /// BRACED, so that the binding is scoped to the block Mist scoped it to. Without this the local
    /// lands in the enclosing method and two sibling `with`s binding the same name collide, as does a
    /// `with` beside an ordinary block reusing it.
    /// </para>
    /// </summary>
    private static void EmitWithBlock(
        WithBlockStatement withBlock, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        using(writer.Block())
        {
            EmitWithScope(withBlock, writer, diagnostics);
        }
    }

    private static void EmitWithScope(
        WithBlockStatement withBlock, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        ContextLowering.Require();

        var binding = withBlock.Binding;
        var bound = binding is not null ? LocalNames.Of(binding) : TemporaryName();

        // The KEY the value is filed under, which a form may have written and which is not the
        // value's own type -- see WithBlockStatement.KeyType. The drop below still asks the VALUE
        // what it owes, those being different questions about the same instance.
        var keyed = ContextKeyWitnesses.Held(withBlock.KeyType);
        var type = keyed ?? TypeNameEmitter.EmitContextKey(withBlock.KeyType);
        EvaluateAhead(withBlock.Captures, writer, diagnostics);

        EmitPatternSequenced(withBlock, withBlock.Value, $"var {bound} = ", writer, diagnostics);
        var plan = LifetimeLowering.Active;
        var owning = binding is not null && plan.Covers(binding) ? binding : null;
        var flag = owning is null ? null : LifetimeLowering.Flag(owning, owned: true, writer);
        using var scopedFlag = LifetimeLowering.EnterScope(withBlock, writer);
        writer.WriteLine(keyed is null ? $"MistContext.Push<{type}>({bound});" : $"MistContext.Push({type}, {bound});");
        writer.WriteLine("try");

        using(writer.Block())
        {
            EmitBlock(withBlock.Body, writer, diagnostics);
        }

        writer.WriteLine("finally");

        using(writer.Block())
        {
            writer.WriteLine(keyed is null ? $"MistContext.Pop<{type}>();" : $"MistContext.Pop({type});");

            if(plan.ReleaseAt(withBlock) is var (held, release))
            {
                EmitScopeRelease(held, release, withBlock.Value, writer);
            }
            else if(owning is not null)
            {
                if(plan.ReleaseOf(owning) is not LifetimeRelease.None)
                {
                    EmitGuarded(flag, $"{DropInsertion.DropChain(bound, withBlock.Value.Type)};", writer);
                }
            }
            else if(!plan.Tiers.IsView(withBlock) && DropInsertion.ReleasesInstalled(withBlock.Value.Type))
            {
                writer.WriteLine($"{DropInsertion.DropChain(bound, withBlock.Value.Type)};");
            }
        }
    }

    /// <summary>
    /// A with given a value something else in the body holds releases it through that holder: what the
    /// holder still owns when the scope ends, under its flag where it has one, which the release clears
    /// so the holder's own scope does not release it again.
    /// </summary>
    private static void EmitScopeRelease(object held, LifetimeRelease release, Expression value, CSharpWriter writer)
    {
        var (name, type) = held switch
        {
            LocalVariable local => (LocalNames.Of(local), local.Type),
            Parameter parameter when value is LocalReferenceExpression { Local: { } reached } && ReferenceEquals(reached.Parameter, parameter)
                => (LocalNames.Of(reached), parameter.Type),
            Parameter parameter => (IdentifierSpelling.Of(parameter.Name), parameter.Type),
            Field field => ($"this.{IdentifierSpelling.Of(field.Name)}", field.Type),
            _ => throw new InvalidOperationException($"ICE: a with scope cannot release a {held.GetType().Name}."),
        };

        if(LifetimeLowering.FlagOf(held) is { } flag)
        {
            writer.WriteLine($"if ({flag})");

            using(writer.Block())
            {
                writer.WriteLine($"{flag} = false;");
                writer.WriteLine($"{DropInsertion.DropChain(name, type)};");
            }
        }
        else if(release is not LifetimeRelease.None)
        {
            writer.WriteLine($"{DropInsertion.DropChain(name, type)};");
        }
    }

    private static void EmitWhile(WhileStatement whileStmt, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var guards = GuardChain.Split(whileStmt.Condition);

        if(guards.Count == 1 && UnitHoisting.Plan(whileStmt.Condition).IsEmpty)
        {
            writer.Write("while (");
            EmitExpression(whileStmt.Condition, writer, diagnostics);
            writer.Append(")");
            writer.AppendLine();

            using(writer.Block())
            {
                EmitBlock(whileStmt.Body, writer, diagnostics);
            }

            return;
        }

        writer.WriteLine("while (true)");
        using(writer.Block())
        {
            GuardChain.EmitBreaks(guards, writer, diagnostics);
            EmitBlock(whileStmt.Body, writer, diagnostics);
        }
    }

    /// <summary>
    /// Each target spelled with its own type rather than through <c>var</c>, so both Mist forms lower to
    /// one shape and the types are the ones the MODEL resolved -- a <c>var</c> form would hand the choice
    /// back to C#'s inference, which types a target by the element as C# sees it and not as Mist does.
    /// </summary>
    private static void EmitDeconstruction(
        TupleDeconstructionStatement deconstruction, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        EvaluateAhead(deconstruction.Captures, writer, diagnostics);
        using var hoisted = PreparePatternValue(deconstruction, deconstruction.Initializer, writer, diagnostics, out var initial);

        var elements = TypeNameEmitter.Closed(deconstruction.Initializer.Type) is ITupleType initialized ? TypeNameEmitter.Expand(initialized.ElementTypes) : null;
        var based = deconstruction.Targets
            .Select((target, i) => deconstruction.ElementConversions[i] is null && elements is not null && i < elements.Count ? EnteringBase(elements[i], target.Type) : null)
            .ToList();

        if(deconstruction.ElementConversions.All(conversion => conversion is null) && based.All(entering => entering is null))
        {
            var targets = deconstruction.Targets.Select(
                target => $"{TypeNameEmitter.EmitInferable(target.Type)} {LocalNames.Of(target)}");

            writer.Write($"({string.Join(", ", targets)}) = ");
            EmitPreparedValue(deconstruction.Initializer, initial, writer, diagnostics);
            writer.Append(";");
            writer.AppendLine();
            return;
        }

        var tuple = $"__tuple{deconstruction.Initializer.Node.Span.Start}";

        writer.Write($"{TypeNameEmitter.EmitInferable(deconstruction.Initializer.Type)} {tuple} = ");
        EmitPreparedValue(deconstruction.Initializer, initial, writer, diagnostics);
        writer.Append(";");
        writer.AppendLine();

        for(var i = 0; i < deconstruction.Targets.Count; i++)
        {
            var read = $"{tuple}.Item{i + 1}";
            var value = deconstruction.ElementConversions[i] is { } conversion ? CastLowering.Implicit(conversion, read, diagnostics)
                : based[i] is var (opening, closing) ? $"{opening}{read}{closing}"
                : read;

            writer.WriteLine($"{TypeNameEmitter.EmitInferable(deconstruction.Targets[i].Type)} {LocalNames.Of(deconstruction.Targets[i])} = {value};");
        }
    }

    private static void EmitForEach(ForEachStatement loop, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var conversion = loop.ElementConversion;
        var yielded = conversion is null ? EnumerableElement.Of(loop.Collection.Type) : null;
        var based = yielded is null ? null : EnteringBase(yielded, loop.Variable.Type);
        var binding = LocalNames.Binding(loop.Variable);
        var element = conversion is not null ? $"__element{conversion.Node.Span.Start}" : based is null ? binding : TemporaryName();
        EvaluateAhead(loop.Captures, writer, diagnostics);

        using(EmitHoisted(loop.Collection, writer, diagnostics))
        {
            writer.Write($"foreach ({TypeNameEmitter.EmitInferable(conversion?.Operand.Type ?? (based is null ? loop.Variable.Type : yielded!))} {element} in ");
            EmitExpression(loop.Collection, writer, diagnostics);
            writer.Append(")");
            writer.AppendLine();
        }

        using(writer.Block())
        {
            if(conversion is not null)
            {
                writer.WriteLine($"{TypeNameEmitter.EmitInferable(loop.Variable.Type)} {binding} = {CastLowering.Implicit(conversion, element, diagnostics)};");
            }
            else if(based is var (opening, closing))
            {
                writer.WriteLine($"{TypeNameEmitter.EmitInferable(loop.Variable.Type)} {binding} = {opening}{element}{closing};");
            }

            CapturedReceivers.EmitBinding(loop.Variable, binding, writer);
            EmitBlock(loop.Body, writer, diagnostics);
        }
    }

    private static void EmitIf(IfStatement ifStmt, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(GuardChain.Split(ifStmt.Condition) is { Count: > 1 } guards)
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
            EmitBlock(ifStmt.ThenBranch, writer, diagnostics);
        }

        if(ifStmt.ElseBranch is IfStatement bindingElseIf
            && (bindingElseIf.ConditionBinds || !UnitHoisting.Plan(bindingElseIf.Condition).IsEmpty))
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
            EmitExpression(initExpr.Expression, writer, diagnostics);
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
            writer.Append(StatementLead(forStmt.Iterator));
            EmitExpression(forStmt.Iterator, writer, diagnostics);
        }

        writer.Append(")");
        writer.AppendLine();
        using(writer.Block())
        {
            EmitBlock(forStmt.Body, writer, diagnostics);
        }
    }

    internal static void EmitExpression(Expression expression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(BoundPart(expression, writer) || TryEmitEndingValue(expression, writer, diagnostics))
        {
            return;
        }

        using var emission = EmissionDiagnostics.Enter(diagnostics, expression.Node);

        if(EmitEvaluatingCaptures(expression, writer, diagnostics))
        {
            return;
        }

        if(LifetimeLowering.Captured(expression) is { } receiver)
        {
            writer.Append("MistOwnership.Present(");
            EmitExpression(expression, writer, diagnostics);
            writer.Append($", out var {receiver})");
            return;
        }

        if(LifetimeLowering.LentAt(expression) is var (temp, flag))
        {
            writer.Append($"MistOwnership.Taken({temp} = ");
            EmitMarked(expression, writer, diagnostics);
            writer.Append($", ref {flag})");
            return;
        }

        EmitMarked(expression, writer, diagnostics);
    }

    private static void EmitMarked(Expression expression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(LifetimeLowering.MarksAfter(expression) is { Count: > 0 } marks)
        {
            LifetimeLowering.Open(marks, writer);
            EmitUnmarked(expression, writer, diagnostics);
            LifetimeLowering.Close(marks, writer);
            return;
        }

        EmitUnmarked(expression, writer, diagnostics);
    }

    private static void EmitUnmarked(Expression expression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(UnitHoisting.Substitution(expression) is { } substituted)
        {
            writer.Append(substituted);
            return;
        }

        if(!CompletesPromoted(expression))
        {
            EmitUnchecked(expression, writer, diagnostics);
        }
        else if(expression is InvocationExpression { Receiver: MemberAccessExpression { IsConditional: true } } conditional)
        {
            ConditionalAsyncCalls.Emit(conditional, blockingAwaits, statement: false, writer, diagnostics, EmitDirect);
        }
        else if(blockingAwaits)
        {
            EmitDirect(expression, writer, diagnostics);
            writer.Append(".GetAwaiter().GetResult()");
        }
        else
        {
            writer.Append("await ");
            EmitDirect(expression, writer, diagnostics);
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
            InvocationExpression invocation => AsyncPromotion.IsPromoted(invocation.Method),
            IndexExpression { Slice.Method: { } slice } => AsyncPromotion.IsPromoted(slice),
            _ => false,
        };
    }

    private static void EmitDirect(Expression expression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(EmitTupleCopy(expression, writer, diagnostics))
        {
            return;
        }

        switch(expression)
        {
            case ResultIdentityExpression identity:
                EmitExpression(identity.Operand, writer, diagnostics);
                break;

            case ResultConstructionExpression construction:
                ResultLowering.EmitConstruction(construction, writer, diagnostics);
                break;

            // A lift needs a task built around a value C# has no other way to wrap; a suppression needs
            // nothing at all, the operand already being the task and this having only kept the sync
            // context from awaiting it.
            case AsyncExpression { IsLift: false } suppression:
                EmitExpression(suppression.Operand, writer, diagnostics);
                break;

            case AsyncExpression lift:
                var needsAwait = AsyncLifts.NeedsAwait(lift.Operand);
                writer.Append(needsAwait
                    ? "System.Threading.Tasks.Task.Run(async () => "
                    : "System.Threading.Tasks.Task.Run(() => ");
                var enclosingBlocking = blockingAwaits;
                blockingAwaits = false;
                try
                {
                    EmitExpression(lift.Operand, writer, diagnostics);
                }
                finally
                {
                    blockingAwaits = enclosingBlocking;
                }

                writer.Append(")");
                break;

            // A SYNC LAMBDA CANNOT BE AWAITED IN, and cannot be promoted either: its delegate type is
            // fixed by the position it fills, so making it async would change that type. The wait
            // therefore blocks. It is the one place this backend cannot honour a sync context with an
            // await, and it is safe here only because nothing installs a synchronization context.
            // The block becomes a lambda C# can run, since it is a body wanted as a value and C# has no
            // other way to spell one. A value task is CONSTRUCTED FROM that task rather than run
            // separately: ValueTask has no Run of its own, and wrapping is what its constructor is for.
            case AsyncBlockExpression asyncBlock:
                writer.Append(asyncBlock.IsValueTask
                    ? $"new {TypeNameEmitter.Emit(asyncBlock.Type)}(System.Threading.Tasks.Task.Run(() =>"
                    : "System.Threading.Tasks.Task.Run(() =>");
                writer.AppendLine();

                using(writer.Block())
                {
                    EmitReturningUnit(false, asyncBlock.Body, writer, diagnostics);
                }

                writer.Append(asyncBlock.IsValueTask ? "))" : ")");
                break;

            case CloneExpression clone:
                EmitClone(clone, writer, diagnostics);
                break;

            case InvocationExpression drop when TaskResult.Dropped(drop) is { } task:
                EmitTaskDrop(drop, task, writer, diagnostics);
                break;

            case InvocationExpression caught when ClrCatch.Is(caught.Method):
                ClrCatchEmitter.Emit(caught, writer, diagnostics);
                break;

            case InvocationExpression respelled when IntrinsicCalls.Respells(respelled.Method):
                {
                    var access = respelled.Receiver as MemberAccessExpression;

                    writer.Append(IntrinsicCalls.Rewrite(
                        respelled.Method!,
                        access is null ? null : RenderAt(access.Receiver, PostfixPrecedence, diagnostics),
                        access?.Receiver.Type,
                        [.. respelled.Arguments.Select(argument => RenderAt(argument, PostfixPrecedence, diagnostics))],
                        access is { IsConditional: true }));
                    break;
                }

            case InvocationExpression { Method: { Modifiers.IsIntrinsic: true } unsupplied } missing
                when !IntrinsicSupply.Supplies(unsupplied):
                ReportMissingIntrinsic(DiagnosticSnapshot.Symbol(unsupplied, IntrinsicSupply.Describe(unsupplied)), missing.Node, writer, diagnostics);
                break;

            case InvocationExpression sibling when IsBlockSibling(sibling):
                EmitSiblingCall(sibling, writer, diagnostics);
                break;

            case InvocationExpression { Receiver: MemberAccessExpression { IsConditional: false } extended } extension
                when ExtensionCalls.Carrier(extension.Method) is { } carrier:
                if(SlotBindings(extension) is { Count: > 0 } carried)
                {
                    EmitBoundCall(carried, () => EmitCarrierCall(extension, extended, carrier, writer, diagnostics), writer, diagnostics);
                    break;
                }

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
                RefuseConditionalLocation(invocation, diagnostics);
                if(UnsafeReach.Call(invocation, receiver => RenderAt(receiver, PostfixPrecedence, diagnostics)) is { } reached)
                {
                    writer.Append(reached.Open);
                    EmitArguments(invocation.Arguments, invocation.Parameters, invocation.ParameterTypes, writer, diagnostics, invocation.Method);
                    writer.Append(reached.Close);
                    break;
                }

                if(SlotBindings(invocation) is { Count: > 0 } bindings)
                {
                    EmitBoundCall(bindings, () => EmitCall(invocation, writer, diagnostics), writer, diagnostics);
                    break;
                }

                EmitCall(invocation, writer, diagnostics);
                break;

            case MemberAccessExpression memberAccess:
                EmitMemberAccess(memberAccess, (memberAccess.TypeArguments, null), writer, diagnostics);
                break;

            case ExtensionPropertyAccessExpression closedProperty when ExtensionPropertyCalls.Getter(closedProperty) is { } getter:
                EmitExpression(getter, writer, diagnostics);
                break;

            // Named on the carrier rather than written as dot-notation, which is what the extension
            // METHOD case relies on. That is not available here: `get_IsEmpty` is a name the user
            // never wrote, so C#'s own extension lookup has nothing to find.
            case ExtensionPropertyAccessExpression extensionProperty:
                writer.Append($"{extensionProperty.CarrierName}.get_{extensionProperty.Property.Name}(");
                if(!extensionProperty.Property.Modifiers.IsStatic)
                {
                    _ = EmitReceiverEntering(extensionProperty.Receiver, extensionProperty.Block?.ResolvedReceiverType, writer, diagnostics);
                }

                writer.Append(")");
                break;

            case CoalesceExpression coalesce:
                EmitSubExpression(coalesce.Left, CoalescePrecedence + 1, writer, diagnostics);
                writer.Append(" ?? ");
                EmitFallback(coalesce, writer, diagnostics);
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

            case BinaryExpression concatenation when InvariantCulture.Concatenates(concatenation):
                writer.Append(
                    $"{Concatenated(concatenation.Left, GetPrecedence(concatenation.OperatorKind), diagnostics)} + "
                    + Concatenated(concatenation.Right, GetPrecedence(concatenation.OperatorKind) + 1, diagnostics));
                break;

            case BinaryExpression division when ConstantArithmetic.DividesByZero(division):
                writer.Append(DividedByZero(division, diagnostics));
                break;

            // Every binary operator Mist has is left-associative, so a right operand of the same precedence is
            // one the source parenthesized: `a - (b - c)` written bare is `(a - b) - c`.
            case BinaryExpression binary when NarrowArithmetic.Promotes(binary.Type):
                writer.Append(NarrowArithmetic.Spell(
                    binary.Type,
                    $"{RenderOperand(binary.Left, binary.Operator, binary.ParameterTypes, 0, GetPrecedence(binary.OperatorKind), diagnostics)} {MapBinaryOperator(binary.OperatorKind)} {RenderOperand(binary.Right, binary.Operator, binary.ParameterTypes, 1, GetPrecedence(binary.OperatorKind) + 1, diagnostics)}"));
                break;

            case BinaryExpression binary:
                EmitOperand(binary.Left, binary.Operator, binary.ParameterTypes, 0, GetPrecedence(binary.OperatorKind), writer, diagnostics);
                writer.Append($" {MapBinaryOperator(binary.OperatorKind)} ");
                EmitOperand(binary.Right, binary.Operator, binary.ParameterTypes, 1, GetPrecedence(binary.OperatorKind) + 1, writer, diagnostics);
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
                    unary.OperatorKind, RenderOperand(unary.Operand, unary.Operator, unary.ParameterTypes, 0, PrefixPrecedence, diagnostics)));
                break;

            case IsPatternExpression isPattern:
                EmitPatternTest(isPattern, writer, diagnostics);
                break;

            case SwitchExpression switchExpression:
                EmitSwitch(switchExpression, writer, diagnostics);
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

            case CastExpression { ParameterType: null } cast when UnionEntry.Factory(cast.Operand.Type, cast.Type) is { } entry && EnteringBase(cast.Operand.Type, cast.Type) is null:
                writer.Append($"{entry}({Render(cast.Operand, diagnostics)})");
                break;

            case CastExpression cast when OperatorMethods.Applies(cast.Operator):
                writer.Append(ConversionCall(cast, diagnostics));
                break;

            case CastExpression { Operator: null } cast when EnteringBase(cast.Operand.Type, cast.Type) is var (opening, closing):
                writer.Append(Evaluating([.. cast.Captures.Where(Evaluates)], cast, cast.Operand,
                    () => $"{opening}{RenderAt(cast.Operand, PrefixPrecedence, diagnostics)}{closing}", diagnostics));
                break;

            case CastExpression cast:
                // The operand is parenthesized whatever it is. Parentheses written in source bind the
                // expression inside them and reach the model as nothing, so `(double)(a / b)` arrives as
                // a cast of a division, which C# would read back bare as a division of a cast; and C#
                // reads `(Kelvin)-a` as a subtraction unless the type is a keyword. An operand whose type
                // parameter reaches one a restated default released converts through `object`, as it does
                // when it enters implicitly: C# knows no conversion from it to the closed type.
                writer.Append(Evaluating([.. cast.Captures.Where(Evaluates)], cast, cast.Operand,
                    () => $"(({TypeNameEmitter.Emit(cast.Type)}){(cast.Operator is null && ReleasedEntering(cast.Operand, cast.Type) is not null ? "(object)" : "")}({CastLowering.Argument(cast, LentOperand(cast.Operator, cast.Operand, diagnostics))}))", diagnostics));
                break;

            case ImplicitConversionExpression { Operator: { } called } conversion when CastLowering.ByLocation(called):
                writer.Append(CastLowering.Widen(conversion,
                    CastLowering.LocationCall(called, conversion.Operand, conversion.ParameterType, conversion.Type, conversion.OperatorClosing, diagnostics)));
                break;

            case ImplicitConversionExpression conversion:
                writer.Append(CastLowering.Implicit(conversion, LentOperand(conversion.Operator, conversion.Operand, diagnostics), diagnostics));
                break;

            case AsExpression asExpression:
                EmitAs(asExpression, writer, diagnostics);
                break;

            case AssignmentExpression assignment
                when UnsafeReach.Assignment(assignment, operand => RenderAt(operand, PostfixPrecedence, diagnostics)) is { } written:
                writer.Append(written);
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

            case AssignmentExpression assignment:
                if(EmitCapturedRebind(assignment, writer, diagnostics))
                {
                    break;
                }

                if(assignment.Target is LocalReferenceExpression assigned)
                {
                    writer.Append(LocalNames.Of(assigned.Local));
                }
                else
                {
                    using var element = LocatingElement(assignment.Target);
                    EmitExpression(assignment.Target, writer, diagnostics);
                }

                writer.Append(assignment.IsCoalescing ? " ??= " : " = ");
                EmitEntering(assignment.Value, assignment.IsCoalescing ? OptionalUnion.InnerType(assignment.Target.Type) ?? assignment.Target.Type : assignment.Target.Type, writer, diagnostics);
                break;

            case IndexExpression elementAccess
                when UnsafeReach.Index(elementAccess, operand => RenderAt(operand, PostfixPrecedence, diagnostics)) is { } reachedIndex:
                writer.Append(reachedIndex);
                break;

            case IndexExpression elementAccess when Based(elementAccess) is { } indexed:
                EmitReachReceiver(elementAccess.Receiver, indexed, writer, diagnostics);
                writer.Append("[");
                if(BaseMembers.MarkerArgument(indexed) is { } marker)
                {
                    writer.Append($"{marker}, ");
                }

                EmitEntering(elementAccess.Index, elementAccess.ParameterType, writer, diagnostics);
                writer.Append("]");
                break;

            case IndexExpression elementAccess:
                ReportUnreachedSlice(elementAccess.Slice, elementAccess.Receiver.Type, elementAccess.Node, diagnostics);
                EmitSubExpression(elementAccess.Receiver, PostfixPrecedence, writer, diagnostics);
                writer.Append("[");

                if(OverloadNames.Marker(elementAccess.Indexer) is { } indexMarker)
                {
                    writer.Append($"{OverloadNames.MarkerArgument(indexMarker)}, ");
                }

                if(elementAccess.Indexer is { ParametersList: [var slot] } indexer
                    && OverloadPinning.CastFor(elementAccess.Index, slot.Type, OverloadPinning.Overloaded(indexer)) is { } pinnedIndex)
                {
                    writer.Append($"(({pinnedIndex})");
                    EmitSubExpression(elementAccess.Index, PrefixPrecedence, writer, diagnostics);
                    writer.Append(")");
                }
                else
                {
                    EmitEntering(elementAccess.Index, elementAccess.ParameterType, writer, diagnostics);
                }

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

            case ArrayCreationExpression arrayCreation:
                var tracksAllocation = StartTrackingArray(CapturedReceivers.ArrayStorage(arrayCreation.Type), writer);
                EmitStorage("new", arrayCreation.ElementType, arrayCreation.Size, writer, diagnostics);
                FinishTrackingArray(tracksAllocation, writer);
                break;

            case StackallocExpression allocation:
                EmitStorage("stackalloc", allocation.ElementType, allocation.Size, writer, diagnostics);
                break;

            case ArrayLiteralExpression arrayLiteral:
                // Emitted with an explicit element type rather than as a C# collection
                // expression so the target type is never required at the use site. An ANONYMOUS element
                // is the exception it cannot be: C# has no name for that type, so the only spelling is
                // the implicit one, which reads the element type back off the elements.
                var tracksLiteral = StartTrackingArray(CapturedReceivers.ArrayStorage(arrayLiteral.Type), writer);
                writer.Append(arrayLiteral.ElementType is AnonymousType
                    ? "new[]"
                    : $"new {TypeNameEmitter.Emit(arrayLiteral.ElementType)}[]");
                writer.Append(arrayLiteral.Elements.Count == 0 ? " { }" : " { ");
                EmitList.Separated(arrayLiteral.Elements, ", ", writer, element => EmitEntering(element, arrayLiteral.ElementType, writer, diagnostics));

                if(arrayLiteral.Elements.Count > 0)
                {
                    writer.Append(" }");
                }

                FinishTrackingArray(tracksLiteral, writer);
                break;

            case TupleLiteralExpression tupleLiteral:
                EmitTupleLiteral(tupleLiteral, writer, diagnostics,
                    enteringTuple is { } entering && ReferenceEquals(entering.Literal, tupleLiteral) ? entering.Slots : null);
                break;

            case AnonymousObjectExpression anonymous:
                EmitAnonymousObject(anonymous, writer, diagnostics);
                break;

            case LambdaExpression lambda:
                EmitLambda(lambda, writer, diagnostics);
                break;

            case InterpolatedStringExpression interpolated:
                writer.Append(InterpolationEmitter.Emit(interpolated, hole => Render(hole, diagnostics)));
                break;

            // Outside an argument list a spread stands for the whole value, which is what a
            // whole-pack assignment means: `Item... = values...` moves one tuple to another of the
            // same shape, and writing the elements out would say the same thing at length.
            case SpreadExpression spread:
                EmitExpression(spread.Operand, writer, diagnostics);
                break;

            case TypeReferenceExpression typeRef:
                writer.Append(
                    PackValues.Read(typeRef.ReferencedType)
                        ?? AbstractDispatch.CopiedSlot(typeRef.ReferencedType, diagnostics)
                        ?? DependentCarrierNames.ValueRead(typeRef.ReferencedType)
                        ?? TypeNameEmitter.Emit(typeRef.ReferencedType));
                break;

            case MethodReferenceExpression methodRef:
                if(EnclosingType is { } enclosing
                    && (HiddenBaseCall.ReceiverType(enclosing, methodRef.Method)
                        ?? NativeDefaultCall.ReceiverType(enclosing, methodRef.Method)) is { } baseOwner)
                {
                    writer.Append(methodRef.Method.Modifiers.IsStatic
                        ? TypeNameEmitter.Emit(baseOwner) + "."
                        : "((" + TypeNameEmitter.Emit(baseOwner) + ")" + ReceiverSpelling.This + ").");
                }
                else
                {
                    writer.Append(ReceiverSpelling.Qualifier(methodRef.Method.DeclaringType, methodRef.Method.Modifiers.IsStatic));
                }

                var colliding = CollidingName(methodRef.Method, receiverType: null, receiverExpression: null);
                writer.Append(
                    CalleeName(colliding ?? LocalNames.Of(methodRef.Method), methodRef.TypeArguments, methodRef.Method.TypeParametersList)
                    + AbstractDispatch.RouteTypeArguments(colliding, EmitTypeArguments(methodRef.TypeArguments, methodRef.Method.TypeParametersList)));
                break;

            case FunctionReferenceExpression evaluating when sequenced?.Contains(evaluating) != true && evaluating.Captures.Any(Evaluates):
                writer.Append(Evaluating(
                    [.. evaluating.Captures.Where(Evaluates)], evaluating, evaluating.Receiver ?? evaluating,
                    () => $"(({TypeNameEmitter.Emit(evaluating.Type)})({Render(evaluating, diagnostics)}))", diagnostics, fresh: true));
                break;

            case FunctionReferenceExpression functionRef
                when UnsafeReach.Function(functionRef, operand => RenderAt(operand, PostfixPrecedence, diagnostics)) is { } reachedFunction:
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

            case FunctionReferenceExpression functionRef:
                if(functionRef.Receiver is { } functionTarget
                    && NativeDefaultCall.ReceiverType(functionTarget.Type, functionRef.Method) is { } nativeTarget)
                {
                    writer.Append($"(({TypeNameEmitter.Emit(nativeTarget)})");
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
                else if(functionRef.Receiver is { } plainTarget)
                {
                    EmitExpression(plainTarget, writer, diagnostics);
                    writer.Append(".");
                }
                else if(EnclosingType is { } functionOwner
                    && NativeDefaultCall.ReceiverType(functionOwner, functionRef.Method) is { } nativeOwner)
                {
                    writer.Append($"(({TypeNameEmitter.Emit(nativeOwner)}){ReceiverSpelling.This}).");
                }
                else
                {
                    writer.Append(ReceiverSpelling.Qualifier(functionRef.Method.DeclaringType, functionRef.Method.Modifiers.IsStatic));
                }

                writer.Append(FunctionName(functionRef));
                break;

            case MethodGroupExpression methodGroup:
                diagnostics.ReportAtNodeTyped(
                    BackendDiagnostics.MethodGroupReachedEmission, methodGroup.Node, null, new NameValue(methodGroup.MemberName));
                writer.Append($"/* unresolved method group: {methodGroup.MemberName} */");
                break;

            case LocalReferenceExpression localRef when IsLocated(localRef):
                writer.Append(LocalNames.Of(localRef.Local));
                break;

            case LocalReferenceExpression localRef:
                writer.Append(LocalRead(localRef));
                break;

            case ThisExpression:
                writer.Append(ReceiverSpelling.This);
                break;

            case FieldReferenceExpression fieldRef:
                writer.Append(
                    UnsafeReach.Implicit(fieldRef.Field)
                    ?? HeldStorage(fieldRef.Field, null, diagnostics)
                    ?? FieldReceiver.Of(fieldRef.Field) + IdentifierSpelling.Of(fieldRef.Field.Name));
                break;
            case PropertyReferenceExpression projected when ProjectedValueAccess.Declaring(projected) is { } declaring:
                writer.Append(ProjectedValue(declaring, projected.Property.ProjectedParameter, diagnostics)
                    ?? $"{TypeNameEmitter.Emit(declaring)}.{IdentifierSpelling.Of(projected.Property.Name)}");
                break;

            case PropertyReferenceExpression propertyRef:
                writer.Append(
                    UnsafeReach.Implicit(propertyRef.Property)
                    ?? HeldStorage(propertyRef.Property, null, diagnostics)
                    ?? ReceiverSpelling.Qualifier(propertyRef.Property.DeclaringType, propertyRef.Property.Modifiers.IsStatic) + IdentifierSpelling.Of(propertyRef.Property.Name));
                break;
            case BackingFieldReferenceExpression backing:
                writer.Append(BackingStorage.DeclaredField(backing.Property) ?? "field");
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
                        ? "null"
                        : "Standard.Void.Instance");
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
                // Still written, invalid though it is, so the emitted file stays readable for whoever
                // is diagnosing the gap. The build stops before Roslyn ever parses it.
                //
                // The AST node's kind rather than the bound expression's: a sentinel's own type says
                // only that it is a sentinel, whereas the node says which construct went unbound,
                // which is the thing worth knowing. Falls back to the bound kind for anything that
                // reached here without being a sentinel, where the bound type IS the answer.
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
    /// The default of a type as C# text, or null where that default is a CONSTRUCTED value rather than a
    /// literal one. A class or struct defaults to an instance built by a synthesized factory, which is
    /// not emitted yet; returning null leaves the expression to the sentinel below, so the gap is
    /// reported against Mist source instead of emitted as C# that would not compile.
    /// <para>
    /// An optional defaults to ABSENCE rather than to a defaulted inner value, since absence is the
    /// reading that exists for every inner type and needs nothing constructed. Wider unions keep their
    /// carrier and are left to the sentinel: which constituent a carrier defaults to is unanswered.
    /// </para>
    /// </summary>
    internal static string? EmitTypeDefault(IMistType type)
    {
        if(OptionalUnion.IsOptional(type))
        {
            return "null";
        }

        if(type is not ConcreteType { IsIntrinsic: true })
        {
            return null;
        }

        // Mist's string default is the empty string where C#'s is null, so this is the one intrinsic
        // whose default cannot be spelled by deferring to C#. The rest agree, and naming the C# form
        // keeps their widths and signedness in one place rather than restating a zero per type.
        return type.FullyQualifiedName == WellKnownTypes.String.FullyQualifiedName
            ? "\"\""
            : $"default({TypeNameEmitter.Emit(type)})";
    }

    private static void EmitCall(InvocationExpression invocation, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        LifetimeLowering.Capture(invocation);
        string? marker = null;

        // The member access is emitted from HERE when it carries type arguments, because
        // only the invocation knows which overload they fill -- and a dependent slot is
        // spelled by its carrier rather than by its domain.
        if(invocation.Receiver is MemberAccessExpression based && Based(invocation) is { } reach)
        {
            EmitReachedCallee(invocation, based, reach, writer, diagnostics);
            marker = BaseMembers.MarkerArgument(reach);
        }
        else if(invocation.Receiver is MemberAccessExpression hiddenCallee
            && (HiddenBaseCall.ReceiverType(hiddenCallee.Receiver.Type, invocation.Method)
                ?? NativeDefaultCall.ReceiverType(hiddenCallee.Receiver.Type, invocation.Method)) is { } baseType)
        {
            EmitMemberAccess(hiddenCallee,
                ExtensionBlockEmitter.CallTypeArguments(invocation.Method, hiddenCallee.TypeArguments),
                writer, diagnostics, CollidingName(invocation.Method, baseType, hiddenCallee.Receiver), baseType,
                invocation.Method?.Modifiers.IsStatic == true);
        }
        else if(invocation.Receiver is MemberAccessExpression callee
            && (callee.TypeArguments is { Count: > 0 } || CollidingName(invocation.Method, callee.Receiver.Type, callee.Receiver) is not null))
        {
            EmitMemberAccess(
                callee, ExtensionBlockEmitter.CallTypeArguments(invocation.Method, callee.TypeArguments), writer, diagnostics,
                CollidingName(invocation.Method, callee.Receiver.Type, callee.Receiver));
        }
        else
        {
            EmitSubExpression(invocation.Receiver, PostfixPrecedence, writer, diagnostics);
        }

        writer.Append("(");
        if(marker is not null)
        {
            writer.Append(marker);
        }

        EmitWitnesses(invocation, writer, diagnostics, afterReceiver: marker is not null);
        EmitArguments(invocation.Arguments, invocation.Parameters, invocation.ParameterTypes, writer, diagnostics, invocation.Method);
        writer.Append(")");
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
            EmitExpression(anonymous.Values[i], writer, diagnostics);
        }

        writer.Append(" }");
    }

    private static void EmitTupleLiteral(
        TupleLiteralExpression tupleLiteral,
        CSharpWriter writer,
        DiagnosticBag diagnostics,
        IReadOnlyList<IMistType>? slots = null)
    {
        writer.Append("(");

        for(var i = 0; i < tupleLiteral.Elements.Count; i++)
        {
            if(i > 0)
            {
                writer.Append(", ");
            }

            if(tupleLiteral.ElementNames.Count > i && tupleLiteral.ElementNames[i] is { } name)
            {
                writer.Append($"{IdentifierSpelling.Of(name)}: ");
            }

            EmitEntering(tupleLiteral.Elements[i], slots?[i] ?? Retyped(tupleLiteral, i), writer, diagnostics);
        }

        writer.Append(")");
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
        using var subject = Subject(isPattern.Scrutinee.Type);
        var owned = Evaluated(isPattern.Pattern);

        if(TypeNameEmitter.Closed(isPattern.Scrutinee.Type) is UnionType union && !OptionalUnion.IsOptional(union))
        {
            EmitUnionNarrowing(isPattern, pattern, union, owned, writer, diagnostics);
            return;
        }

        if(EnumVariantTested(pattern) is { } variant)
        {
            EmitVariantComparison(isPattern.Scrutinee, variant, writer, diagnostics);
            return;
        }

        if(owned.Count > 0)
        {
            writer.Append("(");
            EmitScrutinee(isPattern.Scrutinee, RelationalPrecedence, writer, diagnostics);
            var bound = TemporaryName();
            writer.Append($" is var {bound}");
            using var prelude = EmitPrelude(owned, " && ", writer, diagnostics);
            var (text, tests) = RenderPattern(pattern, diagnostics);
            writer.Append($" && {bound} is {text}");
            EmitHoistedTests(tests, " && ", writer, diagnostics);
            writer.Append(")");
            return;
        }

        var (patternText, hoisted) = RenderPattern(pattern, diagnostics);

        // Parenthesized only when there are hoisted tests to need it, so an `is` without them keeps the
        // shape and the precedence the surrounding expression was emitted against. With them the whole
        // thing binds as a conjunction, which C# ranks BELOW the equality an `is` may sit under.
        if(hoisted.Count > 0)
        {
            writer.Append("(");
        }

        EmitScrutinee(isPattern.Scrutinee, RelationalPrecedence, writer, diagnostics);
        writer.Append($" is {patternText}");

        if(hoisted.Count > 0)
        {
            EmitHoistedTests(hoisted, " && ", writer, diagnostics);
            writer.Append(")");
        }
    }

    /// <summary>
    /// A pattern written to a writer of its own, so a caller can learn what the walk hoisted out of it
    /// before committing anything ahead of the pattern. Safe because pattern emission never indents or
    /// breaks a line -- it only appends.
    /// </summary>
    private static (string Text, List<HoistedTest> Hoisted) RenderPattern(
        Pattern pattern, DiagnosticBag diagnostics)
    {
        var scratch = new CSharpWriter();
        var hoisted = new List<HoistedTest>();

        EmitPattern(pattern, 0, hoisted, scratch, diagnostics);

        return (scratch.ToString(), hoisted);
    }

    private static string RenderPatternCondition(Pattern pattern, string value, DiagnosticBag diagnostics)
    {
        var (text, hoisted) = RenderPattern(pattern, diagnostics);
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
        Expression scrutinee, Expression variant, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        writer.Append("(");
        EmitSubExpression(scrutinee, GetPrecedence(BinaryOperatorKind.Equal), writer, diagnostics);
        writer.Append(" == ");
        EmitExpression(variant, writer, diagnostics);
        writer.Append(")");
    }

    /// <summary>
    /// An enum variant lifted out of a tuple element into a condition beside the pattern, because C#
    /// admits only a compile-time constant in a pattern and a Mist variant lowers to a static readonly
    /// field.
    /// </summary>
    /// <param name="Text">
    /// The test as C#, rendered where it was hoisted rather than at the guard, because the two
    /// kinds that need hoisting are not the same shape: an enum variant is an equality against an
    /// expression, a regex is a call.
    /// </param>
    private readonly record struct HoistedTest(string Text);

    /// <summary>
    /// A union carrier stands in no relation to its own constituents, so a C# type test against one
    /// answers false for every one of them. The tag check goes into the SCRUTINEE instead, through the
    /// carrier accessor for the constituent the test picked out, which leaves an ordinary C# pattern to
    /// test and BIND the accessor's result -- so a narrowed binding is usable in the condition that
    /// introduced it, where hoisting it into the branch would put it out of reach.
    /// </summary>
    private static void EmitUnionNarrowing(
        IsPatternExpression isPattern, Pattern pattern, UnionType union, IReadOnlyList<SlotCapture> owned, CSharpWriter writer,
        DiagnosticBag diagnostics)
    {
        // A catch-all discriminates nothing, so it matches the carrier as it stands.
        if(pattern is CatchAllPattern)
        {
            EmitSubExpression(isPattern.Scrutinee, RelationalPrecedence, writer, diagnostics);
            writer.Append(" is ");
            EmitPattern(pattern, 0, hoisted: null, writer, diagnostics);
            return;
        }

        if(PatternConstituent(pattern) is not { } constituent)
        {
            diagnostics.ReportAtNodeTyped(
                BackendDiagnostics.UnsupportedUnionPattern, isPattern.Node, null, DiagnosticSnapshot.Type(union, union.Name));
            writer.Append($"/* unsupported: pattern against union {union.Name} */");
            return;
        }

        var accessor = UnionCarrierNames.NarrowingAccessor(TypeNameEmitter.Closed(constituent), union);

        if(owned.Count > 0)
        {
            writer.Append("(");
            EmitSubExpression(isPattern.Scrutinee, RelationalPrecedence, writer, diagnostics);
            var bound = TemporaryName();
            writer.Append($" is var {bound}");
            using var prelude = EmitPrelude(owned, " && ", writer, diagnostics);
            var (narrowed, tests) = RenderPattern(pattern, diagnostics);
            writer.Append($" && {bound}.{accessor} is {narrowed}");
            EmitHoistedTests(tests, " && ", writer, diagnostics);
            writer.Append(")");
            return;
        }

        var (text, hoisted) = RenderPattern(pattern, diagnostics);

        if(hoisted.Count > 0)
        {
            writer.Append("(");
        }

        EmitSubExpression(isPattern.Scrutinee, PrefixPrecedence, writer, diagnostics);
        writer.Append($".{accessor} is {text}");

        if(hoisted.Count > 0)
        {
            EmitHoistedTests(hoisted, " && ", writer, diagnostics);
            writer.Append(")");
        }
    }

    internal static void EmitScrutinee(Expression scrutinee, int precedence, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(scrutinee.Type is UnionType && TypeNameEmitter.Closed(scrutinee.Type) is not UnionType)
        {
            writer.Append("((object)");
            EmitSubExpression(scrutinee, PrefixPrecedence, writer, diagnostics);
            writer.Append(")");
            return;
        }

        EmitSubExpression(scrutinee, precedence, writer, diagnostics);
    }

    private static void EmitSwitch(
        SwitchExpression switchExpression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var narrowed = NarrowedUnion(switchExpression);

        EmitScrutinee(switchExpression.Scrutinee, SwitchPrecedence + 1, writer, diagnostics);
        writer.Append(" switch { ");

        EmitList.Separated(PackTuplePatterns.Reached(switchExpression.Arms), ", ", writer, arm =>
        {
            EmitArmHead(arm, switchExpression.Scrutinee.Type, narrowed, writer, diagnostics);
            writer.Append(" => ");
            EmitEntering(arm.Result, switchExpression.Type, writer, diagnostics);
        });

        writer.Append(" }");
    }

    internal static UnionType? NarrowedUnion(SwitchExpression switchExpression)
    {
        return TypeNameEmitter.Closed(switchExpression.Scrutinee.Type) is UnionType union && !OptionalUnion.IsOptional(union)
            ? union
            : null
            ;
    }

    internal static void EmitArmHead(
        SwitchArm arm, IMistType subject, UnionType? narrowed, CSharpWriter writer, DiagnosticBag diagnostics,
        string guardLead = " when ", bool includeGuard = true)
    {
        using var scrutinee = Subject(subject);
        using var armed = ArmHead();
        var owned = Evaluated(arm.Pattern);
        var hoisted = new List<HoistedTest>();
        var evaluating = owned.Count > 0 ? TemporaryName() : null;
        var head = evaluating is null ? writer : new CSharpWriter();

        if(evaluating is not null)
        {
            writer.Append($"var {evaluating}{guardLead}");
        }

        using var prelude = evaluating is null ? null : EmitPrelude(owned, "", writer, diagnostics);

        if(narrowed is { } union)
        {
            EmitUnionArmPattern(arm.Pattern, union, hoisted, head, diagnostics);
        }
        else if(EnumVariantTested(arm.Pattern) is { } variant)
        {
            var bound = TemporaryName();
            head.Append($"var {bound}");
            hoisted.Add(new HoistedTest($"{bound} == {Render(variant, diagnostics)}"));
        }
        else
        {
            var (patternText, nested) = RenderPattern(arm.Pattern, diagnostics);
            head.Append(patternText);
            hoisted.AddRange(nested);
        }

        if(evaluating is not null)
        {
            writer.Append($" && {evaluating} is {head}");
        }

        if(hoisted.Count > 0)
        {
            writer.Append(evaluating is null ? guardLead.TrimEnd() : "");
            EmitHoistedTests(hoisted, evaluating is null ? " " : " && ", writer, diagnostics);
        }

        if(includeGuard && arm.Guard is { } guard)
        {
            writer.Append(hoisted.Count > 0 || evaluating is not null ? " && " : guardLead);
            EmitSubExpression(guard, GetPrecedence(BinaryOperatorKind.LogicalAnd), writer, diagnostics);
        }
    }

    /// <summary>
    /// The arm of a switch over a union, which stays an ARM: the tag check becomes a property pattern on
    /// the carrier, so one C# scrutinee serves every arm while each still reads its own constituent
    /// accessor -- <c>int n</c> emits as <c>{ AsInt32OrNull: int n }</c>. The accessor is
    /// <see cref="EmitUnionNarrowing"/>'s, and discriminates for the reason given there.
    /// <para>
    /// A CHAIN OF CONDITIONALS is the other shape, with two defects. C# scopes a pattern variable to the
    /// whole enclosing statement instead of to the conditional that introduced it, so two arms binding
    /// one name -- legal Mist, since every arm binds in a scope of its own -- collide on CS0128. And a
    /// chain has nowhere to bind the scrutinee, so it re-emits it per arm and runs a side-effecting one
    /// once per test.
    /// </para>
    /// <para>
    /// Staying an arm also leaves first-match ordering, the <c>when</c> guard and the no-match throw to
    /// C#, each of which a chain would have to rebuild.
    /// </para>
    /// </summary>
    private static void EmitUnionArmPattern(
        Pattern pattern, UnionType union, List<HoistedTest> hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(pattern is CatchAllPattern)
        {
            EmitPattern(pattern, 0, hoisted: null, writer, diagnostics);
            return;
        }

        if(PatternConstituent(pattern) is not { } constituent)
        {
            diagnostics.ReportAtNodeTyped(
                BackendDiagnostics.UnsupportedUnionPattern, pattern.Node, null, DiagnosticSnapshot.Type(union, union.Name));
            writer.Append($"var _ /* unsupported: pattern against union {union.Name} */");
            return;
        }

        writer.Append($"{{ {UnionCarrierNames.NarrowingAccessor(TypeNameEmitter.Closed(constituent), union)}: ");
        EmitPattern(pattern, 0, hoisted, writer, diagnostics);
        writer.Append(" }");
    }

    private static IMistType? PatternConstituent(Pattern pattern)
    {
        return pattern switch
        {
            TypeTestPattern typeTest => typeTest.Constituent,
            PropertyPattern property => property.TypeTest?.Constituent,
            TuplePattern tuple => tuple.Constituent,
            _ => null,
        };
    }

    internal static string Render(Expression expression, DiagnosticBag diagnostics)
    {
        var scratch = new CSharpWriter();
        EmitExpression(expression, scratch, diagnostics);
        return scratch.ToString();
    }

    /// <summary>
    /// A task's Drop is the one call this backend does not write as a call: the CLR completes a task
    /// by awaiting it, and no CLR task has a Drop. A conditional access narrows first, C# having no
    /// await of a null -- absent answers the type's default, present is awaited -- and inside a sync
    /// lambda the wait blocks, as every await there does.
    /// </summary>
    private static void EmitTaskDrop(InvocationExpression drop, Expression task, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(drop.Receiver is MemberAccessExpression { IsConditional: true })
        {
            var present = PresentName(drop);
            writer.Append("(");
            EmitSubExpression(task, PrefixPrecedence, writer, diagnostics);
            writer.Append($" is {{ }} {present} ? {Awaited(present)} : default({TypeNameEmitter.Emit(drop.Type)}))");
            return;
        }

        if(blockingAwaits)
        {
            EmitSubExpression(task, PostfixPrecedence, writer, diagnostics);
            writer.Append(".GetAwaiter().GetResult()");
            return;
        }

        writer.Append("await ");
        EmitSubExpression(task, PrefixPrecedence, writer, diagnostics);
    }

    private static string PresentName(InvocationExpression drop)
    {
        return $"__present{drop.Node.Span.Start}";
    }

    private static string Awaited(string name)
    {
        return blockingAwaits ? $"{name}.GetAwaiter().GetResult()" : $"await {name}";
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

    private static string RenderOperand(
        Expression operand, Operator? declared, IReadOnlyList<IMistType>? closed, int position, int precedence, DiagnosticBag diagnostics)
    {
        var scratch = new CSharpWriter();
        EmitOperand(operand, declared, closed, position, precedence, scratch, diagnostics);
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
    /// A name for a value a pattern has to bind in order to be TESTED -- an enum variant compared in
    /// a guard, a regex matched against.
    /// <para>
    /// COUNTED RATHER THAN DERIVED FROM THE NODE, because one node can be emitted at many sites. A
    /// refinement's predicate is written once in its alias and reached by every test of that
    /// refinement, so a name taken from its span repeats within one scope. Deterministic because
    /// emission walks in a fixed order and the count starts over for each program, so what a process
    /// emitted before it leaves no mark; thread-static so parallel emissions cannot hand out the same
    /// number.
    /// </para>
    /// </summary>
    internal static string TemporaryName()
    {
        return $"__e{++temporaries}";
    }

    public static void ResetTemporaries()
    {
        temporaries = 0;
        captureLocals = 0;
    }

    /// <summary>
    /// The enum variant a pattern tests BARE, which the two positions a pattern can occupy then lower
    /// differently -- an <c>is</c> becomes the comparison outright, an arm binds the scrutinee and
    /// compares in a <c>when</c> guard, because an arm admits a pattern and only a pattern. The arm's
    /// binding names what the switch already evaluated, so a side-effecting scrutinee is not run twice.
    /// <para>
    /// The <c>is</c> form is parenthesized because the equality replaces an <c>is</c> and the two do NOT
    /// rank alike in C#: type testing outranks equality, so <c>flag == d is Direction.North</c> -- which
    /// Mist parses with the test on the right -- would re-associate to
    /// <c>(flag == d) == Direction.North</c> written bare.
    /// </para>
    /// <para>
    /// A combinator answers null here and falls through to <see cref="EmitComparison"/>, which refuses
    /// it: the comparison is an expression and an expression cannot sit inside a C# pattern.
    /// </para>
    /// </summary>
    private static Expression? EnumVariantTested(Pattern pattern)
    {
        return pattern is ComparisonPattern { Kind: ComparisonKind.Equal, Bound.Type: EnumType } comparison
            ? comparison.Bound
            : null
            ;
    }

    /// <summary>
    /// A predicate requiring a call or numeric promotion travels as a guard on a captured value.
    /// <see cref="BooleanPatternConditions"/> keeps those guards inside their Boolean branch;
    /// structural patterns retain C# pattern precedence and bindings.
    /// <para>
    /// Parenthesized when it binds looser than the combinator applying to it, because the model
    /// carries no grouping: <c>(a or b) and c</c> arrives as a conjunction OF a disjunction and written
    /// bare would be C# for <c>a or (b and c)</c>. Mist and C# rank these identically -- or, then and,
    /// then not.
    /// </para>
    /// </summary>
    private static void EmitPattern(
        Pattern pattern,
        int combinatorPrecedence,
        List<HoistedTest>? hoisted,
        CSharpWriter writer,
        DiagnosticBag diagnostics)
    {
        if(hoisted is not null && BooleanPatternConditions.Requires(pattern))
        {
            var bound = TemporaryName();
            writer.Append($"var {bound}");
            hoisted.Add(new HoistedTest(BooleanPatternConditions.Render(pattern, bound,
                (nested, value) => RenderPatternCondition(nested, value, diagnostics), expression => Render(expression, diagnostics),
                typeTest => TestedType(typeTest.NarrowedType, typeTest.Node, diagnostics))));
            return;
        }

        if(EmitAncestorTest(pattern, hoisted, writer, diagnostics))
        {
            return;
        }

        var parenthesize = PatternPrecedence(pattern) < combinatorPrecedence;

        if(parenthesize)
        {
            writer.Append("(");
        }

        switch(pattern)
        {
            case TypeTestPattern typeTest:
                EmitTypeTest(typeTest, hoisted, writer, diagnostics);
                break;

            case RegexPattern regex:
                EmitRegexPattern(regex, hoisted, writer);
                break;

            case CatchAllPattern catchAll:
                writer.Append(catchAll.Binding is { } caught ? $"var {LocalNames.Of(caught)}" : "var _");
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

            case ConjunctionPattern conjunction:
                EmitList.Separated(conjunction.Operands, " and ", writer, operand =>
                    EmitPattern(operand, ConjunctionPrecedence, hoisted, writer, diagnostics));
                break;

            case DisjunctionPattern disjunction:
                EmitList.Separated(disjunction.Operands, " or ", writer, operand =>
                    EmitPattern(operand, DisjunctionPrecedence, hoisted: null, writer, diagnostics));
                break;

            case PropertyPattern property:
                EmitPropertyPattern(property, hoisted, writer, diagnostics);
                break;

            case TuplePattern tuple:
                EmitTuplePattern(tuple, hoisted, writer, diagnostics);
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
    /// A test that the scrutinee holds a type, and -- where that type is a REFINEMENT -- that its
    /// predicate holds of the value.
    /// <para>
    /// THE PREDICATE CANNOT BE ERASED HERE, though the type name everywhere else can. `x is AdultAge`
    /// asks a question that the refinement is the whole of: spelled as its base it becomes `x is int`,
    /// which is true of every int and silently turns a runtime check into a constant. Emitted as a
    /// conjunction rather than woven into the type name because a relational predicate is not
    /// something a declaration pattern can carry -- `int >= 18 age` is not C# -- while
    /// `int and >= 18 and var age` is, at every shape of predicate.
    /// </para>
    /// </summary>
    private static void EmitTypeTest(
        TypeTestPattern typeTest, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(typeTest.NarrowedType is RefinedType unbound && typeTest.Refinement is null)
        {
            diagnostics.ReportAtNodeTyped(
                BackendDiagnostics.UnboundRefinementPredicate, typeTest.Node, null,
                DiagnosticSnapshot.Type(unbound, unbound.Name), DiagnosticSnapshot.Type(unbound.BaseType, unbound.BaseType.Name));
        }

        if(typeTest.TestsAbsence)
        {
            writer.Append("null");
            return;
        }

        if(typeTest is { Constituent: null, Binding: null } && OptionalUnion.IsVoid(typeTest.NarrowedType))
        {
            writer.Append("(null or Standard.Void)");
            return;
        }

        if(EmitViewedTest(typeTest, hoisted, writer, diagnostics) || EmitErasedTest(typeTest, hoisted, writer, diagnostics))
        {
            return;
        }

        writer.Append(SlotBases.Answered(typeTest.NarrowedType) is null ? "" : "object and ");
        writer.Append(TestedType(typeTest.NarrowedType, typeTest.Node, diagnostics));

        // A runtime slot is compared beside the pattern through the binding, so a test that binds
        // nothing binds a temporary for the comparison's sake.
        var compared = Compared(typeTest.NarrowedType);
        var bound = typeTest.Binding is { } binding ? LocalNames.Of(binding) : compared ? TemporaryName() : null;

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

            // The predicate's own hoists travel OUT of the pattern with everything else's. A
            // refinement whose predicate is a regex has no pattern form at all, so dropping them
            // here would leave the type test alone -- true of every value of the base type.
            EmitPattern(predicate, ConjunctionPrecedence, hoisted, writer, diagnostics);

            if(bound is not null)
            {
                writer.Append(CopiedBinding(typeTest) is { } copiedAfterPredicate ? $" and {copiedAfterPredicate}" : $" and {Declaring(typeTest)} {bound}");
            }

            return;
        }

        if(CopiedBinding(typeTest) is { } copied)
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
        return typeTest.Binding is { } binding && SlotBases.Copies(binding) && SlotBases.Answered(typeTest.NarrowedType) is { } based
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
        if(ErasedShape.UnstatedElements(type) is { } sequence)
        {
            diagnostics.ReportAtNodeTyped(
                BackendDiagnostics.UnsupportedSizedElementTest, node, null, DiagnosticSnapshot.Type(sequence));
        }
    }

    /// <summary>
    /// A regex in pattern position, which C# has no pattern for: it binds a temporary and hoists
    /// <c>Regex.IsMatch</c> into the guard the caller writes after the pattern.
    /// <para>
    /// FULL MATCH, because that is what Mist means by a regex pattern -- <c>s is `^[a-z]+$`</c> asks
    /// whether s IS that shape, not whether it contains one.
    /// </para>
    /// </summary>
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

        if(list.Slice is { Method: { } promoted } && AsyncPromotion.IsPromoted(promoted))
        {
            diagnostics.ReportAtNodeTyped(
                BackendDiagnostics.UnsupportedImplicitSlice, list.Node, null,
                DiagnosticSnapshot.Type(list.NarrowedType), DiagnosticSnapshot.Symbol(promoted, promoted.Name), new EnumValue("it waits on a task a list pattern has no place to wait for"));
        }

        ReportUnreachedSlice(list.Slice, list.NarrowedType, list.Node, diagnostics);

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
                hoisted.Add(new HoistedTest($"{bound} == {Render(variant, diagnostics)}"));
                continue;
            }

            using var held = Subject(null, element.ScrutineeType);
            EmitPattern(positional, 0, hoisted, writer, diagnostics);
        }

        writer.Append("]");
    }

    private static void EmitComparison(
        ComparisonPattern comparison, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(comparison.Bound.Type is EnumType)
        {
            diagnostics.ReportAtNodeTyped(
                BackendDiagnostics.UnsupportedEnumPattern, comparison.Node, null,
                BackendFacts.Symbol(comparison.Bound.Type, VariantName(comparison.Bound)));
            writer.Append("/* unsupported: enum variant in a C# pattern */");
            return;
        }

        if(comparison.Kind != ComparisonKind.Equal)
        {
            writer.Append($"{MapComparison(comparison.Kind)} ");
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
        if(property.NarrowedType is UnknownType && property.Subpatterns.Count > 0)
        {
            EmitUnknownPropertyPattern(property, hoisted, writer, diagnostics);
            return;
        }

        if(EmitViewedProperty(property, hoisted, writer, diagnostics))
        {
            return;
        }

        IReadOnlyList<string> shape = [];
        var compared = property.TypeTest is { } tested && Compared(tested.NarrowedType);
        TypeTestPattern? mergedTest = null;

        if(property.TypeTest is { Refinement: null, TestsAbsence: false, Binding: null, NarrowedType: not RefinedType } merged
            && (compared || ErasedShape.Members(merged.NarrowedType) is { Count: > 0 }))
        {
            ReportUnstatedElements(merged.NarrowedType, merged.Node, diagnostics);
            writer.Append($"{TypeNameEmitter.EmitAsPatternType(merged.NarrowedType)} ");
            shape = ErasedShape.Members(merged.NarrowedType);
            mergedTest = merged;
        }
        else if(property.TypeTest is { } typeTest)
        {
            EmitTypeTest(typeTest, hoisted, writer, diagnostics);
            writer.Append(typeTest.Refinement is null && !typeTest.TestsAbsence ? " " : " and ");
        }

        if(shape.Count == 0 && property.Subpatterns.Count == 0)
        {
            writer.Append("{ }");
        }
        else
        {
            writer.Append($"{{ {string.Join(", ", shape)}");
            writer.Append(shape.Count > 0 && property.Subpatterns.Count > 0 ? ", " : "");
            EmitList.Separated(property.Subpatterns, ", ", writer, subpattern =>
            {
                using var member = Subject(subpattern.MemberType);
                writer.Append($"{IdentifierSpelling.Of(subpattern.MemberName)}: ");
                EmitPattern(subpattern.Pattern, 0, hoisted, writer, diagnostics);
            });
            writer.Append(" }");
        }

        var bound = property.Binding is { } whole ? LocalNames.Of(whole) : mergedTest is not null && compared ? TemporaryName() : null;

        if(bound is not null)
        {
            writer.Append($" {bound}");
        }

        if(mergedTest is null || !compared)
        {
            return;
        }

        if(hoisted is null)
        {
            EmissionDiagnostics.Report(diagnostics, "runtime slot comparison", TypeDisplay.Mist(mergedTest.NarrowedType), property.Node);
        }
        else
        {
            hoisted.AddRange(RuntimeComparisons(mergedTest.NarrowedType, bound!, diagnostics).Select(test => new HoistedTest(test)));
        }
    }

    /// <summary>
    /// C# CANNOT PROPERTY-MATCH AN OBJECT, the member names being resolved at compile time against a
    /// type that by then has none. So the pattern becomes a null test that BINDS the scrutinee, plus one
    /// test per member beside it reading that binding through <c>dynamic</c> -- which defers the read,
    /// and with it the whole subpattern, to the runtime binder. Every subpattern shape therefore
    /// survives, including the relational and constant ones C# would refuse against an object.
    /// <para>
    /// Each member test goes into the condition rather than ahead of the branch, so the binding reaches
    /// the REST OF THE CONDITION as well as the branch, where a later conjunct may read it.
    /// </para>
    /// <para>
    /// A MISSING MEMBER THROWS rather than failing the match: nothing here checks the shape, because
    /// there is no shape to check against.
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

        foreach(var subpattern in property.Subpatterns)
        {
            var (text, nested) = RenderPattern(subpattern.Pattern, diagnostics);

            hoisted.Add(new HoistedTest($"((dynamic){bound}).{IdentifierSpelling.Of(subpattern.MemberName)} is {text}"));
            hoisted.AddRange(nested);
        }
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

    private static void EmitNew(NewExpression newExpression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        // A type-parameter construction uses its supplied factory; native static initialization
        // retains the CLR constructor contract when no instance or method witness is available.
        if(ArrayLowering.Generated(newExpression.Type, newExpression.Arguments.Count, length => SlotValue(length, diagnostics)) is { } generated)
        {
            var tracking = StartTrackingArray(CapturedReceivers.ArrayStorage(newExpression.Type), writer);
            writer.Append(
                $"MistArray.Generate<{generated.Element}>({generated.Length}, "
                + $"{Render(newExpression.Arguments[0], diagnostics)})");
            FinishTrackingArray(tracking, writer);
            return;
        }

        if(newExpression.Constructor is { Modifiers.IsIntrinsic: true } constructor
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

        var constructionFactory = TypeNameEmitter.Closed(newExpression.Type) is TypeParameter parameter
            ? ConstructorWitnesses.For(parameter, newExpression.ParameterTypes ?? newExpression.Arguments.Select(argument => argument.Type).ToList())
            : null;
        var target = constructionFactory is not null
            ? $"{ConstructorWitnesses.Name(constructionFactory)}("
            : newExpression.Type is TypeParameter && newExpression.Arguments.Count > 0
            ? $"{TypeNameEmitter.Emit(newExpression.Type)}.{ConstructorConstraintInterfaces.MemberName}("
            : UnsafeReach.Construction(newExpression) is { } reachedConstructor
                ? $"{reachedConstructor}("
                : $"new {TypeNameEmitter.Emit(newExpression.Type)}("
            ;

        var initialized = UnsafeReach.Initializer(newExpression);

        if(constructionFactory is not null && newExpression.Initializer.Count > 0 && initialized is null)
        {
            writer.Append(ConstructorInitializers.Apply(newExpression, expression => Render(expression, diagnostics), entry => RenderInitialized(entry, diagnostics)));
            return;
        }

        if(initialized is { } helper)
        {
            writer.Append($"{helper.Helper}(");
        }

        writer.Append(target);
        var declaration = ProgramModel.Construction.Defaultability.DeclarationOf(newExpression.Type);
        var witnesses = declaration is null ? [] : DefaultWitnesses.ConstructionArguments(declaration, newExpression.Type);
        witnesses?.AddRange(newExpression.Constructor is { } entered ? ContextKeyWitnesses.Arguments(entered, newExpression.ContextTypes) : []);

        // A creation with no semantic default witness calls the compatibility constructor, which still takes the
        // hidden slot values first.
        witnesses ??= [];
        witnesses.InsertRange(0, constructionFactory is null && newExpression.Type is not TypeParameter
            ? SlotValues(Unaliased(TypeNameEmitter.Closed(newExpression.Type)), diagnostics)
            : []);

        if(constructionFactory is null && OverloadNames.Marker(newExpression.Constructor) is { } marker)
        {
            witnesses.Insert(0, OverloadNames.MarkerArgument(marker));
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

        EmitArguments(
            newExpression.Arguments, newExpression.Constructor?.ParametersList, newExpression.ParameterTypes,
            writer, diagnostics, newExpression.Constructor);

        if(tupleFactory)
        {
            writer.Append(")");
        }

        writer.Append(")");

        if(initialized is { } entries)
        {
            writer.Append($", {entries.Target} => {{ ");

            foreach(var entry in newExpression.Initializer)
            {
                writer.Append(UnsafeReach.Entry(newExpression, entry, entries.Target, RenderInitialized(entry, diagnostics)) + " ");
            }

            writer.Append("})");
            return;
        }

        EmitObjectInitializer(newExpression.Initializer, writer, diagnostics);
    }

    private static void EmitObjectInitializer(
        IReadOnlyList<ObjectInitializerAssignment> initializer, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(initializer.Count == 0)
        {
            return;
        }

        writer.Append(" { ");

        EmitList.Separated(initializer, ", ", writer, assignment =>
        {
            // A collection element writes only its value: C# reads a bare element as a call to Add,
            // which is what the model already resolved it to.
            if(assignment.MemberName is { } member)
            {
                writer.Append($"{IdentifierSpelling.Of(member)} = ");
            }

            EmitEntering(assignment.Value, InitializedSlot(assignment), writer, diagnostics);
        });

        writer.Append(" }");
    }

    private static void EmitFallback(CoalesceExpression coalesce, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var fallback = Unaliased(TypeNameEmitter.Closed(coalesce.Left.Type)) is UnionType held && OptionalUnion.InnerType(held) is { } inner ? inner : coalesce.Type;

        if(EmitReencoded(coalesce.Right, fallback, writer, diagnostics))
        {
            return;
        }

        if(EnteringBase(coalesce.Right.Type, fallback) is var (opening, closing))
        {
            writer.Append(opening);
            EmitSubExpression(coalesce.Right, PrefixPrecedence, writer, diagnostics);
            writer.Append(closing);
            return;
        }

        EmitSubExpression(coalesce.Right, CoalescePrecedence, writer, diagnostics);
    }

    /// <summary>
    /// The place an initializer entry's value enters: the member it assigns, or the parameter of the <c>Add</c> its
    /// element resolved to, or that parameter's element when <c>Add</c> collects its arguments one by one.
    /// </summary>
    internal static IMistType? InitializedSlot(ObjectInitializerAssignment entry)
    {
        if(entry.MemberName is not null || entry.Add is not { } add || entry.AddParameterTypes is not { Count: > 0 } parameterTypes)
        {
            return entry.TargetType;
        }

        return Collected([entry.Value], add.ParametersList, parameterTypes) is var (slot, element) && slot == 0 ? element : parameterTypes[0];
    }

    internal static string RenderInitialized(ObjectInitializerAssignment entry, DiagnosticBag diagnostics)
    {
        var scratch = new CSharpWriter();
        EmitEntering(entry.Value, InitializedSlot(entry), scratch, diagnostics);
        return scratch.ToString();
    }

    private static string? CollidingName(Method? method, IMistType? receiverType, Expression? receiverExpression)
    {
        var held = receiverExpression is null or ThisExpression ? EnclosingType : receiverType;

        if((AbstractDispatch.AnswerName(method, held) ?? AbstractDispatch.RenamedAnswerName(method, held)) is { } answered)
        {
            return answered;
        }

        if(AbstractDispatch.RouteName(method, receiverExpression) is { } route)
        {
            return route;
        }

        if(AbstractDispatch.RestatedCallName(method, receiverExpression is ThisExpression ? EnclosingType ?? receiverType : receiverType ?? (receiverExpression is null ? EnclosingType : null)) is { } restated)
        {
            return restated;
        }

        if(DefaultMemberDuplication.ClosingCallName(method, receiverExpression is ThisExpression ? EnclosingType ?? receiverType : receiverType ?? (receiverExpression is null ? EnclosingType : null)) is { } copied)
        {
            return copied;
        }

        var closed = receiverType is null ? null : TypeNameEmitter.Closed(receiverType);
        var receiver = closed is null || ReferenceEquals(closed, UnionSpecialization.Current()?.Definition)
            ? UnionSpecialization.Current()
            : closed;

        return (method is not null && receiver is not null ? UnionSpecialization.CollidingName(method, receiver) : null) ?? AbstractDispatch.DistinctName(method);
    }

    private static void EmitMemberAccess(
        MemberAccessExpression memberAccess,
        (IReadOnlyList<IMistType> Arguments, IReadOnlyList<TypeParameter>? Parameters) typeArguments,
        CSharpWriter writer,
        DiagnosticBag diagnostics,
        string? memberName = null,
        IMistType? receiverAs = null,
        bool staticReceiver = false)
    {
        using var tupleReceiver = LocatingTupleReceiver(memberAccess);

        // A size-agnostic read of the pack, answered by the specialization rather than emitted: at
        // this width the arity is a constant, and there is no C# value standing for the pack to
        // read it off.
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
                ?? $"{TypeNameEmitter.Emit(declaring)}.{IdentifierSpelling.Of(memberAccess.MemberName)}");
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

        if(memberAccess.Member is PropertyResult { Property: { Modifiers.IsIntrinsic: true } property }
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
                writer.Append(TypeNameEmitter.Emit(boundBase));
                writer.Append(")");
                EmitSubExpression(memberAccess.Receiver, PrefixPrecedence, writer, diagnostics);
                writer.Append(")");
            }
        }
        else if(!EmitLentReceiver(memberAccess.Receiver, writer, diagnostics))
        {
            EmitSubExpression(memberAccess.Receiver, PostfixPrecedence, writer, diagnostics);
        }

        writer.Append(memberAccess.IsConditional ? "?." : ".");
        writer.Append(CalleeName(memberName ?? memberAccess.MemberName, typeArguments.Arguments, typeArguments.Parameters));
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

        var read = $"{TypeNameEmitter.Emit(closing)}.{IdentifierSpelling.Of(memberAccess.MemberName)}";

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
    private static int? FlattenedTupleSlot(IReadOnlyList<Parameter> parameters)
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

    private static void EmitFlattened(
        IReadOnlyList<Expression> arguments,
        IReadOnlyList<Parameter> parameters,
        IReadOnlyList<IMistType>? parameterTypes,
        int flattened,
        CSharpWriter writer,
        DiagnosticBag diagnostics,
        Method? callee)
    {
        var trailing = parameters.Count - flattened - 1;
        var absorbed = arguments.Count - flattened - trailing;

        for(var i = 0; i < flattened; i++)
        {
            Separate(i, writer);
            writer.Append(ArgumentKeywords.For(parameters[i]));
            EmitArgument(arguments[i], parameters[i], parameterTypes is not null && i < parameterTypes.Count ? parameterTypes[i] : null,
                writer, diagnostics, callee);
        }

        Separate(flattened, writer);
        EmitPacked(arguments, flattened, absorbed,
            parameterTypes is not null && flattened < parameterTypes.Count ? parameterTypes[flattened] : parameters[flattened].Type,
            writer, diagnostics);

        for(var i = arguments.Count - trailing; i < arguments.Count; i++)
        {
            writer.Append(", ");
            var parameterIndex = parameters.Count - (arguments.Count - i);
            writer.Append(ArgumentKeywords.For(parameters[parameterIndex]));
            EmitArgument(arguments[i], parameters[parameterIndex],
                parameterTypes is not null && parameterIndex < parameterTypes.Count ? parameterTypes[parameterIndex] : null,
                writer, diagnostics, callee);
        }
    }

    /// <summary>
    /// The absorbed arguments as ONE tuple value. The widths C#'s tuple syntax cannot spell are
    /// named through ValueTuple, which is also why the single case uses Create rather than a
    /// constructor -- it infers the element type the call site never wrote.
    /// </summary>
    private static void EmitPacked(
        IReadOnlyList<Expression> arguments,
        int start,
        int count,
        IMistType tupleType,
        CSharpWriter writer,
        DiagnosticBag diagnostics)
    {
        if(count <= 0)
        {
            writer.Append("default(System.ValueTuple)");
            return;
        }

        if(count == 1 && arguments[start] is SpreadExpression forwarded)
        {
            EmitExpression(forwarded.Operand, writer, diagnostics);
            return;
        }

        writer.Append(count == 1 ? "System.ValueTuple.Create(" : "(");

        var elements = tupleType switch
        {
            TupleType tuple => tuple.ElementTypes,
            NamedTupleType named => named.ElementTypes,
            _ => [],
        };

        for(var i = 0; i < count; i++)
        {
            Separate(i, writer);
            var argument = arguments[start + i];
            var target = i < elements.Count ? elements[i] : null;
            var pinned = target is null ? null : OverloadPinning.CastFor(argument, target, overloaded: true);

            if(pinned is not null)
            {
                writer.Append($"(({pinned})");
                if(argument is LambdaExpression)
                {
                    writer.Append("(");
                }

                EmitSubExpression(argument, PrefixPrecedence, writer, diagnostics);
                if(argument is LambdaExpression)
                {
                    writer.Append(")");
                }

                writer.Append(")");
            }
            else
            {
                EmitCoerced(argument, target, writer, diagnostics);
            }
        }

        writer.Append(")");
    }

    private static void Separate(int index, CSharpWriter writer)
    {
        if(index > 0)
        {
            writer.Append(", ");
        }
    }

    private static int? TupleWidth(IMistType type)
    {
        var elements = TypeNameEmitter.Closed(type) switch
        {
            NamedTupleType named => named.Underlying.ElementTypes,
            TupleType tuple => tuple.ElementTypes,
            _ => null,
        };

        if(elements is null)
        {
            return null;
        }

        if(!elements.Any(e => e is SpreadType))
        {
            return elements.Count;
        }

        return Monomorph.InScope() is { } monomorph && SpreadPack(elements) is { } pack && monomorph.Binds(pack)
            ? elements.Count - 1 + monomorph.Expansion(pack).Count
            : null;
    }

    private static TypeParameter? SpreadPack(IReadOnlyList<IMistType> elements)
    {
        return elements.OfType<SpreadType>().Select(spread => spread.Operand).OfType<TypeParameter>().FirstOrDefault();
    }

    private static void EmitTupleElements(
        Expression operand, int width, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        for(var i = 0; i < width; i++)
        {
            if(i > 0)
            {
                writer.Append(", ");
            }

            EmitExpression(operand, writer, diagnostics);
            writer.Append($".Item{i + 1}");
        }
    }

    private static int? PackArity(MemberAccessExpression memberAccess)
    {
        return memberAccess.MemberName == "Length"
            && memberAccess.Receiver is TypeReferenceExpression { ReferencedType: TypeParameter { IsPack: true } pack }
                ? MonomorphReference.Width(TypeNameEmitter.Closed(pack))
                : null;
    }

    internal static string FunctionName(FunctionReferenceExpression reference)
    {
        var (arguments, parameters) = ExtensionBlockEmitter.CallTypeArguments(reference.Method, reference.TypeArguments);
        var name = CollidingName(reference.Method, reference.Receiver?.Type, reference.Receiver);
        return CalleeName(name ?? LocalNames.Of(reference.Method), arguments, parameters) + AbstractDispatch.RouteTypeArguments(name, EmitTypeArguments(arguments, parameters));
    }

    private static string CalleeName(
        string declaredName, IReadOnlyList<IMistType> typeArguments, IReadOnlyList<TypeParameter>? parameters)
    {
        if(TypeNameEmitter.SpecializedCallName(typeArguments, parameters) is { } specialized)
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
        if(typeArguments.Count == 0 || TypeNameEmitter.SpecializedCallName(typeArguments, parameters) is not null)
        {
            return "";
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
            slot.Closed is LiftedType lifted
                && slot.Parameter?.Domain is { } domain
                && DependentCarrierNames.Carrier(domain, lifted) is { } carrier
                    ? carrier
                    : TypeNameEmitter.Emit(slot.Argument));

        var fillers = parameters is null
            ? []
            : SlotLift.Fillers(typeArguments, parameters).Select(TypeNameEmitter.Emit);
        var written = spelled.Concat(fillers).ToList();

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
            InvocationExpression or IndexExpression when CompletesPromoted(expression) && !blockingAwaits => PrefixPrecedence,
            IsPatternExpression => RelationalPrecedence,
            AsExpression { Kind: AsConversionKind.Identity } identity => GetPrecedence(identity.Operand),
            SwitchExpression => SwitchPrecedence,
            CoalesceExpression => CoalescePrecedence,
            AssignmentExpression or CompoundAssignmentExpression { IncrementForm: IncrementForm.None } => AssignmentPrecedence,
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
            UnaryOperatorKind.Negate => "-",
            UnaryOperatorKind.LogicalNot => "!",
            UnaryOperatorKind.FromEnd => "^",
            _ => EmissionDiagnostics.Fallback("unary operator", kind.ToString(), "/* unknown unary */"),
        };
    }
}