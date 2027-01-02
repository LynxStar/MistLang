using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramModel.Construction.Resolution;

internal interface IAliasExpansionClosing
{
    IMistType Qualify(IMistType referent, OwnershipKind ownership);
    int? AbsorbingSlot(ITypeAlias alias);
    IReadOnlyList<IMistType>? BindPack(ITypeAlias alias, IReadOnlyList<IMistType> arguments, int absorbing, IMistType domain);
    IMistType Substitute(ITypeAlias alias, IReadOnlyList<IMistType> bound, IMistType target);
}

internal static class AliasExpansion
{
    public static IMistType Expand(IMistType subject, IAliasExpansionClosing closing)
    {
        if(subject is IQualifiedType qualified)
        {
            var referent = Expand(qualified.ReferentType, closing);
            return ReferenceEquals(referent, qualified.ReferentType) ? subject : closing.Qualify(referent, qualified.Ownership);
        }

        return subject is IConstructedType { Definition: ITypeAlias { AliasedType: { } target } alias } constructed
            ? closing.Substitute(alias, Bound(alias, constructed.TypeArguments, closing), target)
            : subject;
    }

    private static IReadOnlyList<IMistType> Bound(ITypeAlias alias, IReadOnlyList<IMistType> arguments, IAliasExpansionClosing closing)
    {
        return closing.AbsorbingSlot(alias) is { } absorbing && alias.TypeParameters[absorbing].Domain is { } domain
            ? closing.BindPack(alias, arguments, absorbing, domain) ?? arguments
            : arguments;
    }
}