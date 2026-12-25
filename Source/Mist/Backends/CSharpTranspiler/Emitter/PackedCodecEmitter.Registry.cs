using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed partial class PackedCodecEmitter
{
    [ThreadStatic]
    private static Dictionary<StructType, List<PackedShape>>? required;

    public static void Prepare(ProgramModelClass model)
    {
        required = [];
        PackedEquality.Prepare(model.TypeInterner);
        PackedReflectionEmitter.Reset();
        var declarations = SourceTypes.Of(model).OfType<StructType>().ToArray();
        var types = declarations.Cast<IMistType>().Concat(model.TypeInterner.ConstructedTypes.ToArray())
            .Concat(declarations.SelectMany(UnionSpecialization.InstancesOf));
        foreach(var type in types)
        {
            if(Declaration(type) is not StructType { PackedRegions.Count: > 0 } structure)
            {
                continue;
            }

            foreach(var region in structure.PackedRegions)
            {
                foreach(var part in PackedLayout.Region(type, region).Parts)
                {
                    Visit(part.Shape);
                }
            }
        }
    }

    private static void Visit(PackedShape shape)
    {
        if(shape.Error is not null || shape.Kind == "open" || (shape.Parts ?? []).Any(HasOpenShape)
            || TypeParameterReach.Collect(shape.Type).Count > 0 || TypeParameterReach.Spelled(shape.Type).Count > 0)
        {
            return;
        }

        if(Declaration(shape.Type) is StructType structure && IsSource(structure) && PackedEmitter.CanName(shape.Type, structure)
            && CopyVisibility.ExposesInAssembly(structure, shape.Type))
        {
            if(!required!.TryGetValue(structure, out var shapes))
            {
                required[structure] = shapes = [];
            }

            if(!shapes.Exists(existing => TypeIdentity.Same(existing.Type, shape.Type)))
            {
                shapes.Add(shape);
            }
        }

        foreach(var part in shape.Parts ?? [])
        {
            Visit(part.Shape);
        }
    }

    private static bool KeepsGenericDeclaration(StructType type)
    {
        return !UnionSpecialization.Specializes(type)
            && (type.TypeParametersList.Count > 0 || TypeParameterReach.Around(type.DeclaringType).Any(parameter => !UnionSpecialization.Specializes(parameter.DeclaringType!)));
    }

    private static string? Copy(StructType declaration, IMistType type)
    {
        return AccessorTarget.WithinSpecialized(declaration, PackedStorage.Unwrap(type))?.Enclosing is { } enclosing ? TypeNameEmitter.Emit(enclosing) : null;
    }

    private static string OwnPrefix(StructType owner, IMistType type)
    {
        return KeepsGenericDeclaration(owner)
            ? $"ǀPackedCodec{required![owner].FindIndex(shape => TypeIdentity.Same(PackedStorage.Unwrap(shape.Type), PackedStorage.Unwrap(type)))}"
            : "ǀPackedCodec";
    }

    public static void EmitOwn(IMistType type, CSharpWriter writer)
    {
        if(Declaration(type) is not StructType structure || required is null || !required.TryGetValue(structure, out var shapes))
        {
            return;
        }

        if(KeepsGenericDeclaration(structure))
        {
            var copy = Copy(structure, AccessorTarget.Itself(structure));
            using var unsubstituted = TypeNameEmitter.Unsubstituted();
            for(var index = 0; index < shapes.Count; index++)
            {
                if(Copy(structure, shapes[index].Type) == copy)
                {
                    _ = new PackedCodecEmitter(writer, $"ǀPackedMemberCodec{index}_", structure).Emit(shapes[index], own: true, ownPrefix: $"ǀPackedCodec{index}");
                }
            }

            return;
        }

        var shape = PackedShape.Of(TypeNameEmitter.Closed(type));
        if(shape.Error is null && shape.Kind != "open" && TypeParameterReach.Collect(shape.Type).Count == 0)
        {
            _ = new PackedCodecEmitter(writer, "ǀPackedMemberCodec").Emit(shape, own: true);
        }
    }
}