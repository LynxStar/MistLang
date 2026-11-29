using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class DeclarationTierAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        var clones = context.Model.Clones;

        foreach(var site in DeclarationSites.Of(context))
        {
            if(site.At is { } at && context.IsInSource(at) && !TupleDisciplineAnalyzer.Refuses(site) && DeclarationTiers.Judge(site, clones) is { } fault)
            {
                Report(context, site, at, fault);
            }
        }

        foreach(var type in context.Types.OfType<ConcreteType>().Where(type => type is { CloneSource: null, Modifiers.IsClrProjected: false }))
        {
            if(DeclarationTiers.OrdinaryBase(type, clones) is { } ordinary && !DropObligationDiffers(type, ordinary) && Declarations.NodeOf(type) is { } at && context.IsInSource(at))
            {
                context.Report(
                    ProgramAnalysisDiagnostics.OrdinaryBaseOfOwnedType, at, [], DiagnosticSnapshot.Type(type), DiagnosticSnapshot.Type(ordinary),
                    new TextValue(DeclarationTiers.OrdinaryBaseRemedy(ordinary, clones)));
            }
        }
    }

    private static void Report(AnalysisContext context, DeclarationSite site, SyntaxNode at, TierFault fault)
    {
        switch(fault)
        {
            case TierFault.NoTierPosition:
                context.Report(ProgramAnalysisDiagnostics.NoTierPosition, at, [], new EnumValue(Display(site.Kind)), new NameValue(site.Name), DiagnosticSnapshot.Type(site.Type));
                break;

            case TierFault.LeaseField:
                context.Report(ProgramAnalysisDiagnostics.LeaseField, at, [], new NameValue(site.Name), new EnumValue(site.Tier.Display), new TextValue(LeaseFieldReason(site, context.Model.Clones)));
                break;

            case TierFault.TierOnOrdinaryType:
                context.Report(
                    ProgramAnalysisDiagnostics.TierOnOrdinaryType, at, [],
                    new EnumValue(Display(site.Kind)), new NameValue(site.Name), new EnumValue(site.Tier.Display), DiagnosticSnapshot.Type(site.Type),
                    new TextValue(OrdinaryRemedy(site, context.Model.Clones)));
                break;

            case TierFault.ParameterNeedsTier:
                context.Report(
                    ProgramAnalysisDiagnostics.ParameterNeedsTier, at, [],
                    new NameValue(site.Name), new NameValue(site.Member ?? ""), DiagnosticSnapshot.Type(site.Type), new EnumValue(Written(site.Tier.Tier)),
                    new NameValue(DeclarationTiers.ValidTiers(site.Kind)));
                break;

            case TierFault.RefReturnOfOwnedValue:
                context.Report(
                    ProgramAnalysisDiagnostics.RefReturnOfOwnedValue, at, [], new NameValue(site.Name), DiagnosticSnapshot.Type(site.Type),
                    new TextValue(SlotMoveAnalyzer.Remedy(site.Type, context.Model.Clones)));
                break;

            case TierFault.ResultNotOwned:
                context.Report(
                    ProgramAnalysisDiagnostics.ResultNotOwned, at, [], new NameValue(site.Name), DiagnosticSnapshot.Type(site.Type),
                    new TextValue(ResultRemedy(site)));
                break;
        }
    }

    // A base whose drop obligation differs from the class's is MIST0573's (DisciplineAnalyzer), which is the one report there.
    private static bool DropObligationDiffers(ConcreteType type, IMistType ordinary)
    {
        return type is ClassType derived && DisciplineAnalyzer.ObligationDiffers(derived, ordinary) is not null;
    }

    internal static string LeaseFieldReason(DeclarationSite site, CloneDerivation clones)
    {
        return OwnedTypes.IsOwnedType(site.Type, clones) ? "a field of an owned type is owned" : $"'{TypeDisplay.Mist(site.Type)}' is an ordinary type, which takes no tier";
    }

    internal static string ResultRemedy(DeclarationSite site)
    {
        return site.Kind == SiteKind.CastResult ? "write 'owned' among its modifiers, before 'implicit' or 'explicit'" : $"write 'owned {TypeDisplay.Mist(site.Type)}'";
    }

    internal static string OrdinaryRemedy(DeclarationSite site, CloneDerivation? clones = null)
    {
        var remove = site.Tier.Tier == Tier.SlotBorrow ? "Write a bare 'ref' instead of 'borrowed ref'" : $"Remove '{site.Tier.Display}'";

        return DeclarationTiers.Declarable(site.Type) ? $"{remove}, or {DeclarationTiers.Declaration(site.Type, clones)}." : $"{remove}.";
    }

    private static string Display(SiteKind kind)
    {
        return kind switch
        {
            SiteKind.Local => "Local",
            SiteKind.Parameter or SiteKind.OperatorParameter => "Parameter",
            SiteKind.Return or SiteKind.CastResult or SiteKind.OperatorResult => "The result of",
            SiteKind.ConstructorResult => "The construction of",
            SiteKind.Field => "Field",
            SiteKind.StaticField => "Static field",
            SiteKind.This => "The receiver 'this' of",
            SiteKind.Property => "Property",
            SiteKind.Indexer => "Indexer",
            SiteKind.IndexerParameter => "Indexer parameter",
            SiteKind.LocalFunctionResult => "The result of local function",
            _ => "Lambda parameter",
        };
    }

    private static string Written(Tier tier)
    {
        return tier switch
        {
            Tier.Ref => "only 'ref', which is not a tier",
            Tier.RefWithSpecifier => "'ref' with 'frozen', which is not a tier",
            _ => "no tier",
        };
    }
}