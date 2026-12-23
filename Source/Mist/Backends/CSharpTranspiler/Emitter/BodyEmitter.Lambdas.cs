using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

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

    private static NominalScope HandingNominally(IEnumerable<LambdaExpression> lambdas)
    {
        var enclosing = nominalLambdas;
        nominalLambdas = new HashSet<LambdaExpression>(lambdas, ReferenceEqualityComparer.Instance);
        return new NominalScope(enclosing);
    }

    private sealed class NominalScope(HashSet<LambdaExpression>? enclosing) : IDisposable
    {
        public void Dispose()
        {
            nominalLambdas = enclosing;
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
        var tracked = TracksDelegate(function) ? TemporaryName() : null;
        if(returnsConstruction)
        {
            var runtime = ConstructionLowering.Runtime();
            writer.Append($"{runtime}.Result({runtime}.Begin(out var {tracked}), ");
        }

        writer.Append($"{LocalNames.Identifier(callee.Local)}({callee.Passing} this");
        var parameters = invocation.Parameters;
        if(tracked is not null)
        {
            writer.Append($", {ConstructionCallArgument(tracked, returnsConstruction)}");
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

    private static void EmitLambda(
        LambdaExpression lambda, CSharpWriter writer, DiagnosticBag diagnostics,
        (string Function, string Receiver)? localFunction = null)
    {
        if(nominalLambdas?.Remove(lambda) == true)
        {
            var handed = string.Join(", ", lambda.Parameters.Select(_ => TemporaryName()));
            writer.Append($"({handed}) => (({TypeNameEmitter.Emit(lambda.Type)})(");
            EmitLambda(lambda, writer, diagnostics);
            writer.Append($"))({handed})");
            return;
        }

        var target = lambda.UnionCarrierDelegateType ?? lambda.Type;
        var track = target is IFunctionType function && TracksDelegate(function);
        var call = track ? TemporaryName() : null;
        using var construction = EnterConstructionCall(call);
        using var lifetimes = EnterLifetimes(lambda);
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

            WithCleanupAwaits(lambda.IsAsync, lambda.Result ?? (object?)lambda.Body, () => EmitLambdaBody(lambda, call, writer, diagnostics, localFunction));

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
    /// A lambda outside any body, such as a field's initializer, plans its own lifetimes. One that would hold a
    /// stack-only value across an await gets no plan, because C# refuses the hold.
    /// </summary>
    private static IDisposable? EnterLifetimes(LambdaExpression lambda)
    {
        return lambda.Result is null || !ReferenceEquals(LifetimeLowering.Active, LifetimePlan.Empty)
            || BodyWalker.DescendantsAndSelf(lambda).OfType<LambdaExpression>().Any(HoldsStackOnlyAcrossAwait)
                ? null : LifetimeLowering.Enter(lambda, lambda);
    }

    private static bool HoldsStackOnlyAcrossAwait(LambdaExpression lambda)
    {
        return lambda is { IsAsync: true, Result: { } result } && ContainsAwait(result) && LentValues.Within(result).Any(held => RefStructs.Is(held.Type));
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
        (string Function, string Receiver)? localFunction)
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

            if(call is null && localFunction is null && !lambda.Parameters.Any(parameter => CapturedReceivers.Box(parameter) is not null)
                && !keeps && !NeedsStatements(result, discarded) && !RestoresAfterStatement(result) && !LifetimeLowering.Lends(result) && discard is null && owners.Count == 0 && !(discarded && unit) && !awaited)
            {
                writer.Append(" ");
                EmitEntering(result, slot, writer, diagnostics);
                return;
            }

            writer.AppendLine();

            using(writer.Block())
            {
                EmitOwing(lambda.IsAsync, writer, owing =>
                {
                    EmitLambdaBindings(lambda, call, localFunction is null, owing);
                    DeclareKeptLocals(result, owing);
                    List<(string?, string)> held = [.. LifetimeLowering.Lend(result, owing, awaited).Select(value => ((string?)value.Flag, Released(value.Temp, value.Type)))];
                    EmitWrapped(held, 0, () =>
                    {
                        if(awaited)
                        {
                            EmitDiscardedTask(result, result, () => { }, owing, diagnostics);
                            return;
                        }

                        EmitWithPatternOwners(owners, () => EmitSequenced(result, discarded ? discard : "return ", owing, diagnostics, slot: slot,
                            constructionReturn: !discarded && slot is not null && ConstructionLowering.Carries(slot) ? call : null), owing);
                    }, owing);
                });
                if(discarded && unit)
                {
                    writer.WriteLine(UnitReturn);
                }
            }

            return;
        }

        writer.AppendLine();

        using(writer.Block())
        {
            EmitLambdaBindings(lambda, call, localFunction is null, writer);
            if(lambda.Body is { } body)
            {
                EmitOwing(lambda.IsAsync, writer, owing => EmitReturningUnit(YieldsUnit(lambda), body, owing, diagnostics));
            }
        }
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
        }
    }
}