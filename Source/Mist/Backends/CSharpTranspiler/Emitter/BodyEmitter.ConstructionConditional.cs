using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static bool TryEmitConditionalConstructionRead(
        MemberAccessExpression access, IMistType type, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(access is { Member: PropertyResult propertyResult, BoundReceiverType: { } propertyOwner }
            && propertyResult.Property is { Modifiers.IsStatic: false, DeclaringType: StructType structureOwner } property
            && ConstructionLowering.TracksStructFields(structureOwner)
            && ConstructionLowering.UsesGetterResult(property))
        {
            EmitConditionalPropertyGetter(access, propertyResult, propertyOwner, type, writer, diagnostics, boxed: false);
            return true;
        }

        if(access is { Member: PropertyResult abstractResult, BoundReceiverType: { } abstractOwner }
            && ConstructionLowering.UsesBoxedAccessorReceiver(abstractResult.Property)
            && ConstructionLowering.UsesGetterResult(abstractResult.Property))
        {
            EmitConditionalPropertyGetter(access, abstractResult, abstractOwner, type, writer, diagnostics, boxed: true);
            return true;
        }

        if(access is not { Member: FieldResult result, BoundReceiverType: { } owner })
        {
            return false;
        }

        var field = result.Field;
        var fieldType = TypeSubstitution.ForMember(owner as ConstructedType, result, interner: null).Apply(field.Type, interner: null);
        var closed = TypeNameEmitter.Closed(fieldType);
        var instance = ConstructionLowering.TracksInstance(field, closed);
        var structure = TracksStructField(field, closed) && ConstructionLowering.Carries(TypeNameEmitter.Closed(owner));
        if(!instance && !structure)
        {
            return false;
        }

        var present = TemporaryName();
        var state = TemporaryName();
        writer.Append("(");
        if(structure)
        {
            EmitConstructionCoalesceTest(access.Receiver, present, state, writer, diagnostics);
        }
        else
        {
            EmitCoalesceTest(access.Receiver, present, writer, diagnostics);
        }

        var receiver = TaggedOptional.VoidArm(access.Receiver.Type) is null ? present : $"{present}.WithoutVoid()";
        var local = new LocalReferenceExpression(access.Node, new LocalVariable(present, owner));
        var read = new MemberAccessExpression(access.Node, local, access.MemberName, fieldType, member: result);
        var flag = structure
            ? $"{state}.Field({ConstructionLowering.FieldKey(field)})"
            : $"{receiver}.{ConstructionLowering.FieldName(field)}";
        using var bound = new BoundCallScope(new() { [local] = receiver });
        var runtime = ConstructionLowering.Runtime();
        var typeName = TypeNameEmitter.Emit(type);
        writer.Append($" ? {runtime}.Read<{typeName}>(");
        EmitEntering(read, type, writer, diagnostics);
        writer.Append($", {flag}) : ");
        EmitAbsentConstruction(access, type, writer, diagnostics);
        writer.Append(")");
        return true;
    }

    private static void EmitConditionalPropertyGetter(
        MemberAccessExpression access, PropertyResult result, IMistType owner, IMistType type,
        CSharpWriter writer, DiagnosticBag diagnostics, bool boxed)
    {
        var present = TemporaryName();
        var state = TemporaryName();
        var local = new LocalReferenceExpression(access.Node, new LocalVariable(present, owner));
        var propertyType = TypeSubstitution.ForMember(owner as ConstructedType, result, interner: null).Apply(result.Property.Type, interner: null);
        var read = new MemberAccessExpression(access.Node, local, access.MemberName, propertyType, member: result)
        {
            BoundReceiverType = owner,
        };

        writer.Append("(");
        if(boxed)
        {
            EmitCoalesceTest(access.Receiver, present, writer, diagnostics);
        }
        else
        {
            EmitConstructionCoalesceTest(access.Receiver, present, state, writer, diagnostics);
        }

        writer.Append(" ? ");
        var receiver = TaggedOptional.VoidArm(access.Receiver.Type) is null ? present : $"{present}.WithoutVoid()";
        using var bound = new BoundCallScope(new() { [local] = receiver });
        EmitNativeGetterResult(read, result.Property, type, writer, diagnostics, boxed ? BoxedReceiverState(receiver) : state);
        writer.Append(" : ");
        EmitAbsentConstruction(access, type, writer, diagnostics);
        writer.Append(")");
    }

    private static void EmitAbsentConstruction(
        MemberAccessExpression access, IMistType type, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(TaggedOptional.VoidArm(type) is not null && UnionMembers.Of(TypeNameEmitter.Closed(type))?.FirstOrDefault(OptionalUnion.IsVoid) is { } absent)
        {
            writer.Append($"{ConstructionLowering.Runtime()}.Read<{TypeNameEmitter.Emit(type)}>(");
            EmitEntering(new VoidLiteralExpression(access.Node, VoidReading.Singleton, absent), type, writer, diagnostics);
            writer.Append(", false)");
        }
        else
        {
            writer.Append("default");
        }
    }
}