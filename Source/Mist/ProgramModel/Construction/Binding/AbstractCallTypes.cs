using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class AbstractCallTypes
{
    public static bool RequiresNominalConstruction(IMistType declared, IMistType closed)
    {
        return !TypeParameterOccurrences.BearsUnknown(declared)
            && IsConstructedView(closed)
            && (declared is not TypeParameter { DeclaringMethod: not null } parameter || DependsOnAbstractParameter(parameter));
    }

    public static bool IsConstructedView(IMistType type)
    {
        return Ancestry.Unwrap(type) is ConstructedType { Definition: ConcreteType } constructed
            && TypeParameterOccurrences.BearsUnknown(constructed);
    }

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