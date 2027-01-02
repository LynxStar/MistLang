using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Resolution;

/// <summary>
/// A construction over a type ALIAS, expanded to what it aliases.
/// <para>
/// AN ALIAS SHOULD NEVER SURVIVE RESOLUTION -- <see cref="ScopeResolver.ExpandAlias"/> expands every
/// one a source reference names. What reaches here comes from the AMBIENT projection instead, which
/// runs at Phase 1b, before Phase 2a has resolved any alias: a projected `System.Action` maps onto
/// Standard.Action, whose target is still null at that moment, so the projector can only construct
/// over the alias itself. By the time a body binds, the alias is resolved and this can finish the
/// job.
/// </para>
/// </summary>
internal static class AliasTransparency
{
    private static readonly AliasClosing Uninterned = new(null);

    public static IMistType Expand(IMistType type, TypeInterner? interner)
    {
        return AliasExpansion.Expand(type, interner is null ? Uninterned : new AliasClosing(interner));
    }

    private sealed class AliasClosing(TypeInterner? interner) : IAliasExpansionClosing
    {
        public IMistType Qualify(IMistType referent, OwnershipKind ownership)
        {
            return interner?.GetOrCreateQualifiedType(referent, ownership) ?? QualifiedType.Create(referent, ownership);
        }

        public int? AbsorbingSlot(ITypeAlias alias)
        {
            return PackBinding.AbsorbingSlot(((TypeAlias)alias).TypeParametersList);
        }

        public IReadOnlyList<IMistType>? BindPack(
            ITypeAlias alias, IReadOnlyList<IMistType> arguments, int absorbing, IMistType domain)
        {
            return PackBinding.Bind(((TypeAlias)alias).TypeParametersList, arguments, absorbing, interner ?? new TypeInterner(), domain);
        }

        public IMistType Substitute(ITypeAlias alias, IReadOnlyList<IMistType> bound, IMistType target)
        {
            return TypeSubstitution.ForParameters(((TypeAlias)alias).TypeParametersList, bound).Apply(target, interner);
        }
    }
}