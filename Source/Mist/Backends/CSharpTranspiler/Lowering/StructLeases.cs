using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal enum StructLease
{
    AsDeclared,
    Clone,
    FrozenCopy,
    Location,
    ReadonlyLocation,
    NonAddressable,
    AsyncLocation,
}

internal static class StructLeases
{
    public static StructLease Of(LocalVariable local, LocalTiers tiers, bool addressable, bool asynchronous)
    {
        if(!OwnedTypes.IsValue(Requirement.Unrefined(local.Type)))
        {
            return StructLease.AsDeclared;
        }

        var lease = tiers.Of(local) switch
        {
            Holder.ReadonlyRef => StructLease.ReadonlyLocation,
            Holder.Borrowed when LendingConvention.Located(local.Type) => StructLease.Location,
            Holder.Borrowed => StructLease.Clone,
            Holder.Frozen => StructLease.FrozenCopy,
            _ => StructLease.AsDeclared,
        };

        if(lease is StructLease.Location or StructLease.ReadonlyLocation)
        {
            if(!addressable)
            {
                return StructLease.NonAddressable;
            }

            if(asynchronous)
            {
                return StructLease.AsyncLocation;
            }
        }

        return lease;
    }

    public static bool HoldsCopy(LocalDeclarationStatement declaration, LocalTiers tiers, CloneDerivation clones, bool lent)
    {
        var fresh = declaration.Initializer is { } value && LentCopies.Fresh(value, clones);
        return Of(declaration.Local, tiers, addressable: true, asynchronous: false) switch
        {
            StructLease.Clone => declaration.Initializer is not null && !(fresh && lent),
            StructLease.Location or StructLease.ReadonlyLocation => fresh && !lent,
            _ => false,
        };
    }

    public static bool RequiresLocation(Block body, LocalTiers tiers)
    {
        return PurityJudge.ScopeNodes(body).OfType<LocalDeclarationStatement>().Any(declaration =>
            Of(declaration.Local, tiers, addressable: true, asynchronous: false) is StructLease.Location or StructLease.ReadonlyLocation);
    }
}