using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class StructFieldInitializers
{
    public static bool Deferred(ConcreteType? type)
    {
        if(type is StructType && type.PackedRegions.Count > 0 && DefaultSynthesis.FlattenedAssignments(type).Any(assignment => assignment.Storage.Initializer is not null))
        {
            return true;
        }

        return type is StructType && ConstructionLowering.TracksStructFields(type)
            && type.ConstructorsList.Exists(constructor => !constructor.Modifiers.IsStatic)
            && type.ConstructorsList.All(constructor => constructor.Modifiers.IsStatic || ConstructionLowering.TracksConstructor(constructor))
            && DefaultSynthesis.FlattenedAssignments(type).Any(assignment =>
                assignment.Storage.Initializer is not null && StateKey(assignment.Storage) is not null);
    }

    public static void Emit(ConcreteType type, string? state, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(!Deferred(type))
        {
            return;
        }

        // Keep the declaration initializer order, including storage without an associated construction state.
        using var within = BodyEmitter.Within(type);
        var assignments = DefaultSynthesis.FlattenedAssignments(type);
        foreach(var assignment in assignments.OrderBy(assignment => assignment.Storage.Property is not null))
        {
            using var through = TypeEmitter.Substituting(assignment.Path);
            var slot = assignment.Storage;
            if(slot.Initializer is not { } initializer || DefaultWitnesses.Deferred(initializer, DefaultWitnesses.Declaring(slot))
                || StatementHost.RefuseSuspendingInitializer(initializer, diagnostics))
            {
                continue;
            }

            ShiftedPackElements.RefuseInitializer(initializer, slot.Type, diagnostics);
            var flag = state is not null && StateKey(slot) is { } key
                ? $"{ConstructionLowering.Runtime()}.State.Field(ref {state}, {key})"
                : null;
            using var reached = UnsafeReach.Within(DefaultWitnesses.Declaring(slot), initializer);
            using var stamps = BodyEmitter.RegisterStamps(initializer, writer);
            StatementHost.EmitInPlace(initializer, writer, diagnostics, () => BodyEmitter.EmitSequenced(
                initializer, $"this.{BackingStorage.Slot(slot)} = ", writer, diagnostics, slot: slot.Type, construction: flag));
        }
    }

    public static string? StateKey(InstanceStorage slot)
    {
        return slot switch
        {
            { Field: { } field } when BodyEmitter.ReturnsConstruction(slot.Type) => ConstructionLowering.FieldKey(field),
            { Property: { } property } when ConstructionLowering.TracksStructProperty(property) => ConstructionLowering.PropertyKey(property),
            _ => null,
        };
    }
}