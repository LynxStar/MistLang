using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramModel.Construction.Binding;

internal readonly struct PatternBindingPlan
{
    public bool Declare { get; }
    public bool Refuse { get; }
    public OwnershipKind Ownership { get; }
    public bool IsFailed { get; }
    public bool IsKnownResultError { get; }
    public ITypeParameter? NarrowedPack { get; }

    public PatternBindingPlan(int kind, bool permitted, bool moves, bool failed, bool error, ITypeParameter? pack)
    {
        var named = Receives(kind);
        Declare = named && permitted;
        Refuse = named && !permitted;
        Ownership = OwnershipKind.Unrestricted;
        if(moves)
        {
            Ownership = OwnershipKind.Owned;
        }

        IsFailed = failed;
        IsKnownResultError = error;
        NarrowedPack = pack;
    }

    public static bool Receives(int? kind)
    {
        return kind is int written && written != (int)TokenKind.DISCARD;
    }

    public static bool MovingFailed(bool failed, bool receives)
    {
        return failed || !receives;
    }
}