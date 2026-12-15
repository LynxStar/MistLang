using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Naming;

internal sealed record GeneratedSource(string Path, string Text, IReadOnlyList<MistType> Declares, (int Start, int End)? TopLevelStatements = null);

/// <summary>
/// Replaces every type-name marker in a program's generated files once all of them exist. A name is
/// hidden where a brace block around the marker may declare it, which over-approximates every C# scope,
/// and also where C# reaches past the block: a type a file declares sees the members its bases declare
/// in other files and assemblies, and a local of the top-level statements is in scope in every file,
/// where C# reports it rather than looking past it.
/// </summary>
internal static class NameResolution
{
    private static readonly string[] Unwritten =
        ["Equals", "GetHashCode", "GetType", "ToString", "MemberwiseClone", "ReferenceEquals", "Finalize", "value", "field", "args"];

    public static IReadOnlyList<string> Resolve(
        IReadOnlyList<GeneratedSource> sources, NamespaceIndex index, Func<string, Type?>? clrType = null)
    {
        var scans = sources.Select(source => SourceScanner.Scan(source.Text)).ToList();

        foreach(var scan in scans)
        {
            foreach(var (namespaceName, name) in scan.Declarations)
            {
                index.DeclareType(namespaceName, name);
            }
        }

        var declaring = new Dictionary<MistType, int>(ReferenceEqualityComparer.Instance);
        for(var i = 0; i < sources.Count; i++)
        {
            foreach(var type in sources[i].Declares.SelectMany(Nested))
            {
                _ = declaring.TryAdd(type, i);
            }
        }

        var topLevel = new HashSet<string>(StringComparer.Ordinal);
        for(var i = 0; i < sources.Count; i++)
        {
            if(sources[i].TopLevelStatements is var (start, end))
            {
                topLevel.UnionWith(scans[i].NamesWithin(start, end));
            }
        }

        var inheritance = new Inheritance(scans, declaring, clrType);
        var resolved = new List<string>(sources.Count);
        for(var i = 0; i < sources.Count; i++)
        {
            var hidden = new HashSet<string>(topLevel, StringComparer.Ordinal);
            hidden.UnionWith(Unwritten);
            foreach(var type in sources[i].Declares.SelectMany(Nested))
            {
                hidden.UnionWith(inheritance.Of(type));
            }

            resolved.Add(Rewrite(sources[i].Text, scans[i], index, hidden));
        }

        return resolved;
    }

    private static string Rewrite(string text, ScannedSource scan, NamespaceIndex index, IReadOnlySet<string> hidden)
    {
        var declared = scan.Names.ToLookup(name => name.Block, name => name.Name);
        var visible = new Dictionary<int, HashSet<string>>();
        HashSet<string> hiddenIn(int block)
        {
            if(!visible.TryGetValue(block, out var names))
            {
                names = new HashSet<string>(hidden, StringComparer.Ordinal);
                foreach(var enclosing in scan.Enclosing(block))
                {
                    names.UnionWith(declared[enclosing]);
                }

                visible[block] = names;
            }

            return names;
        }

        var parenthesized = new HashSet<int>();
        var spelled = new List<string>(scan.References.Count);
        foreach(var occurrence in scan.References)
        {
            var spelling = occurrence.InCode
                ? new NameScope(index, occurrence.Namespace, scan.Usings, hiddenIn(occurrence.Block)).Spell(occurrence.Reference)
                : occurrence.Reference.FullName;
            spelled.Add(spelling);
            if(occurrence.Hole >= 0 && spelling.StartsWith("global::", StringComparison.Ordinal))
            {
                _ = parenthesized.Add(occurrence.Hole);
            }
        }

        var edits = new List<(int Offset, int Order, int Removed, string Inserted)>();
        for(var i = 0; i < scan.References.Count; i++)
        {
            edits.Add((scan.References[i].Start, 1, scan.References[i].Length, spelled[i]));
        }

        foreach(var hole in parenthesized)
        {
            edits.Add((scan.Holes[hole].Start, 0, 0, "("));
            edits.Add((scan.Holes[hole].End, 2, 0, ")"));
        }

        var output = new StringBuilder(text.Length);
        var copied = 0;
        foreach(var (offset, _, removed, inserted) in edits.OrderBy(edit => edit.Offset).ThenBy(edit => edit.Order))
        {
            _ = output.Append(text, copied, offset - copied).Append(inserted);
            copied = offset + removed;
        }

        return output.Append(text, copied, text.Length - copied).ToString();
    }

    private static IEnumerable<MistType> Nested(MistType type)
    {
        yield return type;
        foreach(var nested in type.NestedTypes.SelectMany(Nested))
        {
            yield return nested;
        }
    }

    private sealed class Inheritance(List<ScannedSource> scans, Dictionary<MistType, int> declaring, Func<string, Type?>? clrType)
    {
        private readonly Dictionary<MistType, HashSet<string>> known = new(ReferenceEqualityComparer.Instance);

        public HashSet<string> Of(MistType type)
        {
            if(known.TryGetValue(type, out var names))
            {
                return names;
            }

            names = new HashSet<string>(StringComparer.Ordinal);
            known[type] = names;

            foreach(var baseType in Bases(type))
            {
                var definition = Definition(baseType);
                if(definition is null)
                {
                    continue;
                }

                if(declaring.TryGetValue(definition, out var file))
                {
                    names.UnionWith(scans[file].NamesInTypeBody(MistType.StripArity(definition.Name)));
                }

                if(definition is MemberType member)
                {
                    names.UnionWith(member.UnprojectedMemberNames);
                }

                if(definition is DeclaredType { ClrMetadataName: { } metadataName } && clrType?.Invoke(metadataName) is { } clr)
                {
                    names.UnionWith(ClrMembers(clr));
                }

                names.UnionWith(Of(definition));
            }

            return names;
        }

        private static IEnumerable<IMistType> Bases(MistType type)
        {
            if(type is ConcreteType { BaseType: { } baseType })
            {
                yield return baseType;
            }

            if(type is MemberType member)
            {
                foreach(var abstractType in member.BaseAbstractTypes)
                {
                    yield return abstractType;
                }
            }

            if(type is ConcreteType concrete)
            {
                foreach(var conformance in concrete.ConformancesList)
                {
                    yield return conformance.AbstractType;
                }
            }
        }

        private static MistType? Definition(IMistType type)
        {
            return type switch
            {
                ConstructedType constructed => constructed.Definition as MistType,
                MistType declared => declared,
                _ => null,
            };
        }

        // The emitter receives these types from the ambient provider's MetadataLoadContext.
        [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = MetadataOnlyReflection.Justification)]
        [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = MetadataOnlyReflection.Justification)]
        private static IEnumerable<string> ClrMembers(Type clr)
        {
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
                | BindingFlags.Static | BindingFlags.DeclaredOnly;

            for(var current = clr; current is not null; current = current.BaseType)
            {
                foreach(var member in current.GetMembers(all))
                {
                    var name = member.Name;
                    var tick = name.IndexOf('`');
                    yield return tick < 0 ? name : name[..tick];
                }
            }
        }
    }
}