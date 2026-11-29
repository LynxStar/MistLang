using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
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
                context.Report(
                    ProgramAnalysisDiagnostics.LeaseField, at, [], new NameValue(site.Name), new EnumValue(site.Tier.Display),
                    new TextValue(LeaseFieldReason(site, HolderOf(context, at), context.Model.Clones)));
                break;

            case TierFault.TierOnOrdinaryType:
                context.Report(
                    ProgramAnalysisDiagnostics.TierOnOrdinaryType, at, [],
                    new EnumValue(Display(site.Kind)), new NameValue(site.Name), new EnumValue(site.Tier.Display), DiagnosticSnapshot.Type(site.Type),
                    new TextValue(OrdinaryRemedy(site, context.Model.Clones, Closings(context, site.Type))));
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
                    new TextValue(RefReturnRemedy(context, site.Type, at)));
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

    internal static string LeaseFieldReason(DeclarationSite site, IMistType? holder, CloneDerivation clones)
    {
        return site.Kind == SiteKind.StaticField ? "a static field is never owned, and takes no tier"
            : !OwnedTypes.IsOwnedType(site.Type, clones) ? $"'{TypeDisplay.Mist(site.Type)}' is an ordinary type, which takes no tier"
            : holder is not null && !OwnedTypes.IsOwnedType(holder, clones) ? $"'{TypeDisplay.Mist(holder)}' is an ordinary type, so its fields take no tier"
            : "a field of an owned type is owned";
    }

    private static IMistType? HolderOf(AnalysisContext context, SyntaxNode at)
    {
        return context.Types.OfType<ConcreteType>().FirstOrDefault(type => type.FieldsList.Any(field => ReferenceEquals(field.DeclarationNode, at)));
    }

    internal static string RefReturnRemedy(IMistType type, Method method, IReadOnlyList<Expression> returned, CloneDerivation clones)
    {
        if(returned.Select(value => ReadonlyStorage.Of(value, method)).FirstOrDefault(hit => hit is not null) is { } fixedAt)
        {
            return SlotMoveAnalyzer.Remedy(type, clones, fixedAt);
        }

        var remedy = SlotMoveAnalyzer.Remedy(type, clones);
        return method.DeclaredThisTier is ThisTier.Frozen or ThisTier.ReadonlyRef && returned.Any(RootedAtThis)
            ? $"{remedy} To exchange it, remove 'with {(method.DeclaredThisTier == ThisTier.Frozen ? "frozen" : "readonly ref")}'."
            : remedy;
    }

    private static string RefReturnRemedy(AnalysisContext context, IMistType type, SyntaxNode at)
    {
        var method = context.Types.OfType<MemberType>().SelectMany(type => type.MethodsList).Concat(context.Extensions.SelectMany(block => block.MethodsList))
            .FirstOrDefault(candidate => ReferenceEquals(candidate.DeclarationNode, at));
        var returned = context.Nodes.OfType<ReturnStatement>()
            .Where(statement => statement is { IsRef: true, Value: not null } && ReferenceEquals(context.MemberOf(statement), method)).Select(statement => statement.Value!).ToList();
        return method is null ? SlotMoveAnalyzer.Remedy(type, context.Model.Clones) : RefReturnRemedy(type, method, returned, context.Model.Clones);
    }

    private static bool RootedAtThis(Expression value)
    {
        var current = OwnershipAnalyzer.Unwrapped(value);
        while(current is MemberAccessExpression { Member: FieldResult, Receiver: var receiver })
        {
            current = OwnershipAnalyzer.Unwrapped(receiver);
        }

        return current is ThisExpression or FieldReferenceExpression { Field.Modifiers.IsStatic: false };
    }

    private static IReadOnlyList<IMistType>? Closings(AnalysisContext context, IMistType type)
    {
        return type is ConstructedType { Definition: MemberType definition }
            ? [.. context.Model.TypeInterner.ConstructedTypes.Where(closing => ReferenceEquals(closing.Definition, definition)
                && !closing.TypeArguments.Any(argument => argument is TypeParameter parameter && definition.TypeParametersList.Contains(parameter)))]
            : null;
    }

    internal static string ResultRemedy(DeclarationSite site)
    {
        return site.Kind == SiteKind.CastResult ? "write 'owned' among its modifiers, before 'implicit' or 'explicit'" : $"write 'owned {TypeDisplay.Mist(site.Type)}'";
    }

    internal static string OrdinaryRemedy(DeclarationSite site, CloneDerivation? clones = null, IReadOnlyList<IMistType>? closings = null)
    {
        var remove = site.Tier.Tier == Tier.SlotBorrow ? "Write a bare 'ref' instead of 'borrowed ref'" : $"Remove '{site.Tier.Display}'";
        if((UnionMembers.Of(site.Type) ?? [site.Type]).Select(OwnedTypes.Unwrapped).OfType<TypeParameter>().FirstOrDefault() is { } parameter)
        {
            return $"{remove}, or constrain '{parameter.Name}' 'owned', 'affine' or 'linear'.";
        }

        return DeclarationTiers.Declarable(site.Type) && DeclarationTiers.Declaration(site.Type, clones, closings is { Count: > 0 } ? closings : [site.Type]) is { } declaration
            ? $"{remove}, or {declaration}."
            : $"{remove}.";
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