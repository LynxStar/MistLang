using System.Collections.Immutable;
using Mist.Generated;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Names one scope declares twice (mist-language-v1 Requirement 6.5). Methods share a name as overloads
/// (method-overloading Requirement 1.1), so a pair of them is
/// <see cref="ProgramModel.Construction.Binding.OverloadSignature"/>'s to judge.
/// </summary>
internal static class DuplicateNames
{
    public static IEnumerable<NameRepeat> InType(ImmutableArray<DeclaredName> names)
    {
        var declared = names.Where(member => member.Node is not null && member.Qualification is null
            && (member.Kind is DeclaredNameKind.Field or DeclaredNameKind.Property or DeclaredNameKind.Method
                || member is { Kind: DeclaredNameKind.NestedType, Source: DeclaredType and not TypeAlias }));

        // Kind order sets the order of name groups and breaks ties at the same source offset.
        foreach(var named in declared.OrderBy(member => member.Kind).GroupBy(member => member.Name, StringComparer.Ordinal))
        {
            var members = named.OrderBy(member => member.Node!.Span.Start).ToList();
            for(var i = 1; i < members.Count; i++)
            {
                var later = members[i];
                var earlier = members.Take(i).FirstOrDefault(member => member.Kind != later.Kind || later.Kind is not (DeclaredNameKind.Method or DeclaredNameKind.NestedType));
                if(earlier.Node is not null)
                {
                    yield return new NameRepeat(named.Key, later.Node!, earlier.Node);
                }
            }
        }
    }

    public static IEnumerable<NameRepeat> InSignature(Method method)
    {
        var declared = method.ParametersList.Select(parameter => (parameter.Name, Node: parameter.DeclarationNode ?? method.DeclarationNode))
            .Concat(method.ContextBindingsList.Select(binding => (Name: binding.Identifier, Node: binding.Node ?? method.DeclarationNode)));

        foreach(var (name, node) in declared)
        {
            if(node is not null && method.TypeParametersList.Find(parameter => !parameter.IsDependent && parameter.Name == name) is { } repeated)
            {
                yield return new NameRepeat(name, node, Declaration(method, repeated.Ordinal));
            }
        }
    }

    public static IEnumerable<NameRepeat> InParameters(List<Parameter> parameters)
    {
        foreach(var named in parameters.Where(parameter => parameter.DeclarationNode is not null).GroupBy(parameter => parameter.Name, StringComparer.Ordinal))
        {
            foreach(var later in named.Skip(1))
            {
                yield return new NameRepeat(named.Key, later.DeclarationNode!, named.First().DeclarationNode);
            }
        }
    }

    private static SyntaxNode? Declaration(Method method, int ordinal)
    {
        return method.DeclarationNode is MethodDeclarationNode { TypeParams: { } parameters }
            ? parameters.TypeParameters.Prepend(parameters.TypeParameter).ElementAtOrDefault(ordinal)
            : null;
    }
}

internal sealed record NameRepeat(string Name, SyntaxNode Later, SyntaxNode? Earlier);