using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Rules;

internal static partial class SlotIdentity
{
    private readonly record struct FitSite(SyntaxNode? Node, SyntaxNode? Declaration = null, IMistType? Declared = null);

    public static SyntaxNode? LocalSite(Expression? value)
    {
        return value is LocalReferenceExpression local ? local.Local.DeclarationNode ?? local.Local.Parameter?.DeclarationNode : null;
    }

    public static SyntaxNode? ReturnSite(object? member)
    {
        return member switch
        {
            Method method => ReturnTypeSite(method.DeclarationNode),
            Property property => property.DeclarationNode,
            Indexer indexer => indexer.DeclarationNode,
            _ => null,
        };
    }

    public static SyntaxNode? ReturnTypeSite(SyntaxNode? node)
    {
        return node switch
        {
            MethodDeclarationNode declaration => declaration.ReturnType,
            LocalFunctionDeclarationNode declaration => declaration.ReturnType,
            OperatorDeclarationNode declaration => declaration.ReturnType,
            _ => null,
        };
    }

    private static FitSite SourceSite(Expression? written, SlotMeeting meeting)
    {
        var method = (written as InvocationExpression)?.Method;
        var declaration = method?.SourceDeclaration ?? method;
        var resultSite = ReturnSite(declaration);
        var node = LocalSite(written) ?? written?.Node;

        return declaration is not null && resultSite is not null && meeting.WrittenRefusals?.ContainsKey(resultSite) == true
            ? new FitSite(node, resultSite, declaration.ReturnType)
            : new FitSite(node);
    }

    private static ConstructedType? DeclaredClosing(SlotMeeting meeting, FitSite site, ConstructedType actual)
    {
        return site.Declared is { } declared && site.Declaration is { } node && meeting.WrittenRefusals?.ContainsKey(node) == true
            ? SlotReads.Closing(SlotReads.Receiving(declared), actual.Definition)
            : null;
    }

    private static bool RefusedAt(SlotMeeting meeting, FitSite site, ConstructedType actual, ConstructedType? declared, TypeParameter parameter)
    {
        return RefusedAt(meeting, site.Node, actual, parameter)
            || (declared is not null && RefusedAt(meeting, site.Declaration, declared, parameter));
    }

    private static bool RefusedAt(SlotMeeting meeting, SyntaxNode? site, ConstructedType type, TypeParameter parameter)
    {
        if(site is null || meeting.WrittenRefusals?.GetValueOrDefault(site) is not { } refusals)
        {
            return false;
        }

        var matching = refusals.Where(refusal => ReferenceEquals(refusal.Parameter, parameter));
        var bindings = TypeSubstitution.ForReceiver(type).Bindings;
        return matching.Any(refusal => refusal.Closing.Bindings.All(binding =>
            bindings.TryGetValue(binding.Key, out var argument)
                && (Same(binding.Value, argument) || ConversionRelation.IsIdentity(binding.Value, argument))));
    }
}