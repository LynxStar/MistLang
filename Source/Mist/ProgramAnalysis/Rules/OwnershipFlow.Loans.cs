using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class OwnershipFlow
{
    private string? NonOwningKind(LocalVariable local)
    {
        if(IsSelf(local))
        {
            return selfTier switch
            {
                RootTier.Borrowed => "borrowed",
                RootTier.Frozen => "frozen",
                RootTier.ReadonlyRef => "readonly ref",
                _ => null,
            };
        }

        if(locals.IsLoan(local))
        {
            return locals.Of(local) switch { ThisTier.Borrowed => "borrowed", ThisTier.Frozen => "frozen", _ => "readonly ref" };
        }

        if(local.Parameter is { Modifier: { IsRef: true, IsReadonly: false, Ownership: OwnershipKind.Borrowed } })
        {
            return Display(Lease.Slot);
        }

        if(local.IsRef || local.Parameter is { Modifier.IsRef: true })
        {
            return local.IsReadonly || local.Parameter is { Modifier.IsReadonly: true } ? "readonly ref" : "ref";
        }

        return local.Ownership switch
        {
            OwnershipKind.Frozen => "frozen",
            OwnershipKind.Borrowed => "borrowed",
            _ => null,
        };
    }

    /// <summary>
    /// The loan an owning use of a place meets. A loan held by a local the place is reached through is that holder's own
    /// access, so it never conflicts with it; and a borrowed loan of the place itself is judged where every such use first
    /// reads the place (<see cref="JudgeRead"/>).
    /// </summary>
    private string? LoanAccess(State state, Place place)
    {
        if(!Tracked(place))
        {
            return null;
        }

        if(NonOwningKind(place.Root) is { } own)
        {
            return own;
        }

        foreach(var candidate in place.AncestorsAndSelf())
        {
            var values = ValuesOf(state.Values, candidate);

            foreach(var value in values.OfType<LocalVariable>())
            {
                if(NonOwningKind(value) is { } inherited)
                {
                    return inherited;
                }
            }

            foreach(var loan in LoansOutside(state, place.Via).Where(loan => !(loan.Kind == Lease.Borrowed && candidate.Equals(place) && loan.Lender.Equals(place))))
            {
                var reaches = loan.Kind is Lease.ReadonlyRef or Lease.Ref
                    ? values.Overlaps(ValuesOf(state.Values, loan.Lender))
                    : values.Contains(loan.Value);

                if(reaches)
                {
                    return Display(loan.Kind);
                }
            }
        }

        return null;
    }

    private void RefuseLoanConsumption(Place place, Expression at, string action, string kind)
    {
        if(action == "drop" && place is { IsRoot: true, Via.IsEmpty: true } && !IsSelf(place.Root) && !locals.IsLoan(place.Root) && NonOwningKind(place.Root) == kind)
        {
            context.Report(
                ProgramAnalysisDiagnostics.ThisTierMismatch, at.Node, [at], new EnumValue("call"), new NameValue("Drop"), new EnumValue("owned"),
                new TextValue($"the receiver '{place.Display}'"), new EnumValue(kind));
        }

        context.Report(ProgramAnalysisDiagnostics.LeaseViolation, at.Node, [at], new NameValue(place.Display), new EnumValue(action), new EnumValue(kind), Reading(null, place, at));
    }
}