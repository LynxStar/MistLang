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

        var width = PackedShape.Natural(from.FullyQualifiedName);
        var mask = width == 64 ? "0xFFFFFFFFFFFFFFFFUL" : $"0x{(1UL << width) - 1:X}UL";
        return $"{TypeNameEmitter.Emit(to)}.ǀPackedFrom(unchecked((ulong)({value})) & {mask})";
    }

    private static string? PackedWrite(Expression target, Expression? value, CompoundAssignmentExpression? compound, DiagnosticBag diagnostics)
    {
        if(PackedComponents.Root(target) is not { } root)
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

        var holder = root is MemberAccessExpression held ? Render(held.Receiver, diagnostics) : "this";
        var flatPath = root is BackingFieldReferenceExpression backingRoot
            ? path.Select((name, index) => index == 0 ? backingRoot.Property.Name : name) : path;
        var location = path.Count == 1 ? Render(root, diagnostics) : $"({holder}).{PackedEmitter.PathName(flatPath)}";
        if(direct && (compound is null || !CarriedOperator.Applies(compound)))
        {
            if(compound is not null)
            {
                return OperatorUpdate(compound, location, diagnostics);
            }

            var written = new CSharpWriter();
            EmitEntering(value!, target.Type, written, diagnostics);
            return $"{location} = {written}";
        }

        var receiver = root is MemberAccessExpression accessRoot ? Render(accessRoot.Receiver, diagnostics) : "this";
        var owner = root is MemberAccessExpression accessType ? TypeNameEmitter.Emit(accessType.Receiver.Type)
            : TypeNameEmitter.Emit(PackedStorage.Owner(PackedComponents.Member(root)!)!);
        var type = TypeNameEmitter.Emit(target.Type);
        var array = $"new string[] {{ {string.Join(", ", path.Select(PackedEmitter.Quote))} }}";
        if(compound is null)
        {
            var written = new CSharpWriter();
            EmitEntering(value!, target.Type, written, diagnostics);
            return $"{PackedEmitter.Runtime}.Set<{owner}, {type}>(ref {receiver}, {array}, {written})";
        }

        var old = TemporaryName();
        var updated = compound.Operator is not null ? $"{old} = ({type})({Operation(compound, old, diagnostics)})"
            : OperatorUpdate(compound, old, diagnostics);
        return $"{PackedEmitter.Runtime}.Update<{owner}, {type}>(ref {receiver}, {array}, {old} => {{ var result = {updated}; return (result, {old}); }})";
    }
}