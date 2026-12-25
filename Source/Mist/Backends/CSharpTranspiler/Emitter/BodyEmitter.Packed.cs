using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    internal static string? PackedPredicate(ProgramModel.Contracts.Types.IMistType type, string value)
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
            : $"{PackedEmitter.Runtime}.Get<{PackedOwner(packed)}, {TypeNameEmitter.Emit(compound.Target.Type)}>(ref {PackedReceiver(packed, diagnostics)}, {PackedNames(packed)})");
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
            : $"{PackedEmitter.Runtime}.Set<{PackedOwner(packed)}, {TypeNameEmitter.Emit(target.Type)}>(ref {PackedReceiver(packed, diagnostics)}, {PackedNames(packed)}, {value})";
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

        var path = packed.Root is BackingFieldReferenceExpression backing ? packed.Path.Select((name, index) => index == 0 ? backing.Property.Name : name) : packed.Path;
        return $"({PackedReceiver(packed, diagnostics)}).{PackedEmitter.PathName(path)}";
    }

    private static string PackedReceiver(PackedTarget packed, DiagnosticBag diagnostics)
    {
        return packed.Root is MemberAccessExpression access ? Render(access.Receiver, diagnostics) : ReceiverSpelling.This;
    }

    private static string PackedOwner(PackedTarget packed)
    {
        return TypeNameEmitter.Emit(packed.Root is MemberAccessExpression access && access.Receiver is not ThisExpression ? access.Receiver.Type
            : ImplicitReceiver ?? PackedStorage.Owner(PackedComponents.Member(packed.Root)!)!);
    }

    private static string PackedNames(PackedTarget packed)
    {
        return $"new string[] {{ {string.Join(", ", packed.Path.Select(PackedEmitter.Quote))} }}";
    }

    private static PackedTarget? PackedPath(Expression target)
    {
        if(PackedComponents.Root(target, ImplicitReceiver) is not { } root)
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

            path.Insert(0, at is BackingFieldReferenceExpression backing ? Lowering.BackingStorage.Slot(backing.Property) : member switch { ProgramModel.Model.Members.Field field => field.Name, ProgramModel.Model.Members.Property property => property.Name, _ => "" });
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
        var direct = path.Count == 1 || PackedComponents.Member(root) is not ProgramModel.Model.Members.Property rootProperty
            || (AccessorEmitter.IsBodiless(rootProperty.Getter) && AccessorEmitter.IsBodiless(rootProperty.Setter));
        for(var current = target; current is MemberAccessExpression access && !ReferenceEquals(current, root); current = access.Receiver)
        {
            if(PackedComponents.Member(current) is ProgramModel.Model.Members.Property property
                && !(AccessorEmitter.IsBodiless(property.Getter) && AccessorEmitter.IsBodiless(property.Setter)))
            {
                direct = false;
            }
        }

        foreach(var name in path.Skip(1))
        {
            if(shape.Parts?.FirstOrDefault(part => part.Name == name) is not { } child)
            {
                direct = false;
                break;
            }

            shape = child.Shape;
            direct &= PackedEmitter.Flattens(shape.Type);
        }

        return new PackedTarget(root, path, direct);
    }

    private sealed record PackedTarget(Expression Root, IReadOnlyList<string> Path, bool Direct);
}