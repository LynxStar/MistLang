using Mist.Generated;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Construction.Members;

internal static class MethodShape
{
    public static bool IsOmitted(CopyAccess access)
    {
        return access == CopyAccess.Never;
    }

    public static bool IsStatic(MethodDeclarationNode node)
    {
        if(node.Closing is not null || node.Modifiers.IsDefaultOrEmpty)
        {
            return false;
        }

        foreach(var modifier in node.Modifiers)
        {
            if(modifier is StaticModifierModifierNode)
            {
                return true;
            }
        }

        return false;
    }

    public static bool ReturnsTask(MemberModifiers modifiers)
    {
        return modifiers.IsAsync;
    }
}