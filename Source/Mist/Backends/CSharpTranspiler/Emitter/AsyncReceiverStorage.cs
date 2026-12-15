using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class AsyncReceiverStorage
{
    public static Expression? Location(Expression receiver)
    {
        if(ForwardedLocation(receiver) is { } forwarded)
        {
            return Location(forwarded);
        }

        if(InlineOwner(receiver) is { } owner)
        {
            return Location(owner) is null ? null : receiver;
        }

        var location = receiver switch
        {
            MemberAccessExpression { IsConditional: true } => false,
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsRef: true } } => true,
            IndexExpression index => ReturnsElementLocation(index),
            _ when AsyncAccessors.Member(receiver) is Property property => property.Modifiers.IsRef,
            InvocationExpression invocation => invocation.Signature?.Modifiers.IsRef == true,
            _ when AsyncOperators.Called(receiver) is { } operation => receiver is not CompoundAssignmentExpression && operation.Modifiers.IsRef,
            ImplicitConversionExpression => false,
            _ => StorageLocations.NotALocation(receiver) is null,
        };
        return location ? receiver : null;
    }

    private static Expression? ForwardedLocation(Expression receiver)
    {
        return receiver switch
        {
            AsExpression { Kind: AsConversionKind.Identity } identity => identity.Operand,
            ImplicitConversionExpression { Operator: null } conversion when BodyEmitter.SameLocationType(conversion.Type, conversion.Operand.Type) => conversion.Operand,
            ResultIdentityExpression identity => identity.Operand,
            CloneExpression clone when CloneDemand.IsSkipped(clone) => clone.Source,
            _ => null,
        };
    }

    private static Expression? InlineOwner(Expression receiver)
    {
        return receiver is MemberAccessExpression { IsConditional: false, Member: FieldResult { Field.Modifiers: { IsStatic: false, IsRef: false } }, Receiver: var owner }
            && TypeNameEmitter.IsValueKind(OwnedTypes.Unwrapped(TypeNameEmitter.Closed(owner.Type))) ? owner : null;
    }

    private static bool ReturnsElementLocation(IndexExpression index)
    {
        return index.Indexer?.Modifiers.IsRef ?? index.FromEnd?.Indexer.Modifiers.IsRef
            ?? index.Slice?.Method?.Modifiers.IsRef ?? index.Slice?.Indexer?.Modifiers.IsRef ?? !Indexability.IsRange(index.Index.Type);
    }

    public static string? CopyRefusal(Expression receiver)
    {
        if(RefStructs.Is(TypeNameEmitter.Closed(receiver.Type)))
        {
            return "the receiver is restricted to the stack";
        }

        for(var part = receiver; part is not null; part = InlineOwner(part) ?? ForwardedLocation(part))
        {
            if(OwnershipRefusal(part) is { } reason)
            {
                return reason;
            }
        }

        return null;
    }

    private static string? OwnershipRefusal(Expression source)
    {
        if(LifetimeLowering.LentAt(source) is not null || (DropInsertion.DropsAtScopeExit(source.Type) && DropInsertion.ExitAction(source.Type) is not null))
        {
            return "a value held for a loan or cleanup cannot be copied into a private cell";
        }

        return source switch
        {
            SwitchExpression selection => selection.Arms.Select(arm => OwnershipRefusal(arm.Result)).FirstOrDefault(reason => reason is not null),
            CoalesceExpression choice => OwnershipRefusal(choice.Left) ?? OwnershipRefusal(choice.Right),
            AssignmentExpression assignment => StoredValueRefusal(assignment.Target),
            CompoundAssignmentExpression compound => StoredValueRefusal(compound.Target),
            _ when BodyEmitter.SameValueConversion(source) is { } inner => OwnershipRefusal(inner),
            _ when OwnedTypes.IsOwnedValue(source.Type, FlowGraphs.Shared.Clones) && (InlineOwner(source) is not null || Location(source) is not null) => "the source owns the value a private cell would copy",
            _ => null,
        };
    }

    private static string? StoredValueRefusal(Expression target)
    {
        return OwnedTypes.IsOwnedValue(target.Type, FlowGraphs.Shared.Clones) ? "the assignment stores the value a private cell would copy" : OwnershipRefusal(target);
    }
}