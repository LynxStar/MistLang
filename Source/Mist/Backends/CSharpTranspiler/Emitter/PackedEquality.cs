using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class PackedEquality
{
    [ThreadStatic]
    private static TypeInterner? interner;

    public static void Prepare(TypeInterner types)
    {
        interner = types;
    }

    public static string? Expression(IMistType type, OperatorKind kind = OperatorKind.EqualEqual)
    {
        type = TypeNameEmitter.Closed(type);
        var bare = PackedStorage.Unwrap(type);
        var declaration = (bare as ConstructedType)?.Definition ?? bare;
        if(declaration is StructType packed && PackedStorage.IsPacked(type) && !PackedEmitter.HasSameTypeOperator(packed, kind, includeMethods: true))
        {
            return null;
        }

        var operand = OperatorAdmissibility.Underlying(type);
        var (selected, tied) = OperatorSelection.Select(kind, [type, type], constants: null, interner, (operand as ConstructedType)?.Definition ?? operand);
        if(selected is null)
        {
            return tied.Count == 0 ? null : $"throw new {TypeNames.Of("System.InvalidOperationException")}({PackedEmitter.Quote("Packed component equality is ambiguous.")})";
        }

        if(selected.Declaration.Modifiers.IsIntrinsic)
        {
            return null;
        }

        if(PackedStorage.Unwrap(selected.ReturnType).FullyQualifiedName is not ("Standard.Boolean" or "System.Boolean"))
        {
            return $"throw new {TypeNames.Of("System.InvalidCastException")}({PackedEmitter.Quote("Packed component equality must return bool.")})";
        }

        var arguments = selected.ParameterTypes.Select((parameter, index) => $"({TypeNameEmitter.Emit(parameter)}){(index == 0 ? "left" : "right")}").ToArray();
        return OperatorMethods.Applies(selected.Declaration)
            ? OperatorMethods.Call(selected.Declaration, selected.Owner, arguments, EmissionDiagnostics.Ambient)
            : $"{arguments[0]} {selected.Declaration.Symbol} {arguments[1]}";
    }

    public static bool HasHash(IMistType type)
    {
        var bare = PackedStorage.Unwrap(TypeNameEmitter.Closed(type));
        var declaration = (bare as ConstructedType)?.Definition ?? bare;
        return declaration is StructType structure && (structure.ImportedStorage is not null || structure.ClrMetadataName is not null
            || structure.MethodsList.Exists(method => method.Name == "GetHashCode" && !method.Modifiers.IsStatic
                && method.ParametersList.Count == 0 && method.TypeParametersList.Count == 0));
    }
}