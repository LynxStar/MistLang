using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    /// <summary>
    /// Whether an await inside the construct being emitted has to block. False in a method body, which
    /// <see cref="AsyncPromotion"/> makes async so the await can be real; true inside a lambda whose
    /// delegate type is synchronous.
    /// </summary>
    [ThreadStatic]
    private static bool blockingAwaits;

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

    private static bool EmitLocalReceiverLambdaCall(InvocationExpression call, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(LocalReceiverLambdas.Callee(call) is not { } callee)
        {
            return false;
        }

        writer.Append($"{LocalNames.Identifier(callee.Local)}({callee.Passing} this");
        if(HasArguments(call.Arguments, call.Parameters))
        {
            writer.Append(", ");
        }

        EmitArguments(call.Arguments, call.Parameters, call.ParameterTypes, writer, diagnostics);
        writer.Append(")");
        return true;
    }

    private static void EmitLambda(
        LambdaExpression lambda, CSharpWriter writer, DiagnosticBag diagnostics,
        (string Function, string Receiver)? localFunction = null)
    {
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

            WithCleanupAwaits(lambda.IsAsync, () => EmitLambdaBody(lambda, writer, diagnostics, localFunction));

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
    /// What the lambda's delegate says it returns, which is what decides whether an await inside it can
    /// be a real one. Falls back to the body's own type where the position fixed no delegate.
    /// </summary>
    private static IMistType ResultTypeOf(LambdaExpression lambda)
    {
        return lambda.Type is IFunctionType function
            ? function.ReturnType
            : lambda.Result?.Type ?? lambda.Type
            ;
    }

    /// <summary>
    /// Parameters are always spelled with their types, even where source left them implicit. The types
    /// are the ones the MODEL resolved, so this stops C# inferring its own from the target and reaching a
    /// different answer -- and it costs nothing, C# accepting an explicit list wherever it accepts an
    /// implicit one.
    /// </summary>
    private static void EmitLambdaBody(
        LambdaExpression lambda, CSharpWriter writer, DiagnosticBag diagnostics, (string Function, string Receiver)? localFunction)
    {
        var parameters = lambda.Parameters.Select(
            parameter => $"{TypeNameEmitter.Emit(parameter.Type)} {LocalNames.Identifier(parameter)}");

        if(localFunction is { } local)
        {
            writer.Append($"{local.Function}({string.Join(", ", parameters.Prepend(local.Receiver))})");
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
            var discarded = EndedValues.ReturnsNothing(lambda) && (!unit || ending);
            var discard = discarded && !ending ? DiscardedResult.Lead(result) : null;
            var owners = LifetimeLowering.Active.Bound(result);

            var slot = lambda.IsAsync ? TaskResult.Of(ResultTypeOf(lambda)) : ResultTypeOf(lambda);

            var keeps = KeepsWithin(result);

            if(localFunction is null && !lambda.Parameters.Any(parameter => CapturedReceivers.Box(parameter) is not null)
                && !keeps && !NeedsStatements(result, discarded) && !RestoresAfterStatement(result) && LentValues.Within(result).Count == 0 && discard is null && owners.Count == 0 && !(ending && unit))
            {
                writer.Append(" ");
                EmitEntering(result, slot, writer, diagnostics);
                return;
            }

            writer.AppendLine();

            using(writer.Block())
            {
                EmitLambdaBindings(lambda, writer);
                DeclareKeptLocals(result, writer);
                List<(string?, string)> held = [.. LifetimeLowering.Lend(result, writer).Select(value => ((string?)value.Flag, Released(value.Temp, value.Type)))];
                EmitWrapped(held, 0, () => EmitWithPatternOwners(owners, () => EmitSequenced(result, discarded ? discard : "return ", writer, diagnostics, slot: slot), writer), writer);
                if(ending && unit)
                {
                    writer.WriteLine(UnitReturn);
                }
            }

            return;
        }

        writer.AppendLine();

        using(writer.Block())
        {
            EmitLambdaBindings(lambda, writer);
            if(lambda.Body is { } body)
            {
                EmitReturningUnit(YieldsUnit(lambda), body, writer, diagnostics);
            }
        }
    }

    private static void EmitLambdaBindings(LambdaExpression lambda, CSharpWriter writer)
    {
        foreach(var parameter in lambda.Parameters)
        {
            CapturedReceivers.EmitBinding(parameter, LocalNames.Identifier(parameter), writer);
        }
    }
}