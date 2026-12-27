using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts.Provisional;

internal static class MemberReads
{
    public static bool Runs(Property property)
    {
        return property is { Getter: not null, StorageSource: null, ProjectedParameter: null, DeclaringBlock: null, DeclaringType: ClassType or StructType or AbstractType };
    }

    public static bool Stored(object member)
    {
        return member switch
        {
            Field { StorageSource: null, DeclaringType: ClassType or StructType } => true,
            Property
            {
                Getter.IsAuto: true, Setter.IsAuto: true, StorageSource: null, ProjectedParameter: null, IsSupplied: false,
                DeclaringBlock: null, DeclaringType: ClassType or StructType, UsesBackingField: false,
            } => true,
            _ => false,
        };
    }
}