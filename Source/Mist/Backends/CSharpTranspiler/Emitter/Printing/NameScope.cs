using System.Collections.Immutable;
using Microsoft.CodeAnalysis.CSharp;
using Mist.Backends.CSharpTranspiler.Emitter.Cleanup;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;

namespace Mist.Backends.CSharpTranspiler.Emitter.Printing;

internal sealed class NameScope
{
    private readonly ImmutableHashSet<string> declared;
    private readonly ImmutableHashSet<string> members;
    private readonly ImmutableArray<string> scopes;

    public ImmutableArray<CsNamed> Imports { get; }

    public NameScope(CsDeclaration declaration, ImmutableHashSet<string> declared, IEnumerable<CsDeclaration>? children = null)
    {
        this.declared = declared;
        scopes = [.. Enclosing(declaration.Type.Namespace)];
        var family = (children ?? []).Prepend(declaration).ToArray();
        members = [.. family.SelectMany(type => type.Fields).Select(field => field.Name),
            .. family.SelectMany(type => type.Methods).Select(method => method.Signature.Name),
            .. family.Where(type => type.Type.Parent is not null).Select(type => type.Type.Name)];
        var references = family.SelectMany(type => type.Methods).SelectMany(method => TreeWalk.Expressions(method.Body)).OfType<CsTypeName>();
        Imports = [.. references.Select(reference => reference.Type).OfType<CsNamed>().Distinct()
            .Where(type => type.Namespace is "System" or "System.Globalization" && Keyword(type) is null
                && !scopes.Contains(type.Namespace + ".") && !members.Contains(type.Name)
                && !scopes.Any(scope => declared.Contains(scope + type.Name)))
            .GroupBy(type => type.Name).Where(group => group.Count() == 1).Select(group => group.Single())
            .OrderBy(type => type.Path, StringComparer.Ordinal)];
    }

    public static ImmutableHashSet<string> Declarations(CsProgram program)
    {
        var paths = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);
        foreach(var file in program.Files)
        {
            var type = file.Declaration.Type;
            _ = paths.Add(type.Path);
            foreach(var prefix in Enclosing(type.Namespace))
            {
                if(prefix.Length > 0)
                {
                    _ = paths.Add(prefix[..^1]);
                }
            }
        }

        return paths.ToImmutable();
    }

    private static IEnumerable<string> Enclosing(string space)
    {
        while(space.Length > 0)
        {
            yield return space + ".";
            var dot = space.LastIndexOf('.');
            space = dot < 0 ? "" : space[..dot];
        }

        yield return "";
    }

    public IEnumerable<string> ReceiverRoots(CsMethod method)
    {
        var references = TreeWalk.Expressions(method.Body).Concat(TreeWalk.Expressions(method.Setter))
            .Concat(TreeWalk.Expressions(method.Initializer)).OfType<CsTypeName>();
        foreach(var reference in references)
        {
            var type = reference.Type;
            while(type is CsNested nested)
            {
                type = nested.Owner;
            }

            if((type is CsConstructed closed ? closed.Definition : type) is CsNamed named && Keyword(named) is null)
            {
                var spelling = Binding(named, true);
                if(!spelling.StartsWith("global::", StringComparison.Ordinal))
                {
                    yield return spelling.Split('.')[0];
                }
            }
        }
    }

    public string Reference(CsNamed type, bool receiver = false)
    {
        if(Keyword(type) is { } keyword)
        {
            return keyword;
        }

        var path = Binding(type, receiver);
        return path.StartsWith("global::", StringComparison.Ordinal) ? "global::" + Qualified(type) : Namespace(path);
    }

    internal string Binding(CsNamed type, bool receiver)
    {
        if(Imports.Contains(type))
        {
            return type.Name;
        }

        var path = type.Path;
        foreach(var prefix in scopes)
        {
            if(!path.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var candidate = path[prefix.Length..];
            var first = candidate.Split('.')[0];
            if((receiver && members.Contains(first)) || Imports.Any(alias => alias.Name == first))
            {
                continue;
            }

            if(!scopes.TakeWhile(scope => scope != prefix).Any(scope => declared.Contains(scope + first)))
            {
                return candidate;
            }
        }

        return "global::" + path;
    }

    private static string? Keyword(CsNamed type)
    {
        return type.Namespace != "System" ? null : type.Name switch
        {
            "Boolean" => "bool",
            "Byte" => "byte",
            "SByte" => "sbyte",
            "Int16" => "short",
            "UInt16" => "ushort",
            "Int32" => "int",
            "UInt32" => "uint",
            "Int64" => "long",
            "UInt64" => "ulong",
            "Single" => "float",
            "Double" => "double",
            "Decimal" => "decimal",
            "Char" => "char",
            "String" => "string",
            "Object" => "object",
            _ => null,
        };
    }

    public static string Qualified(CsNamed type)
    {
        return Namespace(type.Path);
    }

    public static string Identifier(string name)
    {
        return SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None ? name : "@" + name;
    }

    public static string Namespace(string name)
    {
        return string.Join(".", name.Split('.').Select(Identifier));
    }
}