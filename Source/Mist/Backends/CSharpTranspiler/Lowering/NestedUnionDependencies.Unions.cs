using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The parts of a union whose generated struct has no place in C# that every use of the union reaches. No class can name all
/// of the parts, or a member open to derived classes exposes a struct that a part confines to the assembly. A part of a .NET
/// class cannot be widened, so the parts beside it are.
/// </summary>
internal sealed partial class NestedUnionDependencies
{
    private IEnumerable<IMistType> UnreachedParts(ProgramModelClass model, Lazy<ILookup<MistType?, SourceRoot>> bodies)
    {
        var apart = new Dictionary<string, List<IMistType>>(StringComparer.Ordinal);
        var mixed = new Dictionary<string, List<IMistType>>(StringComparer.Ordinal);
        foreach(var union in model.TypeInterner.UnionTypes.Where(union => !CSharpEmitterV2.IsOpen(union) && NamesRestricted(union)))
        {
            var parts = Named(union).ToList();
            var restricted = parts.Where(part => IsRestricted(part) && !IsRespelled(part) && !GrantsAssemblyAccess(part)).ToList();
            var sites = restricted.Select(EmittedSite).OfType<CarrierVisibility.Site>().ToList();
            var isProtected = restricted.Where(part => EmittedSite(part) is { Access: Accessibility.Protected } && CanWiden(part)).ToList();
            if(sites.Count > 0 && !sites.Exists(site => sites.TrueForAll(other => site.CanName(other, other.Access))))
            {
                if(restricted.Exists(IsAmbient))
                {
                    apart[union.FullyQualifiedName] = restricted.FindAll(CanWiden);
                }
                else
                {
                    foreach(var part in isProtected)
                    {
                        yield return part;
                    }
                }
            }
            else if(parts.Exists(part => Spell(part).Access == Accessibility.Internal && isProtected.Exists(other => !Admits(part, Accessibility.Protected, [.. Places(other).Skip(1)]))))
            {
                mixed[union.FullyQualifiedName] = isProtected;
            }
        }

        foreach(var type in apart.Count == 0 && mixed.Count == 0 ? [] : SourceTypes.Of(model).OfType<MemberType>())
        {
            foreach(var (places, receiver) in Sites(type))
            {
                var exposed = mixed.Count == 0 ? [] : unions(NestedUnionPlacement.SignatureTypes(type, exposedOnly: true), receiver).SelectMany(name => mixed.GetValueOrDefault(name, []));
                var written = apart.Count == 0 ? [] : unions(NestedUnionPlacement.SignatureTypes(type, exposedOnly: false), receiver)
                    .Concat(bodies.Value[type].SelectMany(root => BodyTypes(root, receiver)).SelectMany(Unions).Select(union => union.FullyQualifiedName))
                    .Where(apart.ContainsKey).Distinct(StringComparer.Ordinal).SelectMany(name => apart[name])
                    .Where(part => !places.Exists(place => Definition(place) is ClassType { BaseType: { } parent } && IsAmbient(parent) && Reaches(places.SkipWhile(inner => inner != place), part)));
                foreach(var part in exposed.Concat(written))
                {
                    yield return part;
                }
            }
        }

        static IEnumerable<string> unions(IEnumerable<IMistType> signature, TypeSubstitution receiver)
        {
            return signature.Select(type => receiver.Apply(type, interner: null)).SelectMany(Unions).Select(union => union.FullyQualifiedName);
        }
    }

    internal static IEnumerable<UnionType> Unions(IMistType type)
    {
        type = BodyEmitter.Unaliased(type);
        return CarrierVisibility.Parts(type).SelectMany(Unions).Concat(type is UnionType union ? [union] : []);
    }

    private static bool IsAmbient(IMistType type)
    {
        return Definition(type) is DeclaredType { Assembly.Kind: MistAssemblyKind.Ambient };
    }
}