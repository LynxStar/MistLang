using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    internal static IEnumerable<MemberType> PackedDeclarations(IEnumerable<MemberType> declarations)
    {
        foreach(var type in declarations.Where(type => type.PackedRegions.Count > 0
            && (type.TypeParametersList.Count > 0 || TypeParameterReach.Around(type.DeclaringType).Count > 0)))
        {
            yield return type;
            for(var enclosing = type.DeclaringType; enclosing is MemberType owner; enclosing = owner.DeclaringType)
            {
                if(owner.TypeParametersList.Count > 0)
                {
                    yield return owner;
                }
            }
        }
    }
}