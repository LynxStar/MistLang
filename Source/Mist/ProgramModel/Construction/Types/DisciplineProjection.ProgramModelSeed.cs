using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Construction.Types;

internal interface IProjectionSite
{
    bool IsProjection();
    bool IsOrdinary();
    bool IsUndisciplined();
    bool CopiesElement();
    OwnershipKind Mode();
    SubstructuralDiscipline? Declared(ITypeParameter slot);
    void RefuseDiscipline();
    void Append(ITypeParameter slot, TypeParameterConstraintKind kind);
    void Remove(ITypeParameter slot, int position);
    ITypeParameter CopiedSlot();
    void Share(ITypeParameter copied, ITypeParameterConstraint constraint);
    void Settle(MemberModifiers written, SubstructuralDiscipline discipline, bool isOwned);
}

internal static class DisciplineProjection
{
    public static void Project(ITypeParameter slot, MemberModifiers written, IProjectionSite site)
    {
        var bound = site.Declared(slot);
        if(!site.IsProjection() && written.Discipline != SubstructuralDiscipline.None)
        {
            site.RefuseDiscipline();
        }

        var mode = site.Mode();
        if(mode == OwnershipKind.ReadonlyRef && !Holds(slot, TypeParameterConstraintKind.Class))
        {
            site.Append(slot, TypeParameterConstraintKind.Class);
        }

        if(Reading(bound, mode, site.IsOrdinary(), site.IsUndisciplined()) is TypeParameterConstraintKind reading)
        {
            for(var i = slot.Constraints.Count - 1; i >= 0; i--)
            {
                if(slot.Constraints[i].Kind == TypeParameterConstraintKind.Relevant)
                {
                    site.Remove(slot, i);
                }
            }

            site.Append(slot, reading);
        }

        var declared = site.Declared(slot);
        if(!site.IsOrdinary() && site.CopiesElement())
        {
            var copied = site.CopiedSlot();
            for(var i = 0; i < slot.Constraints.Count; i++)
            {
                var constraint = slot.Constraints[i];
                if(BindsCopies(constraint.Kind))
                {
                    site.Share(copied, constraint);
                }
            }
        }

        if(declared is SubstructuralDiscipline discipline)
        {
            site.Settle(written, discipline, written.IsOwned || discipline == SubstructuralDiscipline.None);
        }
        else
        {
            site.Settle(written, SubstructuralDiscipline.None, written.IsOwned);
        }
    }

    public static TypeParameterConstraintKind? Reading(SubstructuralDiscipline? bound, OwnershipKind mode, bool isOrdinary, bool isUndisciplined)
    {
        var isRelevant = false;
        if(bound is SubstructuralDiscipline declared)
        {
            isRelevant = declared == SubstructuralDiscipline.Relevant;
            if(!isRelevant)
            {
                return null;
            }
        }

        if(isOrdinary)
        {
            return null;
        }

        if(isUndisciplined)
        {
            return TypeParameterConstraintKind.Owned;
        }

        if(mode == OwnershipKind.Unrestricted)
        {
            return TypeParameterConstraintKind.Relevant;
        }

        if(isRelevant)
        {
            return TypeParameterConstraintKind.Linear;
        }

        return TypeParameterConstraintKind.Affine;
    }

    public static bool BindsCopies(TypeParameterConstraintKind kind)
    {
        return kind is not (TypeParameterConstraintKind.Owned or TypeParameterConstraintKind.Relevant);
    }

    private static bool Holds(ITypeParameter slot, TypeParameterConstraintKind kind)
    {
        for(var i = 0; i < slot.Constraints.Count; i++)
        {
            if(slot.Constraints[i].Kind == kind)
            {
                return true;
            }
        }

        return false;
    }
}