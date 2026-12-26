using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    /// <summary>
    /// Whether an await in the construct being emitted has to block, because the C# body around it is synchronous and
    /// cannot be promoted, as a lambda filling a synchronous delegate type is. <see cref="AsyncPromotion"/> makes any
    /// other body async.
    /// </summary>
    [ThreadStatic]
    private static bool blockingAwaits;

    [ThreadStatic]
    private static HashSet<LambdaExpression>? nominalLambdas;

    [ThreadStatic]
    private static NominalSlot? nominalSlot;

    private static NominalScope HandingNominally(Expression argument, IMistType? declared, bool initializes, bool isBoundLate)
    {
        var scope = new NominalScope(nominalLambdas, nominalSlot);
        nominalLambdas = new HashSet<LambdaExpression>(DynamicOperands.NominalLambdas(argument, declared), ReferenceEqualityComparer.Instance);
        nominalSlot = new NominalSlot(argument, declared, initializes, isBoundLate);
        return scope;
    }

    private static string PinnedNominally(Expression argument, IMistType slot, string pinned)
    {
        var isWhole = pinned == TypeNameEmitter.Emit(slot);
        slot = isWhole ? slot : UnionSpecialization.Present(slot);
        if(nominalSlot is not { } handed || !ReferenceEquals(argument, handed.Argument) || (!isWhole && pinned != TypeNameEmitter.Emit(slot)))
        {
            return pinned;
        }

        var closed = TypeNameEmitter.Closed(slot);
        if(!handed.Initializes && !NominalDelegates.Lacks(handed.Declared, closed, closed, convertsTuples: !handed.IsBoundLate))
        {
            nominalLambdas = null;
            return pinned;
        }

        return handed.Declared is { } declared && !(handed.Initializes && NominalDelegates.Carries(declared, closed, argument))
            ? TypeNameEmitter.EmitDeclared(isWhole ? declared : UnionSpecialization.Present(declared), slot) : TypeNameEmitter.EmitNominal(slot);
    }

    private sealed record NominalSlot(Expression Argument, IMistType? Declared, bool Initializes, bool IsBoundLate);

    private sealed class NominalScope(HashSet<LambdaExpression>? enclosing, NominalSlot? enclosingSlot) : IDisposable
    {
        public void Dispose()
        {
            nominalLambdas = enclosing;
            nominalSlot = enclosingSlot;
        }
    }

    private static void EmitLocalReceiverLambda(
        LocalVariable local, LambdaExpression lambda, LocalReceiverLambdas receiver, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var owner = RespelledGroups.OpenOwner(receiver.Owner);
        var result = ((IFunctionType)local.Type).ReturnType;
        var returnType = OptionalUnion.IsVoid(result) ? "void" : TypeNameEmitter.Emit(result);
        var signature = ($"{returnType} {LocalNames.Identifier(local)}", $"{receiver.Passing} {TypeNameEmitter.Emit(owner)} {ReceiverSpelling.Carrier}");

        using var mutability = ReceiverSpelling.WithReadonly(receiver.Passing == "in");
        using var carried = ReceiverSpelling.Enter(owner, qualifiesEveryMember: true);
        EmitLambda(lambda, writer, diagnostics, signature);
    }

    private static bool EmitLocalReceiverLambdaCall(
        InvocationExpression invocation, CSharpWriter writer, DiagnosticBag diagnostics, bool returnsConstruction)
    {
        if(LocalReceiverLambdas.Callee(invocation) is not { } callee)
        {
            return false;
        }

        var function = (IFunctionType)callee.Local.Type;
        var existing = OwnerCall(invocation);
        var tracked = TracksDelegate(function) ? existing ?? TemporaryName() : null;
        using var entered = existing is null ? EnterCall(tracked, writer) : null;
        if(returnsConstruction)
        {
            writer.Append($"{ConstructionLowering.Runtime()}.Result({BeginCall(tracked!)}, ");
        }

        writer.Append($"{LocalNames.Identifier(callee.Local)}({callee.Passing} this");
        var parameters = invocation.Parameters;
        if(tracked is not null)
        {
            writer.Append($", {ConstructionCallArgument(tracked, returnsConstruction || existing is not null)}");
            parameters ??= [.. function.ParameterTypes.Select(type => new Parameter("", type, default))];
        }

        if(HasArguments(invocation.Arguments, parameters))
        {
            writer.Append(", ");
        }

        EmitArguments(invocation.Arguments, parameters, invocation.ParameterTypes, writer, diagnostics, construction: tracked);
        writer.Append(returnsConstruction ? "))" : ")");
        return true;
    }

    private static void EmitLift(AsyncExpression lift, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var result = TaskResult.Of(lift.Type) ?? lift.Operand.Type;
        var awaits = EvaluatedAwaits(lift.Operand).Any();
        var constructs = ConstructionLowering.Carries(result);
        var schedule = constructs
            ? $"{ConstructionLowering.Runtime()}.{(awaits ? "ScheduleAsync" : "Schedule")}"
            : $"{TypeNames.Of("System.Threading.Tasks.Task")}.Run{(awaits ? "" : TaskProjection.RunArgument(lift.Type))}";
        var lambda = new LambdaExpression(lift.Node, [], lift.Operand, null, false, new FunctionType([], awaits ? lift.Type : result)) { IsAsync = awaits };
        writer.Append($"{schedule}(");
        EmitLambda(lambda, writer, diagnostics, constructionValue: constructs);
        writer.Append(")");
    }

    private static void EmitLambda(
        LambdaExpression lambda, CSharpWriter writer, DiagnosticBag diagnostics,
        (string Function, string Receiver)? localFunction = null, bool constructionValue = false)
    {
        if(nominalLambdas?.Remove(lambda) == true)
        {
            var handed = string.Join(", ", lambda.Parameters.Select(_ => TemporaryName()));
            writer.Append($"({handed}) => (({TypeNameEmitter.Emit(lambda.Type)})(");
            EmitLambda(lambda, writer, diagnostics);
            writer.Append($"))({handed})");
            return;
        }

        using var query = ConstructionLowering.EnterQuery(lambda);
        var target = lambda.UnionCarrierDelegateType ?? lambda.Type;
        var track = !constructionValue && target is IFunctionType function && (ConstructionLowering.WithinQuery ? CarriesConstruction(function) : TracksDelegate(function));
        var call = track ? TemporaryName() : null;
        using var construction = EnterConstructionCall(call);
        using var lifetimes = EnterLifetimes(lambda);
        using var spelled = SpellingResults(lambda);
        using var emitting = Emitting(lambda.Result ?? (object?)lambda.Body);
        var enclosing = blockingAwaits;
        blockingAwaits = TaskResult.Of(ResultTypeOf(lambda)) is null;

        try
        {
            // A lambda needs a delegate type before C# can pass it through a union carrier's operator.
            if(lambda.UnionCarrierDelegateType is { } arm)
            {
                writer.Append($"({TypeNameEmitter.Emit(arm)})(");
            }

            if(track && localFunction is null)
            {
                writer.Append($"{ConstructionLowering.Runtime()}.Remember<{TypeNameEmitter.Emit(target)}>(");
            }

            WithCleanupAwaits(lambda.IsAsync, lambda.Result ?? (object?)lambda.Body, () => EmitLambdaBody(lambda, call, writer, diagnostics, localFunction, constructionValue));

            if(track && localFunction is null)
            {
                writer.Append(")");
            }

            if(lambda.UnionCarrierDelegateType is not null)
            {
                writer.Append(")");
            }
        }
        finally
        {
            blockingAwaits = enclosing;
        }
    }

    /// <summary>
    /// A lambda outside any body, such as a field's initializer, plans its own lifetimes. A query there plans them for its
    /// lambdas, which could not tell from themselves that C# makes trees of them.
    /// </summary>
    private static IDisposable? EnterLifetimes(Expression expression)
    {
        return ReferenceEquals(LifetimeLowering.Active, LifetimePlan.Empty)
            && (expression is LambdaExpression || (expression is InvocationExpression call && QueriedLambdas.Of(call).Any()))
            ? LifetimeLowering.Enter(expression, expression) : null;
    }

    /// <summary>
    /// The delegate's return type rather than the body's, since it decides whether an await inside can be a real one.
    /// </summary>
    internal static IMistType ResultTypeOf(LambdaExpression lambda)
    {
        return lambda.Type is IFunctionType function
            ? function.ReturnType
            : lambda.Result?.Type ?? lambda.Type
            ;
    }

    /// <summary>
    /// Parameters are always spelled with the types the model resolved, so C# cannot infer different ones from the
    /// target.
    /// </summary>
    private static void EmitLambdaBody(
        LambdaExpression lambda, string? call, CSharpWriter writer, DiagnosticBag diagnostics,
        (string Function, string Receiver)? localFunction, bool constructionValue)
    {
        var parameters = lambda.Parameters.Select(
            parameter => $"{TypeNameEmitter.Emit(parameter.Type)} {LocalNames.Identifier(parameter)}");

        if(localFunction is { } local)
        {
            writer.Append($"{local.Function}({string.Join(", ", parameters.Prepend(call is null ? local.Receiver : $"{local.Receiver}, {ConstructionLowering.Runtime()}.Call {call}"))})");
        }
        else
        {
            writer.Append(lambda.IsAsync ? "async " : "");
            writer.Append(lambda.IsStatic && !ReadsHiddenValues(lambda) ? "static (" : "(");
            writer.Append($"{string.Join(", ", parameters)}) =>");
        }

        if(lambda.Result is { } result)
        {
            var ending = LifetimeLowering.Active.EndsAtStatement(result);
            var unit = YieldsUnit(lambda);
            var discarded = EndedValues.ReturnsNothing(lambda) && (!unit || ending || lambda.IsAsync || !OptionalUnion.IsVoid(result.Type));
            var discard = discarded && !ending ? DiscardedResult.Lead(result) : null;
            var owners = LifetimeLowering.Active.Bound(result);

            var slot = lambda.IsAsync ? TaskResult.Of(ResultTypeOf(lambda)) : ResultTypeOf(lambda);

            var keeps = KeepsWithin(result);
            var awaited = discarded && EndedValues.AwaitedBy(lambda) is not null;

            if(call is null && localFunction is null && !lambda.Parameters.Any(parameter => CapturedReceivers.Box(parameter) is not null || LocalNames.OwnsBoundCell(parameter)
                || LifetimeLowering.Active.ReleaseOf(parameter) is not LifetimeRelease.None)
                && !keeps && !NeedsStatements(result, discarded) && !RestoresAfterStatement(result) && !LifetimeLowering.Lends(result) && discard is null && owners.Count == 0 && !(discarded && unit) && !awaited)
            {
                var mark = ElementMark(lambda, diagnostics);
                writer.Append(mark is null ? " " : $" ({mark} || true) && (");
                if(constructionValue)
                {
                    EmitConstructionValue(result, slot!, writer, diagnostics);
                }
                else
                {
                    EmitEntering(result, slot, writer, diagnostics);
                }

                writer.Append(mark is null ? "" : ")");
                return;
            }

            using var written = QueriedValues.EnterStatements();
            writer.AppendLine();

            using(writer.Block())
            {
                EmitOwing(lambda.IsAsync, writer, owing =>
                {
                    EmitLambdaBindings(lambda, call, localFunction is null, owing);
                    DeclareKeptLocals(result, owing);
                    var held = LambdaReleases(lambda, owing);
                    held.AddRange(LifetimeLowering.Lend(result, owing, awaited).Select(value => ((string?)value.Flag, Released(value.Temp, value.Type))));
                    EmitWrapped(held, 0, () =>
                    {
                        if(awaited)
                        {
                            EmitDiscardedTask(result, result, () => { }, owing, diagnostics);
                            return;
                        }

                        EmitWithPatternOwners(owners, () => EmitApart(result, () => EmitSequenced(result, discarded ? discard : "return ", owing, diagnostics, slot: slot,
                            constructionReturn: !discarded && slot is not null && ReturnsConstruction(slot) ? call : null, constructionValue: constructionValue), owing, diagnostics), owing);
                    }, owing);
                });
                if(discarded && unit)
                {
                    writer.WriteLine(UnitReturn);
                }
            }

            return;
        }

        using var statements = QueriedValues.EnterStatements();
        writer.AppendLine();

        using(writer.Block())
        {
            EmitLambdaBindings(lambda, call, localFunction is null, writer);
            if(lambda.Body is { } body)
            {
                EmitOwing(lambda.IsAsync, writer, owing =>
                    EmitWrapped(LambdaReleases(lambda, owing), 0, () => EmitReturningUnit(YieldsUnit(lambda), body, owing, diagnostics), owing));
            }
        }
    }

    private static List<(string?, string)> LambdaReleases(LambdaExpression lambda, CSharpWriter writer)
    {
        var held = new List<(string?, string)>();
        foreach(var parameter in lambda.Parameters)
        {
            var release = LifetimeLowering.Active.ReleaseOf(parameter);
            if(release is not LifetimeRelease.None)
            {
                var flag = release is LifetimeRelease.Guarded ? LifetimeLowering.Flag(parameter, owned: true, writer) : null;
                held.Add((flag, ReleaseLocal(parameter)));
            }
        }

        return held;
    }

    private static void EmitLambdaBindings(LambdaExpression lambda, string? call, bool receive, CSharpWriter writer)
    {
        if(call is not null)
        {
            if(receive)
            {
                writer.WriteLine($"var {call} = {ConstructionLowering.Runtime()}.Receive();");
            }

            for(var index = 0; index < lambda.Parameters.Count; index++)
            {
                ConstructionLowering.DeclareLambdaParameter(lambda.Parameters[index], call, index, writer);
            }
        }

        foreach(var parameter in lambda.Parameters)
        {
            CapturedReceivers.EmitBinding(parameter, LocalNames.Identifier(parameter), writer);
            LocalNames.EmitBoundCell(parameter, writer);
        }
    }
}