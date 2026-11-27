using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis;

internal enum Tier
{
    None,
    Owned,
    Borrowed,
    SlotBorrow,
    Frozen,
    ReadonlyRef,
    Ref,
    RefWithSpecifier,
    Malformed,
}

internal readonly record struct WrittenTier(Tier Tier, bool WritesKeyword)
{
    public static readonly WrittenTier None = new(Tier.None, WritesKeyword: false);

    public string Display => Tier switch
    {
        Tier.Owned => "owned",
        Tier.Borrowed => "borrowed",
        Tier.SlotBorrow => "borrowed ref",
        Tier.Frozen or Tier.RefWithSpecifier => "frozen",
        Tier.ReadonlyRef => "readonly ref",
        Tier.Ref => "ref",
        _ => "",
    };
}

/// <summary>
/// What each declaration site spelled, read off the model as the binder recorded it and never off
/// <see cref="LocalVariable.Ownership"/>, which the binder promotes for a Result local. A spelling a placement
/// rule refuses is <see cref="Tier.Malformed"/>, so the declaration rules leave it to that rule.
/// </summary>
internal static class WrittenTiers
{
    public static WrittenTier Of(Parameter parameter, Method? owner)
    {
        var modifier = parameter.Modifier;
        var keyword = modifier.Ownership != OwnershipKind.Unrestricted;
        var tier = modifier switch
        {
            { IsRef: true } when owner is Operator or CastOperator => Tier.Malformed,
            { IsRef: true, Ownership: OwnershipKind.Borrowed } when parameter.RefPrecedesOwnership || modifier.IsReadonly => Tier.Malformed,
            { IsRef: true, Ownership: OwnershipKind.Owned } => Tier.Malformed,
            { IsRef: true, Ownership: OwnershipKind.Borrowed } => Tier.SlotBorrow,
            { IsRef: true, Ownership: OwnershipKind.Frozen } => Tier.RefWithSpecifier,
            { Ownership: OwnershipKind.Owned } => Tier.Owned,
            { Ownership: OwnershipKind.Borrowed } => Tier.Borrowed,
            { Ownership: OwnershipKind.Frozen } => Tier.Frozen,
            { IsRef: true, IsReadonly: true } => Tier.ReadonlyRef,
            { IsRef: true } => Tier.Ref,
            _ => Tier.None,
        };

        return new WrittenTier(tier, keyword);
    }

    public static WrittenTier OfResult(Method method)
    {
        var ownership = method.Modifiers.IsOwned ? OwnershipKind.Owned : method.ReturnOwnership;
        var keyword = ownership != OwnershipKind.Unrestricted;

        return method.Modifiers.IsRef
            ? new WrittenTier(method.Modifiers.ReturnsReadonlyRef ? Tier.ReadonlyRef : Tier.Ref, keyword)
            : new WrittenTier(Of(ownership), keyword);
    }

    public static WrittenTier OfResult(MemberModifiers modifiers)
    {
        return modifiers.IsOwned ? new WrittenTier(Tier.Owned, WritesKeyword: true) : WrittenTier.None;
    }

    public static WrittenTier Of(Field field)
    {
        var ownership = field.Modifiers.IsOwned ? OwnershipKind.Owned : field.Ownership;
        return new WrittenTier(Of(ownership), ownership != OwnershipKind.Unrestricted);
    }

    public static WrittenTier Of(LocalVariable local)
    {
        if(local.Parameter is { } parameter)
        {
            return Of(parameter, owner: null);
        }

        return local.WrittenOwnership switch
        {
            OwnershipKind.Unrestricted when local.IsRef => new WrittenTier(local.IsReadonly ? Tier.ReadonlyRef : Tier.Ref, WritesKeyword: false),
            var written => new WrittenTier(Of(written), written != OwnershipKind.Unrestricted),
        };
    }

    public static WrittenTier Of(ThisTier? tier)
    {
        return tier switch
        {
            ThisTier.Owned => new WrittenTier(Tier.Owned, WritesKeyword: true),
            ThisTier.Borrowed => new WrittenTier(Tier.Borrowed, WritesKeyword: true),
            ThisTier.Frozen => new WrittenTier(Tier.Frozen, WritesKeyword: true),
            ThisTier.ReadonlyRef => new WrittenTier(Tier.ReadonlyRef, WritesKeyword: false),
            _ => WrittenTier.None,
        };
    }

    private static Tier Of(OwnershipKind ownership)
    {
        return ownership switch
        {
            OwnershipKind.Owned => Tier.Owned,
            OwnershipKind.Borrowed => Tier.Borrowed,
            OwnershipKind.Frozen => Tier.Frozen,
            _ => Tier.None,
        };
    }
}