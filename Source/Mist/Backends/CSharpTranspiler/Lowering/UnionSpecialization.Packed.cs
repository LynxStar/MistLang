using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    internal static IEnumerable<MemberType> PackedDeclarations(IEnumerable<MemberType> declarations)
    {
        var declared = declarations.ToArray();
        var reached = new List<MemberType>();
        var seen = new HashSet<MemberType>();
        foreach(var type in declared.Where(type => type.PackedRegions.Count > 0))
        {
            visit(type);
        }

        return reached;

        void visit(MemberType type)
        {
            if(type.TypeParametersList.Count == 0 && TypeParameterReach.Around(type.DeclaringType).Count == 0)
            {
                return;
            }

            if(seen.Add(type))
            {
                reached.Add(type);
            }

            for(var enclosing = type.DeclaringType; enclosing is MemberType owner; enclosing = owner.DeclaringType)
            {
                if(owner.TypeParametersList.Count > 0 && seen.Add(owner))
                {
                    reached.Add(owner);
                }
            }
        }
    }

}