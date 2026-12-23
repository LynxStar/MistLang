using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The parts of a union whose generated struct has no place in C# that every use of the union reaches. A member open to
/// derived classes exposes a struct that a part confines to the assembly.
/// </summary>
internal sealed partial class NestedUnionDependencies
{
    private IEnumerable<IMistType> UnreachedParts(ProgramModelClass model)
    {
        var mixed = new Dictionary<string, List<IMistType>>(StringComparer.Ordinal);
        foreach(var union in model.TypeInterner.UnionTypes.Where(union => !CSharpEmitterV2.IsOpen(union) && NamesRestricted(union)))
        {
            var parts = Named(union).ToList();
            var restricted = parts.Where(part => IsRestricted(part) && !IsRespelled(part) && !GrantsAssemblyAccess(part)).ToList();
            var isProtected = restricted.Where(part => EmittedSite(part) is { Access: Accessibility.Protected } && CanWiden(part)).ToList();
            if(parts.Exists(part => Spell(part).Access == Accessibility.Internal && isProtected.Exists(other => !Admits(part, Accessibility.Protected, [.. Places(other).Skip(1)]))))
            {
                mixed[union.FullyQualifiedName] = isProtected;
            }
        }

        foreach(var type in mixed.Count == 0 ? [] : SourceTypes.Of(model).OfType<MemberType>())
        {
            foreach(var (_, receiver) in Sites(type))
            {
                var exposed = unions(NestedUnionPlacement.SignatureTypes(type, exposedOnly: true), receiver).SelectMany(name => mixed.GetValueOrDefault(name, []));
                foreach(var part in exposed)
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

    private static IEnumerable<UnionType> Unions(IMistType type)
    {
        type = BodyEmitter.Unaliased(type);
        return CarrierVisibility.Parts(type).SelectMany(Unions).Concat(type is UnionType union ? [union] : []);
    }
}