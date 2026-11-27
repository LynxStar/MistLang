using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// A STAND-IN for the gap ownership-v3 records under Requirement 14: nothing drops or tracks a tuple member by member,
/// so a tuple whose members carry a discipline (<see cref="OwnedTypes.UndroppedTuple"/>) may not exist. Fields and type
/// arguments are refused where they are declared; this closes the rest. A value of such a type is created only by a
/// tuple literal that is not taken apart where it is written, and is held only by a declaration that writes the type,
/// so those two are refused and every other holder -- an inferred local, a deconstruction target -- can only be given
/// a value one of them already refused. A literal whose destination is a declaration refused here or by the
/// declaration rules is not reported again.
/// </summary>
internal sealed class TupleDisciplineAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        var clones = context.Model.Clones;

        foreach(var site in DeclarationSites.Of(context))
        {
            if(site is { At: { } at, Kind: SiteKind.Parameter or SiteKind.OperatorParameter or SiteKind.IndexerParameter or SiteKind.Return or SiteKind.OperatorResult or SiteKind.CastResult }
                && context.IsInSource(at) && OwnedTypes.UndroppedTuple(site.Type) && DeclarationTiers.Judge(site, clones) is null)
            {
                Report(context, at, Holder(site), site.Type);
            }
        }

        foreach(var root in context.Bodies)
        {
            var parents = OwnershipAnalyzer.Parents(root.Root);

            foreach(var node in BodyWalker.DescendantsAndSelf(root.Root))
            {
                switch(node)
                {
                    case LocalDeclarationStatement { Local: { DeclarationNode: { } at } local } when Written(at) && OwnedTypes.UndroppedTuple(local.Type)
                        && context.IsInSource(at) && DeclarationTiers.Judge(DeclarationSites.Site(local, at), clones) is null:
                        Report(context, at, $"local '{local.Name}'", local.Type);
                        break;

                    case TupleLiteralExpression literal when OwnedTypes.UndroppedTuple(literal.Type) && !Deconstructions.IsSplit(literal, parents)
                        && !Destined(literal, parents) && context.IsInSource(literal.Node):
                        Report(context, literal.Node, "a tuple literal", literal.Type);
                        break;
                }
            }
        }
    }

    private static bool Written(SyntaxNode declaration)
    {
        return declaration is TypedVariableDeclarationVariableDeclarationStatementNode or ForInitializerVariableDeclarationForInitializerNode;
    }

    private static bool Destined(TupleLiteralExpression literal, IReadOnlyDictionary<object, object> parents)
    {
        object node = literal;

        while(parents.TryGetValue(node, out var parent) && parent is ImplicitConversionExpression { Operator: null })
        {
            node = parent;
        }

        var declared = parents.TryGetValue(node, out var destination) ? destination switch
        {
            LocalDeclarationStatement { Local: { DeclarationNode: { } at } local } declaration when ReferenceEquals(declaration.Initializer, node) && Written(at) => local.Type,
            ReturnStatement { TargetType: { } returned } => returned,
            InvocationExpression invocation => At(invocation.Arguments, node, invocation.ParameterTypes),
            NewExpression creation => At(creation.Arguments, node, creation.Constructor?.ParametersList.ConvertAll(parameter => parameter.Type)),
            _ => null,
        } : null;

        return declared is not null && OwnedTypes.UndroppedTuple(declared);
    }

    private static IMistType? At(IReadOnlyList<Expression> arguments, object argument, IReadOnlyList<IMistType>? types)
    {
        for(var i = 0; i < arguments.Count; i++)
        {
            if(ReferenceEquals(arguments[i], argument))
            {
                return types is not null && i < types.Count ? types[i] : null;
            }
        }

        return null;
    }

    private static string Holder(DeclarationSite site)
    {
        return site.Kind switch
        {
            SiteKind.Return or SiteKind.OperatorResult or SiteKind.CastResult => $"the result of '{site.Name}'",
            _ => $"parameter '{site.Name}'",
        };
    }

    private static void Report(AnalysisContext context, SyntaxNode at, string holder, IMistType type)
    {
        var discipline = OwnedTypes.DisciplineOf(type) switch
        {
            SubstructuralDiscipline.Linear => "linear",
            SubstructuralDiscipline.Affine => "affine",
            _ => "relevant",
        };

        context.Report(ProgramAnalysisDiagnostics.TupleDisciplineGap, at, [], new NameValue(holder), DiagnosticSnapshot.Type(type), new EnumValue(discipline));
    }
}