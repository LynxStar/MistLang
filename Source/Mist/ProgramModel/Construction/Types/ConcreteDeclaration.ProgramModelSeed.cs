using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Construction.Types;

internal interface IConcreteSite : IProjectionSite, IConcreteMemberSite
{
    bool HolderIsProjected();
    bool HolderNeedsCopy();
    void BindHolderSlot();
    bool HolderCopiesElement();
    void ResolveBases();
    MemberModifiers Modifiers();
    void BindAttributes();
    bool IsStandard();
    bool IsClone();
    void RefuseIntrinsic();
    IReadOnlyList<IMistType>? CloneArguments();
    IReadOnlyList<ITypeParameter> SourceParameters();
    IReadOnlyList<ITypeParameter> Parameters();
    void Rename(string name, ITypeParameter target);
    void ResolveRenamed();
    ITypeParameter? SourceSlot();
    void BindCloneDiscipline(IMistType argument);
    void ResolveConstraints();
    ITypeParameter? DisciplineSlot();
    void BindStorageConditions();
    void ValidateSpreads();
}

internal static class ConcreteDeclaration
{
    public static void Build(TypeBodyDeclarationNode body, IConcreteSite site)
    {
        if(IsWithheld(site))
        {
            return;
        }

        Declare(site);
        ConcreteMembers.Build(body, site);
        site.BindStorageConditions();
        site.ValidateSpreads();
    }

    private static bool IsWithheld(IConcreteSite site)
    {
        if(!site.HolderIsProjected() || !site.HolderNeedsCopy())
        {
            return false;
        }

        site.BindHolderSlot();
        return !site.HolderCopiesElement();
    }

    private static void Declare(IConcreteSite site)
    {
        site.ResolveBases();
        var written = site.Modifiers();
        site.BindAttributes();
        if(written.IsIntrinsic && !site.IsStandard() && !site.IsClone())
        {
            site.RefuseIntrinsic();
        }

        if(site.CloneArguments() is IReadOnlyList<IMistType> arguments)
        {
            Rename(arguments, site);
            return;
        }

        site.ResolveConstraints();
        if(site.DisciplineSlot() is ITypeParameter slot)
        {
            DisciplineProjection.Project(slot, written, site);
        }
    }

    private static void Rename(IReadOnlyList<IMistType> arguments, IConcreteSite site)
    {
        var source = site.SourceParameters();
        var own = site.Parameters();
        for(var i = 0; i < source.Count; i++)
        {
            var parameter = source[i];
            if(Member(arguments[parameter.Ordinal] as ITypeParameter, own) is ITypeParameter target)
            {
                site.Rename(parameter.Name, target);
            }
        }

        site.ResolveRenamed();
        if(site.SourceSlot() is ITypeParameter slot && slot.Ordinal < arguments.Count)
        {
            site.BindCloneDiscipline(arguments[slot.Ordinal]);
        }
    }

    public static ITypeParameter? CloneSlot(IMistType element, ITypeParameter? origin, IReadOnlyList<ITypeParameter> own)
    {
        if(element is ITypeParameter direct)
        {
            return Member(direct, own);
        }

        return Member(origin, own);
    }

    private static ITypeParameter? Member(ITypeParameter? candidate, IReadOnlyList<ITypeParameter> own)
    {
        for(var i = 0; i < own.Count; i++)
        {
            if(ReferenceEquals(own[i], candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}

internal readonly struct NewtypeModifiers
{
    public Accessibility Access { get; }
    public bool IsReadonly { get; }

    public NewtypeModifiers(MemberModifiers source, MemberModifiers written, bool declaresReadonly)
    {
        Access = written.Accessibility;
        IsReadonly = source.IsReadonly || declaresReadonly;
    }
}