using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider;

internal static class BuiltInStorage
{
    public static void Attach(IEnumerable<KeyValuePair<string, IMistType>> builtIns, Func<string, Type?> find, AmbientTypeResolver resolver)
    {
        foreach(var (clrName, type) in builtIns)
        {
            if(type is StructType { ImportedStorage: null } structure && find(clrName) is { IsValueType: true, IsPrimitive: false } clrType)
            {
                StorageProjector.Project(structure, clrType, resolver);
            }
        }
    }
}