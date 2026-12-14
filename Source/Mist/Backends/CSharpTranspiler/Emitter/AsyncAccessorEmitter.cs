using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class AsyncAccessorEmitter
{
    public static bool Refused(object member, MemberType? owner, MemberModifiers modifiers, SyntaxNode? node, bool fillsNativeSlot, DiagnosticBag diagnostics)
    {
        var reason = owner switch
        {
            { Assembly.IsLibrary: true } when modifiers.Accessibility is Accessibility.Public or Accessibility.Protected
                => "an externally callable library accessor",
            AbstractType => "an abstract accessor contract",
            StructType { IsRef: true } when !modifiers.IsStatic => "an accessor on a stack-bound struct receiver",
            StructType when !modifiers.IsStatic && HasAsyncExpressionBody(member) => "an expression-bodied accessor on a struct receiver",
            { } when fillsNativeSlot || AsyncPromotion.HasAccessorContract(member) => "an inherited or implemented accessor contract",
            _ when member is Property owned && AsyncPromotion.IsPromoted(owned.Setter) && OwnedTypes.IsOwnedValue(owned.Type, FlowGraphs.Shared.Clones)
                => "a setter that transfers an owned value",
            _ when member is Indexer item && AsyncPromotion.IsPromoted(item.Setter) && OwnedTypes.IsOwnedValue(item.Type, FlowGraphs.Shared.Clones)
                => "a setter that transfers an owned value",
            _ when modifiers.IsRef => "a ref-returning accessor",
            _ when member is Indexer indexer && (RefStructs.Is(indexer.Type) || indexer.ParametersList.Exists(parameter => parameter.Modifier.IsRef
                || RefStructs.Is(parameter.Type))) => "an indexer requiring stack-bound storage",
            _ when member is Property property && RefStructs.Is(property.Type) => "a stack-bound property value",
            _ => null,
        };
        if(reason is null || node is null)
        {
            return false;
        }

        AsyncMemberPosition.Refuse(node, reason, diagnostics);
        return true;
    }

    private static bool HasAsyncExpressionBody(object member)
    {
        var (getter, setter) = member is Property property ? (property.Getter, property.Setter) : (((Indexer)member).Getter, ((Indexer)member).Setter);
        return (getter?.ExpressionBody is not null && AsyncPromotion.IsPromoted(getter)) || (setter?.ExpressionBody is not null && AsyncPromotion.IsPromoted(setter));
    }

    public static void Emit(PropertyAccessor? accessor, object owner, string name, int offset, IMistType result, bool setter,
        MemberModifiers modifiers, IReadOnlyList<Parameter> index, CSharpWriter writer, DiagnosticBag diagnostics, StructType? self = null)
    {
        if(accessor is null || !AsyncPromotion.IsPromoted(accessor))
        {
            return;
        }

        var nameOf = AsyncAccessors.Name(name, setter, offset);
        var visibility = accessor.Accessibility == Accessibility.Private ? Accessibility.Private : modifiers.Accessibility;
        var receiver = AsyncAccessorReceiver.ForPromoted(owner, accessor, self);
        var prefix = MemberModifierEmitter.Emit(modifiers with { Accessibility = visibility, IsStatic = modifiers.IsStatic || receiver is not null }, false);
        var type = TypeNameEmitter.Emit(result);
        var parameters = ParameterEmitter.Emit(index, diagnostics, isIndexer: true);
        if(setter)
        {
            parameters += (parameters.Length == 0 ? "" : ", ") + $"{type} value";
        }

        if(receiver is not null)
        {
            parameters = receiver.Parameter() + (parameters.Length == 0 ? "" : ", " + parameters);
        }

        using var carried = receiver is null ? null : ReceiverSpelling.Enter(RespelledGroups.OpenOwner(receiver.Owner), qualifiesEveryMember: true, hasCell: receiver.HasCell);
        writer.WriteLine($"{prefix}async {TypeNames.Of("System.Threading.Tasks.Task")}<{type}> {nameOf}({parameters})");
        using(writer.Block())
        {
            if(setter)
            {
                writer.WriteLine("await __Write(value);");
                writer.WriteLine("return value;");
                writer.WriteLine($"async {TypeNames.Of("System.Threading.Tasks.Task")} __Write({type} value)");
            }

            using var localBody = setter ? writer.Block() : (CSharpWriter.BlockScope?)null;
            if(accessor.Body is { } body)
            {
                BodyEmitter.WithCleanupAwaits(true, () => BodyEmitter.EmitBlock(body, index.Select(parameter => parameter.Name).Concat(setter ? ["value"] : []), writer, diagnostics));
            }
            else if(accessor.ExpressionBody is { } expression)
            {
                using var lifetimes = LifetimeLowering.Enter(expression, owner);
                BodyEmitter.EmitOwnedSequenced(expression, setter ? null : "return ", setter ? null : result, writer, diagnostics);
            }
        }
    }

    public static bool EmitUse(Expression expression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var assignment = expression as AssignmentExpression;
        var target = assignment?.Target ?? expression;
        if(target is IndexExpression { Receiver: ThisExpression } inherited
            && AsyncAccessorReceiver.InheritedIndexerPosition(inherited, ReceiverSpelling.CarriedType ?? BodyEmitter.EnclosingType ?? FieldReceiver.HoldingType) is { } position)
        {
            AsyncMemberPosition.Refuse(target.Node, position, diagnostics);
            writer.Append("default!");
            return true;
        }

        var asynchronous = AsyncAccessors.IsUse(expression);
        if(!asynchronous && (assignment is null || !AsyncAccessors.IsUse(target)))
        {
            return false;
        }

        if(expression is CompoundAssignmentExpression || assignment is { IsCoalescing: true } || target is MemberAccessExpression { IsConditional: true }
            or IndexExpression { FromEnd: not null } or IndexExpression { Slice: not null })
        {
            AsyncMemberPosition.Refuse(expression.Node, "a conditional or read-modify-write accessor use", diagnostics);
            writer.Append("default!");
            return true;
        }

        var property = target switch
        {
            PropertyReferenceExpression reference => reference.Property,
            MemberAccessExpression { Member: PropertyResult found } => found.Property,
            _ => null,
        };
        var index = target as IndexExpression;
        if(property is null && index?.Indexer is null)
        {
            return false;
        }

        var carried = AsyncAccessorReceiver.At(target, AsyncAccessors.Called(expression));
        string receiver;
        if(carried is not null)
        {
            receiver = TypeNameEmitter.Emit(carried.ReceiverType(target)) + ".";
        }
        else if(asynchronous && property is { Modifiers.IsStatic: true, DeclaringType: { } declaring })
        {
            var owner = target is MemberAccessExpression { Receiver: TypeReferenceExpression named } ? named.ReferencedType : RespelledGroups.OpenOwner(declaring);
            receiver = TypeNameEmitter.Emit(owner) + ".";
        }
        else if(target is MemberAccessExpression access)
        {
            receiver = BodyEmitter.RenderAt(access.Receiver, BodyEmitter.PostfixPrecedence, diagnostics) + ".";
        }
        else if(index is not null)
        {
            receiver = BodyEmitter.RenderAt(index.Receiver, BodyEmitter.PostfixPrecedence, diagnostics);
            receiver += asynchronous ? "." : "";
        }
        else
        {
            receiver = ReceiverSpelling.Qualifier(property!.DeclaringType, property.Modifiers.IsStatic);
        }

        writer.Append(receiver);
        if(asynchronous)
        {
            var offset = (property?.DeclarationNode ?? index?.Indexer?.DeclarationNode)?.Span.Start ?? 0;
            writer.Append(AsyncAccessors.Name(property?.Name ?? "Item", assignment is not null, offset) + "(");
            if(carried is not null)
            {
                carried.EmitArgument(target, writer, diagnostics);
                if(index is not null || assignment is not null)
                {
                    writer.Append(", ");
                }
            }
        }
        else
        {
            writer.Append(property is null ? "[" : IdentifierSpelling.Of(property.Name));
        }

        if(index is not null)
        {
            BodyEmitter.EmitEntering(index.Index, index.ParameterType, writer, diagnostics);
            writer.Append(asynchronous ? (assignment is null ? "" : ", ") : "]");
        }

        if(assignment is not null)
        {
            writer.Append(asynchronous ? "" : " = ");
            BodyEmitter.EmitEntering(assignment.Value, target.Type, writer, diagnostics);
        }

        writer.Append(asynchronous ? ")" : "");
        return true;
    }
}