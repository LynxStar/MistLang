using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed record AsyncAccessorReceiver(StructType Owner, bool HasCell)
{
    public static AsyncAccessorReceiver? For(object? member, PropertyAccessor? accessor)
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

        var body = accessor.Body ?? (object?)accessor.ExpressionBody;
        return new(type, AsyncStructReceiver.RequiresLocation(type, accessor.OwnModifiers ?? modifiers, body, mayAlias: false));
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
        var receiver = ExplicitReceiver(target) ?? new ThisExpression(target.Node, RespelledGroups.OpenOwner(Owner));
        if(!HasCell)
        {
            BodyEmitter.EmitExpression(receiver, writer, diagnostics);
        }
        else if(BodyEmitter.EmitAsyncReceiverCell(receiver, receiver.Type, writer, diagnostics) is { } reason)
        {
            diagnostics.ReportAtNodeTyped(BackendDiagnostics.AsyncLenderUnavailable, target.Node, null,
                new NameValue(AsyncAccessors.Member(target) is Property property ? property.Name : "this[]"), new EnumValue(reason));
            writer.Append("default!");
        }
    }
}