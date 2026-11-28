using Mist.Common.Diagnostics;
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
            if(DeclarationTiers.OrdinaryBase(type, clones) is { } ordinary && Declarations.NodeOf(type) is { } at && context.IsInSource(at))
            {
                context.Report(ProgramAnalysisDiagnostics.OrdinaryBaseOfOwnedType, at, [], DiagnosticSnapshot.Type(type), DiagnosticSnapshot.Type(ordinary));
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
                context.Report(ProgramAnalysisDiagnostics.LeaseField, at, [], new NameValue(site.Name), new EnumValue(site.Tier.Display));
                break;

            case TierFault.TierOnOrdinaryType:
                context.Report(
                    ProgramAnalysisDiagnostics.TierOnOrdinaryType, at, [],
                    new EnumValue(Display(site.Kind)), new NameValue(site.Name), new EnumValue(site.Tier.Display), DiagnosticSnapshot.Type(site.Type));
                break;

            case TierFault.ParameterNeedsTier:
                context.Report(
                    ProgramAnalysisDiagnostics.ParameterNeedsTier, at, [],
                    new NameValue(site.Name), new NameValue(site.Member ?? ""), DiagnosticSnapshot.Type(site.Type), new EnumValue(Written(site.Tier.Tier)),
                    new NameValue(DeclarationTiers.ValidTiers(site.Kind)));
                break;

            case TierFault.RefReturnOfOwnedValue:
                context.Report(ProgramAnalysisDiagnostics.RefReturnOfOwnedValue, at, [], new NameValue(site.Name), DiagnosticSnapshot.Type(site.Type));
                break;

            case TierFault.ResultNotOwned:
                context.Report(ProgramAnalysisDiagnostics.ResultNotOwned, at, [], new NameValue(site.Name), DiagnosticSnapshot.Type(site.Type));
                break;
        }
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