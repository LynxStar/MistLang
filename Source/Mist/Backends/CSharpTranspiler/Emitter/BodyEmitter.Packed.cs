using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    internal static string? PackedPredicate(IMistType type, string value)
    {
        return type switch
        {
            TypeAlias { AliasedType: { } source } => PackedPredicate(source, value),
            RefinedType refined => Join(PackedPredicate(refined.BaseType, value), refined.Predicate is { } predicate
                ? RenderPatternCondition(predicate, value, EmissionDiagnostics.Ambient ?? new DiagnosticBag()) : null),
            _ => null,
        };
    }

    private static string? Join(string? first, string? second)
    {
        return first is null ? second : second is null ? first : $"({first} && {second})";
    }

    private static string PackedCast(CastExpression cast, DiagnosticBag diagnostics)
    {
        var from = TypeNameEmitter.Closed(cast.Operand.Type);
        var to = TypeNameEmitter.Closed(cast.TargetType);
        var value = Render(cast.Operand, diagnostics);
        if(PackedStorage.IsPacked(from))
        {
            return $"unchecked(({TypeNameEmitter.Emit(to)})({value}).ǀPackedNumber())";
        }

        var width = PackedCasts.Width(from);
        var mask = width == 64 ? "0xFFFFFFFFFFFFFFFFUL" : $"0x{(1UL << width) - 1:X}UL";
        return $"{TypeNameEmitter.Emit(to)}.ǀPackedFrom(unchecked((ulong)({value})) & {mask})";
    }

    internal static string? NotALocation(Expression expression)
    {
        return StorageLocations.NotALocation(expression, ImplicitReceiver);
    }

    private static string? PackedWrite(Expression target, Expression? value, CompoundAssignmentExpression? compound, DiagnosticBag diagnostics)
    {
        if(PackedPath(target) is not { } packed)
        {
            return null;
        }

        if(compound is null)
        {
            var written = new CSharpWriter();
            EmitEntering(value!, target.Type, written, diagnostics);
            return StorePacked(packed, target, written.ToString(), diagnostics);
        }

        if(UpdatesPackedNatively(compound, packed))
        {
            return OperatorUpdate(compound, PackedAccessor(packed, diagnostics), diagnostics);
        }

        var parts = !blockingAwaits && ContainsAwait(compound) ? PartsAcrossAwait(packed.Root) : BoundParts(packed.Root);
        return WithBoundParts(packed.Root, [.. parts.Where(part => UnitHoisting.Substitution(part) is null)], diagnostics,
            () => PackedUpdate(compound, packed, diagnostics));
    }

    private static string PackedUpdate(CompoundAssignmentExpression compound, PackedTarget packed, DiagnosticBag diagnostics)
    {
        var read = UnitHoisting.CompoundRead(compound.Target) ?? (packed.Direct ? PackedAccessor(packed, diagnostics)
            : $"{PackedEmitter.Access}.Get<{PackedPlace(packed)}, {TypeNameEmitter.Emit(compound.Target.Type)}>(ref {PackedLocation(packed, diagnostics)}, {PackedSlot(packed)})");
        var old = TemporaryName();

        // The update runs in the enclosing body because a C# lambda can neither await nor capture `this` or a reference.
        var updated = CarriedOperator.Applies(compound) ? $"{old} = {Operation(compound, old, diagnostics)}"
            : OperatorUpdate(compound, old, diagnostics, updatedLocation: true);
        var stored = StorePacked(packed, compound.Target, updated, diagnostics);
        if(compound.IncrementForm != IncrementForm.Postfix)
        {
            return $"({read} switch {{ var {old} => {stored} }})";
        }

        var prior = TemporaryName();
        return $"({read} switch {{ var {prior} => ({prior} switch {{ var {old} => {stored} }}, {prior}).Item2 }})";
    }

    private static string StorePacked(PackedTarget packed, Expression target, string value, DiagnosticBag diagnostics)
    {
        return packed.Direct ? $"{PackedAccessor(packed, diagnostics)} = {value}"
            : $"{PackedEmitter.Access}.Set<{PackedPlace(packed)}, {TypeNameEmitter.Emit(target.Type)}>(ref {PackedLocation(packed, diagnostics)}, {PackedSlot(packed)}, {value})";
    }

    private static bool UpdatesPackedNatively(CompoundAssignmentExpression compound, PackedTarget packed)
    {
        return packed.Direct && !CarriedOperator.Applies(compound) && EnteringTarget(compound) is null && UnitHoisting.CompoundRead(compound.Target) is null;
    }

    private static string PackedAccessor(PackedTarget packed, DiagnosticBag diagnostics)
    {
        if(packed.Path.Count == 1)
        {
            return Render(packed.Root, diagnostics);
        }

        return $"({PackedReceiver(packed, diagnostics)}).{PackedEmitter.PathName([PackedRootName(packed), .. packed.Path.Skip(1)])}";
    }

    private static string PackedReceiver(PackedTarget packed, DiagnosticBag diagnostics)
    {
        return packed.Root is MemberAccessExpression access ? Render(access.Receiver, diagnostics) : ReceiverSpelling.This;
    }

    private static string PackedRootName(PackedTarget packed)
    {
        return packed.Root is BackingFieldReferenceExpression backing ? backing.Property.Name : packed.Path[0];
    }

    private static IMistType PackedOwner(PackedTarget packed)
    {
        if(packed.Root is MemberAccessExpression { Receiver: not ThisExpression } access)
        {
            return TypeNameEmitter.Closed(access.Receiver.Type);
        }

        var owner = ImplicitReceiver ?? PackedStorage.Owner(PackedComponents.Member(packed.Root)!)!;
        return owner is MemberType declared ? UnionSpecialization.Place(declared) : owner;
    }

    private static bool PassesRegion(PackedTarget packed)
    {
        var owner = PackedStorage.Unwrap(PackedOwner(packed));
        return ((owner as ConstructedType)?.Definition ?? owner) is StructType { IsRef: true };
    }

    private static string PackedPlace(PackedTarget packed)
    {
        return PassesRegion(packed) ? "byte" : TypeNameEmitter.Emit(PackedOwner(packed));
    }

    private static string PackedLocation(PackedTarget packed, DiagnosticBag diagnostics)
    {
        var receiver = PackedReceiver(packed, diagnostics);
        return PassesRegion(packed) ? $"({receiver}).{PackedEmitter.RegionName(PackedRootName(packed))}" : receiver;
    }

    private static string PackedSlot(PackedTarget packed)
    {
        var suffix = PackedEmitter.Flattens(TypeNameEmitter.Closed(packed.Type)) ? "" : $"Of<{TypeNameEmitter.Emit(packed.Type)}>()";
        return $"{TypeNameEmitter.Emit(PackedOwner(packed))}.{PackedEmitter.AccessSlotName([PackedRootName(packed), .. packed.Path.Skip(1)])}{suffix}";
    }

    private static PackedTarget? PackedPath(Expression target)
    {
        if(PackedComponents.Written(target, ImplicitReceiver) is not { } root)
        {
            return null;
        }

        var path = new List<string>();
        var at = target;
        while(true)
        {
            if(PackedComponents.Member(at) is not { } member)
            {
                return null;
            }

            if(member is ProgramModel.Model.Members.Field { StorageSource: { } aggregate, StorageElementIndex: { } element })
            {
                path.Insert(0, TupleType.PositionalName(element + 1));
                member = aggregate;
            }
            else if(member is ProgramModel.Model.Members.Property { StorageSource: { } spread, StorageElementIndex: { } position })
            {
                path.Insert(0, TupleType.PositionalName(position + 1));
                member = spread;
            }

            path.Insert(0, at switch
            {
                BackingFieldReferenceExpression backing => BackingStorage.Slot(backing.Property),
                MemberAccessExpression { Receiver.Type: TupleType tuple } positionAccess when tuple.ElementTypes.Any(type => type is SpreadType)
                    => TupleMemberNames.For(positionAccess),
                _ => member switch
                {
                    ProgramModel.Model.Members.Field field => field.Name,
                    ProgramModel.Model.Members.Property property => property.Name,
                    _ => "",
                },
            });

            if(ReferenceEquals(at, root))
            {
                break;
            }

            if(at is not MemberAccessExpression access)
            {
                return null;
            }

            at = access.Receiver;
        }

        var shape = PackedShape.Of(TypeNameEmitter.Closed(root.Type));
        var measured = PackedComponents.Member(root) is ProgramModel.Model.Members.Field { StorageSource: not null } or ProgramModel.Model.Members.Property { StorageSource: not null } ? 2 : 1;
        var direct = measured == 1 || PackedEmitter.Flattens(shape.Type);
        for(var index = measured; index < path.Count; index++)
        {
            if(PackedStorage.Unwrap(shape.Type) is NamedTupleType named && named.ElementNames.ToList().IndexOf(path[index]) is var position && position >= 0)
            {
                path[index] = TupleType.PositionalName(position + 1);
            }

            if(shape.Parts?.FirstOrDefault(part => part.Name == path[index]) is not { } child)
            {
                if(MissingPackElements.Of(target).Any())
                {
                    return null;
                }

                throw new InvalidOperationException($"Packed storage path '{string.Join(".", path)}' has no part '{path[index]}' in '{shape.Type.FullyQualifiedName}'.");
            }

            shape = child.Shape;
            direct = PackedEmitter.Flattens(shape.Type);
        }

        return new PackedTarget(root, path, direct, target.Type);
    }

    private sealed record PackedTarget(Expression Root, IReadOnlyList<string> Path, bool Direct, IMistType Type);
}