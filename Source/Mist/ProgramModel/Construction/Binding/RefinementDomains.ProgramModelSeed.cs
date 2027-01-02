using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal interface IValueSlots
{
    bool IsDependent(ITypeParameter slot);
    bool IsPack(ITypeParameter slot);
    bool IsOfMethod(ITypeParameter slot);
}

internal interface IAdmittedValues
{
    bool IsSubsetOf(IAdmittedValues other);
}

internal interface IRefinementProofs : IValueSlots
{
    IRefinedType? RefinementOf(IMistType subject);
    IMistType Underlying(IMistType subject);
    bool Forwards(IMistType source, IMistType target);
    bool Includes(IMistType source, IRefinedType refinement);
    bool IsReadonlyStampable(IMistType domain);
    IAdmittedValues? ValuesOf(IMistType subject);
    IAdmittedValues Everything();
}

internal interface IRefinementArgumentSteps
{
    void Complete(ITypeParameter slot);
    IMistType Close(IMistType written, IMistType domain, ITypeParameter slot);
}

internal static class RefinementDomains
{
    public static IMistType? Argument(
        IMistType written, ITypeParameter slot, bool domainsPending, IRefinementArgumentSteps steps, IRefinementProofs proofs)
    {
        if(!HoldsOneValue(slot, proofs) || proofs.IsOfMethod(slot) || proofs.RefinementOf(written) is null)
        {
            return null;
        }

        if(slot.Domain is null)
        {
            steps.Complete(slot);
        }

        if(slot.Domain is { } domain && ((domainsPending && IsSamePendingStruct(written, domain, proofs)) || proofs.Forwards(written, domain)))
        {
            return steps.Close(written, domain, slot);
        }

        return null;
    }

    // The domain resolver validates struct storage after all member signatures are available.
    private static bool IsSamePendingStruct(IMistType written, IMistType domain, IRefinementProofs proofs)
    {
        return proofs.Underlying(domain) is IStructType structure && ReferenceEquals(proofs.Underlying(written), structure);
    }

    public static bool LiesInDomain(IMistType refinement, IMistType domain, IRefinementProofs proofs)
    {
        if(proofs.IsReadonlyStampable(domain))
        {
            return StampedTypeFits(refinement, domain, proofs);
        }

        if(proofs.RefinementOf(refinement) is null)
        {
            return true;
        }

        return proofs.ValuesOf(refinement) is { } values && values.IsSubsetOf(proofs.ValuesOf(domain) ?? proofs.Everything());
    }

    public static bool StampedTypeFits(IMistType source, IMistType target, IRefinementProofs proofs)
    {
        if(!proofs.Forwards(source, target))
        {
            return false;
        }

        if(proofs.RefinementOf(target) is { } refinement)
        {
            return proofs.Includes(source, refinement);
        }

        return true;
    }

    internal static bool HoldsOneValue(ITypeParameter slot, IValueSlots facts)
    {
        return facts.IsDependent(slot) && !facts.IsPack(slot);
    }
}