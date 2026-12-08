using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed record AsyncAccessorReceiver(StructType Owner, bool HasCell)
{
    public static AsyncAccessorReceiver? For(object? member, PropertyAccessor? accessor, StructType? self = null)
    {
        if(accessor is null || !AsyncPromotion.IsPromoted(accessor))
        {
            return null;
        }

        var (owner, modifiers) = member switch
        {
            Property property => (property.DeclaringType, property.Modifiers),
            Indexer indexer => (indexer.DeclaringType, indexer.Modifiers),
            _ => (null, default),
        };
        if(owner is not StructType type || modifiers.IsStatic)
        {
            return null;
        }

        type = self ?? type;
        var body = accessor.Body ?? (object?)accessor.ExpressionBody;
        return new(type, AsyncStructReceiver.RequiresLocation(type, accessor.OwnModifiers ?? modifiers, body, mayAlias: false));
    }

    public static AsyncAccessorReceiver? At(Expression target, PropertyAccessor? accessor)
    {
        var receiver = ExplicitReceiver(target);
        var type = receiver is null or ThisExpression ? ReceiverSpelling.CarriedType ?? BodyEmitter.EnclosingType ?? receiver?.Type : receiver.Type;
        return For(AsyncAccessors.Member(target), accessor, type is null ? null : PurityJudge.DefinitionOf(type) as StructType);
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
        var type = TypeNameEmitter.Emit(RespelledGroups.OpenOwner(Owner));
        return $"{(HasCell ? AsyncLentLocations.CellType(type) : type)} {ReceiverSpelling.Carrier}";
    }

    public void EmitArgument(Expression target, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var type = ReceiverType(target);
        var receiver = ExplicitReceiver(target) ?? new ThisExpression(target.Node, type);
        if(!HasCell)
        {
            BodyEmitter.EmitExpression(receiver, writer, diagnostics);
        }
        else if(BodyEmitter.EmitAsyncReceiverCell(receiver, type, writer, diagnostics) is { } reason)
        {
            diagnostics.ReportAtNodeTyped(BackendDiagnostics.AsyncLenderUnavailable, target.Node, null,
                new NameValue(AsyncAccessors.Member(target) is Property property ? property.Name : "this[]"), new EnumValue(reason));
            writer.Append("default!");
        }
    }
}