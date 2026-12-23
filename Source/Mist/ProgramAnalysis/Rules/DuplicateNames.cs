using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Names one scope declares twice (mist-language-v1 Requirement 6.5). Methods share a name as overloads
/// (method-overloading Requirement 1.1), so a pair of them is <see cref="OverloadSignature"/>'s to judge.
/// </summary>
internal static class DuplicateNames
{
    public static IEnumerable<NameRepeat> InType(MemberType type)
    {
        var fields = (type as ConcreteType)?.FieldsList.Select(field => (field.Name, Node: field.DeclarationNode, IsMethod: false)) ?? [];
        var declared = fields
            .Concat(type.PropertiesList.Where(property => property.ImplementedClosing is null)
                .Select(property => (property.Name, Node: property.DeclarationNode, IsMethod: false)))
            .Concat(type.MethodsList.Where(method => method.ImplementedClosing is null)
                .Select(method => (method.Name, Node: method.DeclarationNode, IsMethod: true)));

        foreach(var named in declared.Where(member => member.Node is not null).GroupBy(member => member.Name, StringComparer.Ordinal))
        {
            var members = named.OrderBy(member => member.Node!.Span.Start).ToList();
            for(var i = 1; i < members.Count; i++)
            {
                var later = members[i];
                var earlier = members.Take(i).FirstOrDefault(member => !member.IsMethod || !later.IsMethod);
                if(earlier.Node is not null)
                {
                    yield return new NameRepeat(named.Key, later.Node!, earlier.Node);
                }
            }
        }
    }
}

internal sealed record NameRepeat(string Name, SyntaxNode Later, SyntaxNode? Earlier);