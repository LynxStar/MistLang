using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Refinements;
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
            if(asynchronous)
            {
                return StructLease.AsyncLocation;
            }

            if(!addressable)
            {
                return StructLease.NonAddressable;
            }
        }

        return lease;
    }

    public static bool RequiresLocation(Block body, LocalTiers tiers)
    {
        return PurityJudge.ScopeNodes(body).OfType<LocalDeclarationStatement>().Any(declaration =>
            Of(declaration.Local, tiers, addressable: true, asynchronous: false) is StructLease.Location or StructLease.ReadonlyLocation);
    }
}