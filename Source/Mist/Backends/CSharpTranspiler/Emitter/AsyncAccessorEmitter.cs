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
using Mist.ProgramModel.Model.Statements;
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
        var visibility = AccessorAccess.Level(accessor, modifiers.Accessibility, self ?? (owner as Property)?.DeclaringType ?? (owner as Indexer)?.DeclaringType, owner);
        var receiver = AsyncAccessorReceiver.ForPromoted(owner, accessor, self);
        var prefix = MemberModifierEmitter.Emit(modifiers with { IsStatic = modifiers.IsStatic || receiver is not null }, false,
            access: MemberAccessibility.Spell(visibility, self ?? (owner as Property)?.DeclaringType ?? (owner as Indexer)?.DeclaringType, owner));
        var type = TypeNameEmitter.Emit(result);
        var task = TypeNames.Of("System.Threading.Tasks.Task");
        var parameters = string.Join(", ", Parameters(receiver, index, setter ? result : null, diagnostics));

        var trackedValue = setter ? ConstructionLowering.ConstructionSetter(owner)?.ValueParameter : null;
        var construction = trackedValue is not null || (!setter && ConstructionLowering.TracksGetter(owner))
            ? ConstructionLowering.CallParameter : null;
        if(construction is not null)
        {
            var runtime = ConstructionLowering.Runtime();
            var arguments = (receiver is null ? Enumerable.Empty<string>() : [ReceiverSpelling.Carrier])
                .Concat(index.Select(parameter => IdentifierSpelling.Of(parameter.Name)))
                .Concat(setter ? ["value"] : []);
            var argument = string.Concat(arguments.Select(name => $", {name}"));
            var key = setter ? ConstructionLowering.SetterKey(owner) : null;
            var begin = key is null ? $"{runtime}.Begin(out var {construction})" : $"{runtime}.EnterSetter({key}, out var {construction})";
            writer.WriteLine($"{prefix}{task}<{type}> {nameOf}({parameters})");
            writer.WriteLine($"    => {runtime}.Track({begin}, {nameOf}({construction}{argument}));");
            prefix = $"private {(modifiers.IsStatic || receiver is not null ? "static " : "")}";
            parameters = $"{runtime}.Call {construction}{(parameters.Length == 0 ? "" : $", {parameters}")}";
        }

        var declaring = modifiers.IsStatic ? null : (owner as Property)?.DeclaringType ?? (owner as Indexer)?.DeclaringType;
        using var naming = BodyEmitter.EnterAccessorBody(self ?? (declaring is StructType ? FieldReceiver.Emitting : null) ?? declaring as ConcreteType, declaring);
        using var carried = receiver is null ? null : ReceiverSpelling.Enter(RespelledGroups.OpenOwner(receiver.Owner), qualifiesEveryMember: true, hasCell: receiver.HasCell,
            isLent: receiver.HasCell && AsyncReceiverSignatures.TakesLoan(accessor));
        writer.WriteLine($"{prefix}async {task}<{type}> {nameOf}({parameters})");
        using(writer.Block())
        {
            var receiverState = trackedValue is not null && ConstructionLowering.TracksSetterReceiver(owner) ? "ǀaccessorReceiver" : null;
            if(receiverState is not null)
            {
                writer.WriteLine($"var {receiverState} = {construction}.Receiver;");
            }

            using var accessorConstruction = construction is null ? BodyEmitter.EnterConstructionCall(null)
                : BodyEmitter.EnterAccessorConstruction(construction, receiverState);
            if(setter)
            {
                writer.WriteLine("await __Write(value);");
                var resultValue = construction is null ? "value"
                    : $"{ConstructionLowering.Runtime()}.Return({construction}, (value, {construction}.HasArgument(0)))";
                writer.WriteLine($"return {resultValue};");
                writer.WriteLine($"async {task} __Write({type} value)");
            }

            using var localBody = setter ? writer.Block() : (CSharpWriter.BlockScope?)null;
            if(trackedValue is not null)
            {
                ConstructionLowering.DeclareLambdaParameter(trackedValue, construction!, 0, writer);
            }

            if(accessor.Body is { } body)
            {
                BodyEmitter.WithCleanupAwaits(true, body, () => BodyEmitter.EmitIndexReceipt(owner, body, writer, received =>
                    BodyEmitter.EmitAwaitingBlock(body, index.Select(parameter => parameter.Name).Concat(setter ? ["value"] : []), received, diagnostics)));
            }
            else if(accessor.ExpressionBody is { } expression)
            {
                ShiftedPackElements.Refuse(setter ? null : new ReturnStatement(expression, result), diagnostics);
                using var lifetimes = LifetimeLowering.Enter(expression, owner);
                using var stamps = BodyEmitter.RegisterStamps(expression, writer);
                BodyEmitter.EmitIndexReceipt(owner, expression, writer, received => BodyEmitter.EmitOwnedSequenced(
                    expression, setter ? null : "return ", setter ? null : result, received, diagnostics, constructionReturn: setter ? null : construction));
            }
        }
    }

    public static IEnumerable<string> Parameters(AsyncAccessorReceiver? receiver, IReadOnlyList<Parameter> index, IMistType? written, DiagnosticBag diagnostics)
    {
        return new[]
        {
            receiver?.Parameter(),
            ParameterEmitter.Emit(index, diagnostics, isIndexer: true),
            written is null ? null : $"{TypeNameEmitter.Emit(written)} value",
        }.OfType<string>().Where(part => part.Length > 0);
    }

    public static bool EmitUse(Expression expression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var assignment = expression as AssignmentExpression;
        var target = WrittenStatic.Of(assignment?.Target ?? expression);
        if(target is IndexExpression { Receiver: ThisExpression } inherited
            && AsyncAccessorReceiver.InheritedIndexerPosition(inherited, ReceiverSpelling.CarriedType ?? BodyEmitter.EnclosingType ?? FieldReceiver.HoldingType) is { } position)
        {
            AsyncMemberPosition.Refuse(target.Node, position, diagnostics);
            writer.Append("default!");
            return true;
        }

        var asynchronous = AsyncAccessors.IsUse(expression);
        if(BodyEmitter.IsFlagChange(expression))
        {
            return false;
        }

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

        var member = AsyncAccessors.Member(target);
        var trackedSetter = assignment is not null && ConstructionLowering.ConstructionSetter(member) is not null;
        if(trackedSetter && !asynchronous)
        {
            return false;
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

        if(!asynchronous && BodyEmitter.ReachedAssignment(assignment!, diagnostics) is { } written)
        {
            writer.Append(written);
            return true;
        }

        var carried = AsyncAccessorReceiver.At(target, AsyncAccessors.Called(expression));
        var reached = asynchronous
            ? UnsafeReach.Suspending(target, AsyncAccessors.Called(expression)!, operand => BodyEmitter.RenderAt(operand, BodyEmitter.PostfixPrecedence, diagnostics))
            : null;
        if(reached is null && UnknownAccessorRelays.Of(target, asynchronous ? AsyncAccessors.Called(expression) : null) is { } relay)
        {
            BodyEmitter.EmitRelayedTarget(target, relay, writer, diagnostics);
            if(assignment is not null)
            {
                writer.Append(!asynchronous ? ").Value = " : index is null ? "" : ", ");
                BodyEmitter.EmitEntering(assignment.Value, target.Type, writer, diagnostics);
            }

            writer.Append(asynchronous ? ")" : "");
            return true;
        }

        string receiver;
        if(reached is not null)
        {
            receiver = reached + (carried is not null || index is not null || assignment is not null ? ", " : "");
        }
        else if(carried is not null)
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
            receiver = ReceiverSpelling.Qualifier(property!.DeclaringType, property.Modifiers.IsStatic, property.Name);
        }

        writer.Append(receiver);
        if(asynchronous)
        {
            writer.Append(reached is null ? AsyncAccessors.Name(member!, AsyncAccessors.Called(expression)!) + "(" : "");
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
            BodyEmitter.EmitIndexEntry(index, index.ParameterType, writer, diagnostics);
            writer.Append(asynchronous ? (assignment is null ? "" : ", ") : "]");
        }

        if(assignment is not null)
        {
            writer.Append(asynchronous ? "" : " = ");
            if(trackedSetter)
            {
                BodyEmitter.EmitPromotedSetterArgument(assignment, target, member!, writer, diagnostics);
            }
            else
            {
                BodyEmitter.EmitEntering(assignment.Value, target.Type, writer, diagnostics);
            }
        }

        writer.Append(asynchronous ? ")" : "");
        return true;
    }
}