using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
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

    /// <summary>
    /// A member that writes its receiver only through a rebound ref local keeps its instance form, which runs on a copy, so
    /// that a call with no original storage to lend still compiles. This second form takes that storage where a call has it.
    /// </summary>
    public static bool HasStorageForm(Method? method)
    {
        return (AsyncLentLocations.AsyncBody(method) ?? StoredDefaults.Synchronous(method)) is { DeclaringType: StructType { IsRef: false } receiver, Modifiers.IsStatic: false } declaration
            && !RequiresLocation(declaration) && AsyncReceiverSignatures.WritesThroughRebind(declaration, receiver)
            && !ConstructionLowering.TracksCall(declaration);
    }

    public static bool HasInstanceForm(Method method, StructType owner)
    {
        return AsyncPromotion.Interner is { } interner && ConformanceAnalyzer.ReceiverChain(owner).Any(link =>
            ContextCalls.Answers(EmissionFlow.Graphs.Clones, link.Type, interner).Any(answer => ReferenceEquals(answer.Answer.Member, method)));
    }

    public static bool AcceptsStorage(Method? method)
    {
        return NeedsCell(method) || HasStorageForm(method);
    }

    public static bool RequiresLocation(Method method, MemberType? self = null)
    {
        var declaration = AsyncPromotion.Declaration(method);
        return (self ?? declaration.DeclaringType) is StructType receiver && !declaration.Modifiers.IsStatic && declaration.Body is not null
            && (AsyncReceiverSignatures.MayAliasReceiver(declaration) || AsyncReceiverSignatures.Writes(declaration, receiver));
    }

    public static bool LosesWrites(InvocationExpression call)
    {
        if(call.Method is not { Modifiers.IsStatic: false } method || AsyncPromotion.Declaration(method) is not { DeclaringType: AbstractType } declaration)
        {
            return false;
        }

        var receiver = Operands.ReceiverOf(call);
        var held = receiver is null ? BodyEmitter.BodyWriter : TypeNameEmitter.Closed(receiver.Type);
        var definition = held is null ? null : PurityJudge.DefinitionOf(OptionalUnion.InnerType(held) ?? held);
        return definition is StructType structure && AsyncReceiverSignatures.LosesWrites(declaration, structure)
            && (receiver is null || AsyncReceiverStorage.Location(receiver) is not null);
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

    public static void RefuseHeld(Method method, SyntaxNode node, DiagnosticBag diagnostics)
    {
        AsyncLentLocations.Refuse(method, node, "the default runs a member that holds the struct's location while it awaits; store the awaited value in a local first", diagnostics);
    }

    public static void RefuseDefault(Method method, SyntaxNode node, DiagnosticBag diagnostics)
    {
        AsyncLentLocations.Refuse(method, node, "the abstract default has no storage cell for the implementing struct", diagnostics);
    }
}