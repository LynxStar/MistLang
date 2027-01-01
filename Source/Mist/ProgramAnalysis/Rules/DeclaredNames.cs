using System.Collections.Immutable;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Rules;

internal enum DeclaredNameKind
{
    Field,
    Property,
    Method,
    NestedType,
    Indexer,
}

internal readonly record struct DeclaredName(string Name, object Source, DeclaredNameKind Kind, IMistType? Qualification, SyntaxNode? Node);

internal sealed class DeclaredNames
{
    private readonly Dictionary<MemberType, ImmutableArray<DeclaredName>> byType = new(ReferenceEqualityComparer.Instance);

    public ImmutableArray<DeclaredName> Of(MemberType type)
    {
        if(!byType.TryGetValue(type, out var names))
        {
            names = Collect(type);
            byType.Add(type, names);
        }

        return names;
    }

    public static ImmutableArray<DeclaredName> Collect(MemberType type)
    {
        return [.. Enumerate(type)];
    }

    private static IEnumerable<DeclaredName> Enumerate(MemberType type)
    {
        foreach(var method in type.MethodsList)
        {
            yield return new DeclaredName(method.Name, method, DeclaredNameKind.Method, method.ImplementedClosing, method.DeclarationNode);
        }

        foreach(var indexer in type.IndexersList)
        {
            yield return new DeclaredName("this[]", indexer, DeclaredNameKind.Indexer, null, indexer.DeclarationNode);
        }

        foreach(var property in type.PropertiesList)
        {
            yield return new DeclaredName(property.Name, property, DeclaredNameKind.Property, property.ImplementedClosing, property.DeclarationNode);
        }

        if(type is ConcreteType concrete)
        {
            foreach(var field in concrete.FieldsList)
            {
                yield return new DeclaredName(field.Name, field, DeclaredNameKind.Field, null, field.DeclarationNode);
            }
        }

        foreach(var nested in type.NestedTypes)
        {
            yield return new DeclaredName(MistType.StripArity(nested.Name), nested, DeclaredNameKind.NestedType, null, NestedSite(nested));
        }
    }

    // A nested body declaration wrapper has no source position of its own.
    private static SyntaxNode? NestedSite(IMistType nested)
    {
        return nested switch
        {
            ConcreteType { NewtypeDeclaration: { } newtype } => newtype,
            MemberType { DeclarationNode: BodyTypeTypeDeclarationNode { TypeBody: { } body } } => body,
            DeclaredType declared => Declarations.NodeOf(declared),
            _ => null,
        };
    }
}