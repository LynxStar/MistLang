using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class AccessSite
{
    public static (MistType? Owner, MistAssembly? Assembly) Of(Scope scope)
    {
        MistType? owner = null;
        for(var current = scope; current is not null; current = current.Parent)
        {
            if(current is TypeScope type)
            {
                owner ??= type.Type;
            }
            else if(current is AssemblyScope unit)
            {
                return (owner, unit.Assembly);
            }
        }

        return (owner, owner?.Assembly);
    }

    public static IReadOnlyList<TypeParameter> Conditions(Scope scope)
    {
        for(var current = scope; current is not null; current = current.Parent)
        {
            if(current is MethodScope { Conditions: { Count: > 0 } conditions })
            {
                return conditions;
            }
        }

        return [];
    }
}