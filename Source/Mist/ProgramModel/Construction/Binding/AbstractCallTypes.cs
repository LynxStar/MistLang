using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class AbstractCallTypes
{
    public static bool DependsOnAbstractParameter(TypeParameter parameter)
    {
        if(parameter.DeclaringMethod?.DeclaringType is not AbstractType owner)
        {
            return false;
        }

        var seen = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        var pending = new Queue<TypeParameter>([parameter]);
        while(pending.TryDequeue(out var next))
        {
            if(!seen.Add(next))
            {
                continue;
            }

            foreach(var constraint in next.ConstraintsList.OfType<TypeConstraint>())
            {
                foreach(var mentioned in TypeParameterOccurrences.In(constraint.ConstraintType))
                {
                    if(owner.TypeParametersList.Contains(mentioned))
                    {
                        return true;
                    }

                    if(ReferenceEquals(mentioned.DeclaringMethod, parameter.DeclaringMethod))
                    {
                        pending.Enqueue(mentioned);
                    }
                }
            }
        }

        return false;
    }
}