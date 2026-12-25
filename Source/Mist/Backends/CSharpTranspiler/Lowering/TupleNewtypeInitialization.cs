using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class TupleNewtypeInitialization
{
    public static string? Seed(IMistType type)
    {
        type = TypeNameEmitter.Closed(type);
        if(Defaultability.NewtypeShape(type) is not { } shape
            || (!DefaultSynthesis.IsUnwritten(type) && Defaultability.HasDefault(type)))
        {
            return null;
        }

        // Assigned elements may have no default; their temporary zero is replaced before the value escapes.
        var parts = TypeNameEmitter.Expand(shape.ElementTypes)
            .Select(element => DefaultSynthesis.StorageZero(element) ?? $"default({TypeNameEmitter.Emit(element)})").ToArray();
        var values = string.Join(", ", parts);
        var seed = parts.Length < 2 ? $"new {TypeNameEmitter.Emit(shape)}({values})" : $"({values})";
        return Convert(type, seed);
    }

    private static string Convert(IMistType type, string value)
    {
        if(Defaultability.DeclarationOf(type) is { CloneSourceType: { } source })
        {
            source = TypeSubstitution.ForReceiver(type as ConstructedType).Apply(source, interner: null);
            if(Defaultability.NewtypeShape(source) is not null)
            {
                value = Convert(source, value);
            }
        }

        return $"(({TypeNameEmitter.EmitNamed(type)}){value})";
    }
}