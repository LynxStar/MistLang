using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider;

/// <summary>
/// The types a range indexer could be projected onto: those declaring or inheriting a <c>Slice</c>. It is found from
/// the metadata, because asking the types themselves would read the members of all of them.
/// </summary>
internal static class RangeSlices
{
    public static IReadOnlyList<MemberType> Reaching(
        Dictionary<string, DeclaredType> shells, Dictionary<string, Type> clrTypes, ClrMetadataRows metadata)
    {
        var declaring = new Dictionary<Module, HashSet<int>?>();
        var reached = new Dictionary<MemberType, bool>(ReferenceEqualityComparer.Instance);
        var members = new List<MemberType>();

        foreach(var (name, clrType) in clrTypes)
        {
            if(shells[name] is not MemberType member)
            {
                continue;
            }

            if(!declaring.TryGetValue(clrType.Module, out var tokens))
            {
                tokens = Declaring(metadata.Reader(clrType.Module));
                declaring[clrType.Module] = tokens;
            }

            members.Add(member);

            if(tokens is null || tokens.Contains(clrType.MetadataToken))
            {
                reached[member] = true;
            }
        }

        return members.FindAll(member => Reaches(member, reached));
    }

    private static HashSet<int>? Declaring(MetadataReader? reader)
    {
        return reader?.MethodDefinitions.Select(reader.GetMethodDefinition)
            .Where(method => reader.StringComparer.Equals(method.Name, "Slice"))
            .Select(method => MetadataTokens.GetToken(method.GetDeclaringType()))
            .ToHashSet();
    }

    private static bool Reaches(MemberType type, Dictionary<MemberType, bool> reached)
    {
        if(!reached.TryGetValue(type, out var known))
        {
            reached[type] = false;
            IEnumerable<IMistType?> bases = type is ConcreteType { BaseType: { } inherited } ? [inherited, .. type.BaseAbstractTypes] : type.BaseAbstractTypes;
            known = bases.Any(each => (each is ConstructedType constructed ? constructed.Definition : each) is MemberType declaring && Reaches(declaring, reached));
            reached[type] = known;
        }

        return known;
    }
}