using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed record AsyncAccessorReceiver(StructType Owner, PropertyAccessor Accessor, bool HasCell, bool MayCopy)
{
    public static AsyncAccessorReceiver? ForPromoted(object? member, PropertyAccessor accessor, StructType? self = null)
    {
        // Evaluating an index or assigned value can change the receiver before the accessor starts.
        var (owner, modifiers, hasArguments) = member switch
        {
            Property property => (property.DeclaringType, property.Modifiers, ReferenceEquals(property.Setter, accessor)),
            Indexer indexer => (indexer.DeclaringType, indexer.Modifiers, true),
            _ => (null, default, false),
        };
        if(owner is not StructType type || modifiers.IsStatic)
        {
            return null;
        }

        type = self ?? type;
        var hasBody = accessor.Body is not null || accessor.ExpressionBody is not null;
        var isInstance = hasBody && !(accessor.OwnModifiers ?? modifiers).IsStatic;
        var needsCell = isInstance && (hasArguments || AsyncReceiverSignatures.Writes(accessor, type));
        var mayCopy = isInstance && !needsCell && AsyncReceiverSignatures.WritesThroughRebind(accessor, type);
        return new(type, accessor, needsCell || mayCopy, mayCopy);
    }

    public static AsyncAccessorReceiver? At(Expression target, PropertyAccessor? accessor)
    {
        if(accessor is null || !AsyncPromotion.IsPromoted(accessor))
        {
            return null;
        }

        var receiver = ExplicitReceiver(target);
        var type = receiver is null or ThisExpression ? ReceiverSpelling.CarriedType ?? BodyEmitter.EnclosingType ?? receiver?.Type : receiver.Type;
        return ForPromoted(AsyncAccessors.Member(target), accessor, type is null ? null : PurityJudge.DefinitionOf(type) as StructType);
    }

    public static string? InheritedIndexerPosition(IndexExpression index, IMistType? self = null)
    {
        return index.Indexer?.DeclaringType is StructType owner && AsyncAccessors.UsesStorage(index)
            ? InheritedIndexerPosition(owner, self ?? index.Receiver.Type)
            : null;
    }

    internal static string? InheritedIndexerPosition(StructType owner, IMistType receiverType)
    {
        return PurityJudge.DefinitionOf(receiverType) is StructType receiver && !ReferenceEquals(owner, receiver)
            ? $"an indexer with a suspending accessor inherited from struct '{owner.Name}' on '{receiver.Name}'"
            : null;
    }

    public IMistType ReceiverType(Expression target)
    {
        var receiver = ExplicitReceiver(target);
        return receiver is null or ThisExpression ? ReceiverSpelling.CarriedType ?? RespelledGroups.OpenOwner(Owner) : receiver.Type;
    }

    public static Expression? ExplicitReceiver(Expression target)
    {
        return target switch
        {
            MemberAccessExpression access => access.Receiver,
            IndexExpression index => index.Receiver,
            _ => null,
        };
    }

    public string Parameter()
    {
        var type = RespelledGroups.OpenOwner(Owner);
        return $"{(HasCell ? BodyEmitter.AsyncReceiverLoanType(type, Accessor) : TypeNameEmitter.Emit(type))} {ReceiverSpelling.Carrier}";
    }

    public void EmitArgument(Expression target, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var type = ReceiverType(target);
        var receiver = ExplicitReceiver(target) ?? new ThisExpression(target.Node, type);
        if(!HasCell)
        {
            BodyEmitter.EmitExpression(receiver, writer, diagnostics);
        }
        else if(MayCopy && !BodyEmitter.SuppliesAsyncReceiver(receiver, type, Accessor))
        {
            writer.Append($"new {AsyncLentLocations.CellType(TypeNameEmitter.Emit(type))}(");
            BodyEmitter.EmitExpression(receiver, writer, diagnostics);
            writer.Append(")");
        }
        else if(BodyEmitter.EmitAsyncReceiverCell(receiver, type, Accessor, writer, diagnostics) is { } reason)
        {
            diagnostics.ReportAtNodeTyped(BackendDiagnostics.AsyncLenderUnavailable, target.Node, null,
                new NameValue(AsyncAccessors.Member(target) is Property property ? property.Name : "this[]"), new EnumValue(reason));
            writer.Append("default!");
        }
    }
}