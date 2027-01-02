using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// A type whose dependent slot is written with a refinement of the slot's domain names no single value of the
/// slot, so nothing creates, defaults or stamps it, and no storage of one value is reached through it
/// (runtime-dependent-values Requirements 5.3 and 10.4).
/// </summary>
internal static class RefinementClosings
{
    private static readonly RefinementClosingFacts Facts = RefinementClosingFacts.Instance;
    private static readonly ITypeReading Reading = TypeReading.Instance;

    public static RefinementArgument? Argument(
        IMistType written, TypeParameter slot, TypeInterner interner, Action<TypeParameter>? completeDomain = null, bool domainsPending = false)
    {
        return (RefinementArgument?)RefinementDomains.Argument(
            written, slot, domainsPending, new RefinementArgumentSteps(interner, completeDomain), Facts);
    }

    public static bool LiesInDomain(RefinementArgument argument, IMistType domain)
    {
        return RefinementDomains.LiesInDomain(argument.Refinement, domain, Facts);
    }

    public static bool StampedTypeFits(IMistType source, IMistType target)
    {
        return RefinementDomains.StampedTypeFits(source, target, Facts);
    }

    public static (TypeParameter Parameter, RefinementArgument Argument)? Slot(IMistType? type)
    {
        return ClosingValues.Find(type, ValueGap.Refinement, Facts, Reading) is { } slot
            ? ((TypeParameter)slot.Parameter, (RefinementArgument)slot.Argument)
            : null;
    }

    public static TypeParameter? UnspecifiedSlot(IMistType type)
    {
        return (TypeParameter?)ClosingValues.Find(type, ValueGap.Unspecified, Facts, Reading)?.Parameter;
    }

    public static bool StorageNeedsValue(IMistType type)
    {
        return ClosingValues.StorageNeedsValue(type, Facts, Reading);
    }

    public static TypeParameter? NoValue(IMistType type, LookupResult? member = null)
    {
        return (TypeParameter?)ClosingValues.NoValue(type, member, Facts, Reading);
    }

    public static TypeParameter? NoCreationValue(IMistType type)
    {
        return (TypeParameter?)ClosingValues.Find(type, ValueGap.Creation, Facts, Reading)?.Parameter;
    }

    public static bool HoldsStorage(LookupResult found)
    {
        return ClosingValues.HoldsStorage(found, Facts);
    }

    public static bool Refuse(IMistType type, LookupResult? member, Storm.Runtime.SyntaxNode node, DiagnosticBag diagnostics)
    {
        return Report(type, ClosingValues.Refusal(type, member, Facts, Reading), node, diagnostics);
    }

    public static bool RefuseCreation(IMistType type, Storm.Runtime.SyntaxNode node, DiagnosticBag diagnostics)
    {
        return Report(type, ClosingValues.CreationRefusal(type, Facts, Reading), node, diagnostics);
    }

    private static bool Report(IMistType type, ClosingRefusal? refusal, Storm.Runtime.SyntaxNode node, DiagnosticBag diagnostics)
    {
        if(refusal is null)
        {
            return false;
        }

        diagnostics.ReportAtNodeTyped(
            ProgramModelDiagnostics.ClosingHasNoValue, node, null,
            DiagnosticSnapshot.Type(type), new NameValue(refusal.Parameter.Name),
            new OptionalValue(SlotKind.Name, refusal.Member is null ? null : new NameValue($" '{refusal.Member}'")));
        return true;
    }
}