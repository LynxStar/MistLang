using Mist.Generated;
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
        var fields = (type as ConcreteType)?.FieldsList.Select(field => (field.Name, Node: field.DeclarationNode, IsMethod: false, IsType: false)) ?? [];
        var declared = fields
            .Concat(type.PropertiesList.Where(property => property.ImplementedClosing is null)
                .Select(property => (property.Name, Node: property.DeclarationNode, IsMethod: false, IsType: false)))
            .Concat(type.MethodsList.Where(method => method.ImplementedClosing is null)
                .Select(method => (method.Name, Node: method.DeclarationNode, IsMethod: true, IsType: false)))
            .Concat(type.NestedTypes.OfType<DeclaredType>().Where(nested => nested is not TypeAlias)
                .Select(nested => (Name: MistType.StripArity(nested.Name), Node: Declaration(nested), IsMethod: false, IsType: true)));

        foreach(var named in declared.Where(member => member.Node is not null).GroupBy(member => member.Name, StringComparer.Ordinal))
        {
            var members = named.OrderBy(member => member.Node!.Span.Start).ToList();
            for(var i = 1; i < members.Count; i++)
            {
                var later = members[i];
                var earlier = members.Take(i).FirstOrDefault(member => (!member.IsMethod || !later.IsMethod) && (!member.IsType || !later.IsType));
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

    /// <summary>The builder wraps a nested type's body in a declaration node that carries no position, so the body itself is named.</summary>
    private static SyntaxNode? Declaration(DeclaredType nested)
    {
        return nested switch
        {
            ConcreteType { NewtypeDeclaration: { } newtype } => newtype,
            MemberType { DeclarationNode: BodyTypeTypeDeclarationNode { TypeBody: { } body } } => body,
            _ => Declarations.NodeOf(nested),
        };
    }

    private static SyntaxNode? Declaration(Method method, int ordinal)
    {
        return method.DeclarationNode is MethodDeclarationNode { TypeParams: { } parameters }
            ? parameters.TypeParameters.Prepend(parameters.TypeParameter).ElementAtOrDefault(ordinal)
            : null;
    }
}

internal sealed record NameRepeat(string Name, SyntaxNode Later, SyntaxNode? Earlier);