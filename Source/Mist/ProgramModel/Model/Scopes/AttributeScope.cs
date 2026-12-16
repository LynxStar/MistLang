namespace Mist.ProgramModel.Model.Scopes;

internal sealed class AttributeScope(Scope parent) : Scope(parent)
{
    public static bool Contains(Scope scope)
    {
        for(var current = scope; current is not null; current = current.Parent)
        {
            if(current is AttributeScope)
            {
                return true;
            }
        }

        return false;
    }
}