using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The defaults a struct answers by running the body on its own storage, passed by reference to a method generic in the
/// receiver. C# runs a default the struct leaves to the interface on a boxed copy, which loses the body's writes. Written
/// as a struct member instead, the body's calls would bind to the struct's overloads and names rather than the
/// abstract's. A body that hands out or captures its receiver stays with the interface, because there every use shares
/// the one box; so does a body that calls such a default. A body that never reaches its
/// receiver stays too, having no write to lose.
/// </summary>
internal static class SelfRunDefaults
{
    public static readonly TypeParameter Self = new("ǀSelf", 0, new Scope(null), null);

    public static List<RestatedDefault> Among(StructType type, List<RestatedDefault> kept)
    {
        if(kept.Count == 0 || type.IsReadonly || type.IsRef)
        {
            return [];
        }

        var running = kept.FindAll(entry => !entry.NeedsAsyncStorage && InheritedAbstracts.Holds(type, entry.Closing) && Reaches(entry) && Runs(entry.Method)
            && !BodyEmitter.NeedsClosedConstruction(entry.Method, DefaultMemberDuplication.Closing(type, entry)));
        while(running.RemoveAll(entry => DefaultMemberDuplication.CalledOnThis(type, entry, kept).Exists(called => Reaches(called) && !running.Contains(called))) > 0)
        {
        }

        return running;
    }

    public static bool Runs(Method method)
    {
        return method is { Body: { } body, Modifiers: { IsStatic: false, IsAsync: false, IsRef: false, Accessibility: Accessibility.Public }, EnclosingConditions.Count: 0, DeclaringType: AbstractType { DeclaringType: null } owner }
            && !AbstractDispatch.Dispatched(method) && !AsyncPromotion.IsPromoted(method) && !ConstructionLowering.TracksAbstractDispatch(method)
            && !UnionSpecialization.Specializes(method) && !UnionSpecialization.Specializes(owner)
            && !method.TypeParametersList.Exists(parameter => parameter.IsPack) && !owner.TypeParametersList.Exists(parameter => parameter.IsPack)
            && ClosingWitnesses.Stored(owner).Count == 0 && OwnedReceivers.Of(EmissionFlow.Graphs, method) is null
            && KeepsReceiver(body, parent: null);
    }

    private static bool Reaches(RestatedDefault entry)
    {
        return ThisReach.Reaches(entry.Method.Body!);
    }

    private static bool KeepsReceiver(object node, object? parent)
    {
        return node switch
        {
            ThisExpression => parent is MemberAccessExpression { IsConditional: false } or IndexExpression,
            BackingFieldReferenceExpression => false,
            LambdaExpression or LocalFunctionStatement or AsyncBlockExpression or AsyncExpression => !ThisReach.Reaches(node),
            FunctionReferenceExpression { Method: { Modifiers.IsStatic: false } method, Receiver: var receiver } when QualifiedCall.OnSelf(receiver) => method is { DeclaringType: null, DeclaringBlock: null },
            InvocationExpression { Method: { Modifiers.IsStatic: false } method } call when QualifiedCall.OnSelf(Operands.ReceiverOf(call)) => method is { DeclaringType: null, DeclaringBlock: null }
                || (call.DefaultClosing is null && IsSlot(method.DeclaringType, method.Modifiers) && !AbstractDispatch.Dispatched(method)),
            MemberAccessExpression { Receiver: ThisExpression, Member: PropertyResult { Property: var property } } => IsSlot(property.DeclaringType, property.Modifiers) && !ClosingProperties.IsKeyed(property),
            PropertyReferenceExpression { Property: { Modifiers.IsStatic: false } property } => IsSlot(property.DeclaringType, property.Modifiers) && !ClosingProperties.IsKeyed(property),
            IndexExpression { Receiver: ThisExpression, Indexer: var indexer } => indexer is not null && IsSlot(indexer.DeclaringType, indexer.Modifiers),
            _ => true,
        } && BodyWalker.ChildrenOf(node).All(child => KeepsReceiver(child, node));
    }

    private static bool IsSlot(MemberType? declaring, MemberModifiers modifiers)
    {
        return declaring is AbstractType { Assembly.HasMistSource: true } && modifiers.Accessibility == Accessibility.Public;
    }
}