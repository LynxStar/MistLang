using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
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
        return Of(local.Type, tiers.Of(local), tiers.Located(local), addressable, asynchronous);
    }

    internal static bool PatternUsesLocation(LocalVariable binding, LocalTiers tiers, bool switchHoldsValue)
    {
        var tier = tiers.Of(binding);
        // A switch can retain custody of a temporary even when its plain pattern inferred the owner tier.
        if(switchHoldsValue && tier == Holder.Owner)
        {
            tier = Holder.Borrowed;
        }

        var type = TypeNameEmitter.Closed(binding.Type);
        var located = tiers.Located(binding) || (tier == Holder.Borrowed && LendingConvention.Located(type));
        return Of(type, tier, located, addressable: true, asynchronous: false) == StructLease.Location;
    }

    private static StructLease Of(IMistType type, Holder? tier, bool located, bool addressable, bool asynchronous)
    {
        if(!OwnedTypes.IsValue(Requirement.Unrefined(type)) && !(tier == Holder.Borrowed && located))
        {
            return StructLease.AsDeclared;
        }

        var lease = tier switch
        {
            Holder.ReadonlyRef => StructLease.ReadonlyLocation,
            Holder.Borrowed when located => StructLease.Location,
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

    public static StructLease WithoutResumableLocation(LocalVariable local, LocalTiers tiers, StructLease lease)
    {
        return lease == StructLease.AsyncLocation && tiers.Of(local) == Holder.Borrowed
            && tiers.Located(local) && LendingConvention.AllowsPrivateCopy(local.Type)
            ? StructLease.Clone
            : lease;
    }

    public static LocalVariable? ResumableLender(Expression? source, LocalTiers tiers)
    {
        return source is LocalReferenceExpression
        {
            IsNarrowed: false,
            Local: { IsRef: false, IsReceiver: false, IsContextBound: false, Parameter: null } local,
        }
            && !RefStructs.Is(local.Type)
            && tiers.Of(local) is null or Holder.Owner
                ? local
                : null;
    }

    public static bool HoldsCopy(LocalDeclarationStatement declaration, LocalTiers tiers, CloneDerivation clones, bool lent)
    {
        return Of(declaration.Local, tiers, addressable: true, asynchronous: false) switch
        {
            StructLease.Clone => declaration.Initializer is not null,
            StructLease.Location or StructLease.ReadonlyLocation => !lent && declaration.Initializer is { } value && LentCopies.Fresh(value, clones),
            _ => false,
        };
    }

    /// <summary>
    /// A location lease of a fresh initializer is a location into the held temporaries only when every
    /// value it can select is held; otherwise, or when an await follows, none is held and the lease keeps
    /// and releases its own copy, so each fresh value is released exactly once.
    /// </summary>
    public static IEnumerable<Expression> Held(LocalDeclarationStatement declaration, LocalTiers tiers, CloneDerivation clones, bool awaitFollows)
    {
        var loaned = LentValues.LoanedBy(EmissionFlow.Graphs, declaration, tiers).ToList();
        if(loaned.Count == 0
            || declaration.Initializer is not { } value
            || Of(declaration.Local, tiers, addressable: true, asynchronous: false) is not (StructLease.Location or StructLease.ReadonlyLocation)
            || !LentCopies.Fresh(value, clones))
        {
            return loaned;
        }

        return !awaitFollows
            && TypeNameEmitter.Emit(value.Type) == TypeNameEmitter.Emit(declaration.Local.Type)
            && Operands.Selected(value).All(leaf => loaned.Contains(leaf, ReferenceEqualityComparer.Instance))
                ? loaned
                : [];
    }

    public static bool RequiresLocation(Block body, LocalTiers tiers)
    {
        return PurityJudge.ScopeNodes(body).OfType<LocalDeclarationStatement>().Any(declaration =>
            Of(declaration.Local, tiers, addressable: true, asynchronous: false) is StructLease.Location or StructLease.ReadonlyLocation);
    }
}