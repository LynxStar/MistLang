using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Data;

internal static class CloneSlot
{
    public static bool Overrides(MemberTable table, Func<MethodKey, bool> reached)
    {
        for(var parent = table.Base; parent is not null; parent = parent.Base)
        {
            if(TypeClasses.Declaration(parent.Owner) is ClassType { DerivedClone: { } clone }
                && reached(new MethodKey(clone, parent.Owner, [])))
            {
                return true;
            }
        }

        return false;
    }
}