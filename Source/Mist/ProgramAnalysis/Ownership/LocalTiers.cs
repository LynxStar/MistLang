using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// What the lifetime plan and the emitter ask about a name (ownership-v3 design, "Reports, and what the emitter
/// reads"): the Tier it writes, and where it writes none the Tier the check inferred for it. An owner owes its
/// value's end. A <c>borrowed</c>, <c>frozen</c> or <c>readonly ref</c> name holds a Lease and owes nothing. A name
/// of an Ordinary_Type has no Tier whatever it writes (Requirements 3.2 and 13.3) and is held as its declaration
/// alone says. The binding of a <c>with</c> scope that took its value names a value the scope ends (Requirement
/// 20.1), so it is no Lease though it is used as a <c>borrowed</c> holder is; one whose scope holds a Lease
/// (Requirement 20.8) is one. Outside a compile, and to the asks the check makes while it is being made, a name
/// that writes no Tier has none, and whether its type is an Owned_Value is told with no subclass of it known.
/// A name of a union, optional or tuple is lent in place only where <see cref="LendsComposite"/> says so: it is of
/// such a type itself and writes <c>borrowed</c>, <c>frozen</c> or <c>borrowed ref</c>, or the check found it
/// <paramref name="bound"/> from such a name (ownership-v3 Requirement 4.4). Every other name of one, a
/// <c>readonly ref</c> name and a field reached through a Lease of another type among them, is held as an
/// Ordinary_Type's name is.
/// </summary>
internal sealed class LocalTiers(Func<LocalVariable, Holder?> inferred, Func<object, bool?> takes, CloneDerivation? clones = null, Func<LocalVariable, bool>? bound = null)
{
    private static readonly CloneDerivation Alone = new([]);

    public static LocalTiers Declared { get; } = new(_ => null, _ => null);

    public static LocalTiers Current => FlowGraphs.Shared.Check()?.Locals ?? Declared;

    public Holder? Of(LocalVariable local)
    {
        var tier = BodyTiers.Written(local) ?? inferred(local);
        return tier is { } held && Applies(local, held, clones ?? Alone, bound) ? held : null;
    }

    public bool Located(LocalVariable local)
    {
        return Located(local, bound);
    }

    internal static bool Applies(LocalVariable local, Holder tier, CloneDerivation clones, Func<LocalVariable, bool>? bound = null)
    {
        return OwnedTypes.IsOwnedValue(local.Type, clones) || TracksLease(local, tier, bound);
    }

    internal static bool TracksLease(LocalVariable local, Holder? tier, Func<LocalVariable, bool>? bound = null)
    {
        return tier is { } held && OwnershipTable.Lends(held) is not null && Located(local, bound);
    }

    internal static bool Located(LocalVariable local, Func<LocalVariable, bool>? bound)
    {
        return LendingConvention.LocatedStruct(local.Type) || LendsComposite(local, bound);
    }

    internal static bool LendsComposite(LocalVariable local, Func<LocalVariable, bool>? bound)
    {
        return Composite(local.Type) && local is { IsReceiver: false, IsClauseBound: false }
            && (BodyTiers.Written(local) is Holder.Borrowed or Holder.Frozen or Holder.BorrowedRef || (bound?.Invoke(local) ?? false));
    }

    internal static bool Composite(IMistType type)
    {
        return LendingConvention.Located(type) && !LendingConvention.LocatedStruct(type);
    }

    internal static bool WritesLease(ParameterModifier modifier)
    {
        return modifier.Ownership is OwnershipKind.Borrowed or OwnershipKind.Frozen;
    }

    public bool IsLoan(LocalVariable local)
    {
        return takes(local) is { } taken ? !taken : Of(local) is not (null or Holder.Owner);
    }

    public bool IsView(WithBlockStatement scope)
    {
        if(takes(scope) is { } taken)
        {
            return !taken;
        }

        var leaves = Operands.Selected(scope.Value).ToList();

        return leaves.Count != 0 && leaves.TrueForAll(leaf => LifetimeOwners.IsView(leaf) || (leaf is LocalReferenceExpression { Local: var local } && IsLoan(local)));
    }
}