using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class AccessorLocalReceiverLimits
{
    public static bool Refuse(object body, StructType owner, DiagnosticBag diagnostics)
    {
        foreach(var (node, context) in BodyWalker.DescendantsAndSelf(body, default(Context), Enter))
        {
            var refusal = node switch
            {
                FunctionReferenceExpression reference when AsyncPromotion.TakesReceiver(reference.Method, owner)
                    => (reference.Node, "a delegate cannot hold the receiver by reference"),
                LocalFunctionStatement local when AsyncPromotion.TakesReceiver(local.Function, owner) && AsyncPromotion.EmitsAsync(local.Function)
                    => (local.Function.DeclarationNode ?? local.Body.Node, "an asynchronous local function cannot take a receiver by reference"),
                InvocationExpression { Method: { } method } invocation when context.Deferred && AsyncPromotion.TakesReceiver(method, owner)
                    => (invocation.Node, "a lambda, async block or async lift cannot capture the receiver by reference"),
                Expression expression when context.InLocal && context.Deferred && ReachesReceiver(expression)
                    => (expression.Node, "a lambda, async block or async lift cannot capture the receiver by reference"),
                _ => (null, ""),
            };

            if(refusal.Item1 is { } at)
            {
                diagnostics.ReportAtNodeTyped(BackendDiagnostics.AccessorLocalReceiverUnavailable, at, null, new TextValue(refusal.Item2));
                return true;
            }
        }

        return false;
    }

    private static bool ReachesReceiver(Expression expression)
    {
        return ThisEscapes.ReachesThis(expression)
            || expression is FunctionReferenceExpression { Receiver: null, Method: { Modifiers.IsStatic: false, DeclaringType: not null } };
    }

    private static Context Enter(object node, Context context)
    {
        return node switch
        {
            LocalFunctionStatement => context with { InLocal = true },
            LambdaExpression or AsyncBlockExpression or AsyncExpression { IsLift: true } => context with { Deferred = true },
            _ => context,
        };
    }

    private readonly record struct Context(bool InLocal, bool Deferred);
}