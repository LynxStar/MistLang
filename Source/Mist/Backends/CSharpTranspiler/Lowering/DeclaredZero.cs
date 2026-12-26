using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Whether a type's declared default is the zero C# already writes into bare storage: no initializer
/// and no default block entry that changes a field anywhere in its instance storage, recursively through
/// substituted field types. A field's own default changes nothing, nor does a zero written into an intrinsic
/// field or tuple element: a constant <see cref="DefaultConstant"/> computes with every bit clear. An open type
/// parameter does not hold, its argument's default being unknown here, and neither does recursive
/// storage, which the analyzers refuse before emission.
/// </summary>
internal static class DeclaredZero
{
    public static bool Holds(IMistType type)
    {
        return Holds(TypeNameEmitter.Closed(type), new Dictionary<IMistType, bool>(Defaultability.ClosingComparer));
    }

    private static bool Holds(IMistType type, Dictionary<IMistType, bool> storage)
    {
        return type switch
        {
            TypeAlias { AliasedType: { } aliased } => Holds(aliased, storage),
            ConstructedType { Definition: TypeAlias { AliasedType: { } aliased } } constructed
                => Holds(TypeSubstitution.ForReceiver(constructed).Apply(aliased, interner: null), storage),
            RefinedType refined => Holds(refined.BaseType, storage),
            Newtype { SourceType: { } source } => Holds(source, storage),
            ConstructedType { Definition: Newtype { SourceType: { } source } } constructed
                => Holds(TypeSubstitution.ForReceiver(constructed).Apply(source, interner: null), storage),
            _ when EnumClosings.Declared(type) is { IsFlags: true } flags => flags.Packing is null
                || flags.MembersList.Find(member => member.IsDefault)?.FlagBits is null or { IsZero: true },
            _ when EnumClosings.Declared(type) is { } declared => declared.Assembly.HasMistSource && declared.MembersList.Find(member => member.IsDefault) is { } chosen
                && (!NativeEnum.Holds(declared) || NativeEnum.Number(declared, chosen) == 0),
            _ when PackedStorage.IsPacked(type) => !DeclaresWithin(type),
            UnionType union => OptionalUnion.IsOptional(union),
            StructType { IsSupplied: true } or StructType { ClrMetadataName: not null } => true,
            ConstructedType { Definition: StructType { ClrMetadataName: not null } } => true,
            ITupleType => StorageHolds(type, storage),
            StructType declaration => !DeclaredStart.On(declaration) && StorageHolds(type, storage),
            ConstructedType { Definition: StructType declaration } => !DeclaredStart.On(declaration) && StorageHolds(type, storage),
            _ => false,
        };
    }

    public static bool DeclaresWithin(IMistType type)
    {
        return DeclaredStart.Within(TypeNameEmitter.Closed(type), TypeNameEmitter.Expand);
    }

    private static bool StorageHolds(IMistType type, Dictionary<IMistType, bool> storage)
    {
        if(storage.TryGetValue(type, out var holds))
        {
            return holds;
        }

        // Recursive storage fails until every part has proved its declared default is zero.
        storage[type] = false;
        var layout = ValueStorage.Describe(type);
        holds = layout.IsComplete
            && (layout.BaseType is not { } baseType || Holds(baseType, storage))
            && layout.Fields.All(field => Holds(field.Type, storage));
        storage[type] = holds;
        return holds;
    }
}