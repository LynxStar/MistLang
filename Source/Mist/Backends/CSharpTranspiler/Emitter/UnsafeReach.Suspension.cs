using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed partial class UnsafeReach
{
    /// <summary>
    /// Whether an expression would await while it holds the reference an accessor returns, or inside a lambda that an
    /// accessor's helper runs. C# allows neither, so such an expression completes its tasks by blocking, as a synchronous
    /// lambda does.
    /// </summary>
    public static bool SuspendsWithinAccess(Expression expression)
    {
        return current is { } reach && expression switch
        {
            AssignmentExpression assignment => (reach.IsLocated(assignment.Target) || (assignment.IsCoalescing && reach.IsUnreached(assignment.Target))
                || (assignment.Target is MemberAccessExpression { Member: PropertyResult { Property.DeclaringType: StructType } } stored && reach.IsLocated(stored.Receiver)))
                && BodyEmitter.ContainsAwait(assignment.Value) && !reach.StoresLater(assignment),
            CompoundAssignmentExpression compound => (reach.IsLocated(compound.Target) || reach.IsUnreached(compound.Target)) && BodyEmitter.ContainsAwait(compound.Value)
                && !reach.StoresLater(compound),
            InvocationExpression { Method: { } method } call => (reach.HoldsReceiver(call, method) || call.Arguments.Where((_, index) =>
                    index < method.ParametersList.Count && method.ParametersList[index].Modifier.IsRef).Any(reach.IsLocated))
                && call.Arguments.Any(BodyEmitter.ContainsAwait),
            _ => false,
        };
    }

    private bool HoldsReceiver(InvocationExpression call, Method method)
    {
        return call.Receiver is MemberAccessExpression access
            && ((TypeNameEmitter.IsValueKind(access.Receiver.Type) && IsLocated(access.Receiver))
                || (access.IsConditional && OptionalUnion.IsVoid(method.ReturnType)
                    && !Reaches(method.Modifiers.Accessibility, method.Modifiers.IsStatic, method.DeclaringType, access.Receiver.Type)));
    }

    private bool IsLocated(Expression target)
    {
        return target switch
        {
            FieldReferenceExpression => IsUnreached(target),
            PropertyReferenceExpression { Property: var property } => IsAuto(property) && IsUnreached(target),
            MemberAccessExpression { IsConditional: false, Member: PropertyResult { Property: var property } } => IsAuto(property) && IsUnreached(target),
            MemberAccessExpression { IsConditional: false, Member: FieldResult { Field: var field }, Receiver: var holder } => IsUnreached(target)
                || (!field.Modifiers.IsStatic && TypeNameEmitter.IsValueKind(holder.Type) && IsLocated(holder)),
            _ => false,
        };
    }

    private bool IsUnreached(Expression target)
    {
        return target switch
        {
            FieldReferenceExpression { Field: var field } => !Reaches(field.Modifiers.Accessibility, field.Modifiers.IsStatic, field.DeclaringType, receiver),
            PropertyReferenceExpression { Property: var property } => !Reaches(Narrowest(property), property.Modifiers.IsStatic, property.DeclaringType, receiver),
            MemberAccessExpression { Member: FieldResult { Field: var field }, Receiver.Type: var holder } =>
                !Reaches(field.Modifiers.Accessibility, field.Modifiers.IsStatic, field.DeclaringType, holder),
            MemberAccessExpression { Member: PropertyResult { Property: var property }, Receiver.Type: var holder } =>
                !Reaches(Narrowest(property), property.Modifiers.IsStatic, property.DeclaringType, holder),
            IndexExpression { Indexer: { } indexer, Receiver.Type: var holder } => !Reaches(Narrowest(indexer), false, indexer.DeclaringType, holder),
            _ => false,
        };
    }
}