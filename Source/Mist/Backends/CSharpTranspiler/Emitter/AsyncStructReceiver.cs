using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class AsyncStructReceiver
{
    public static bool NeedsCell(Method? method)
    {
        return AsyncLentLocations.AsyncBody(method) is { } declaration && RequiresLocation(declaration);
    }

    public static bool RequiresLocation(Method method, MemberType? self = null)
    {
        var declaration = AsyncPromotion.Declaration(method);
        return (self ?? declaration.DeclaringType) is StructType receiver && !declaration.Modifiers.IsStatic && declaration.Body is not null
            && (AsyncReceiverSignatures.MayAliasReceiver(declaration) || AsyncReceiverSignatures.Writes(declaration, receiver));
    }

    public static string? DeclarationRefusal(Method method, MemberType? self)
    {
        return self is StructType { IsRef: true } && method is not Constructor && !method.Modifiers.IsStatic
            && AsyncLentLocations.AsyncBody(method)?.Body is { } body
            && (AsyncReceiverSignatures.MayAliasReceiver(method) || BodyWalker.DescendantsAndSelf(body).Any(node => ThisEscapes.ReachesThis(node)))
            ? "the receiver is restricted to the stack"
            : null;
    }

    public static void RefuseConditional(InvocationExpression call, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        AsyncLentLocations.Refuse(call.Method!, call.Node, "the conditional receiver selects a value inside optional storage", diagnostics);
        writer.Append("default!");
    }

    public static void RefuseDefault(Method method, SyntaxNode node, DiagnosticBag diagnostics)
    {
        AsyncLentLocations.Refuse(method, node, "the abstract default has no storage cell for the implementing struct", diagnostics);
    }
}