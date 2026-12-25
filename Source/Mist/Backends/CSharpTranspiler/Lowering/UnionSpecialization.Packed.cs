using Mist.ProgramAnalysis.Packed;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    internal static IEnumerable<MemberType> PackedDeclarations(IEnumerable<MemberType> declarations, IEnumerable<ConstructedType>? closings = null)
    {
        var declared = declarations.ToArray();
        var reached = new List<MemberType>();
        var seen = new HashSet<MemberType>();
        foreach(var type in declared.Where(type => type.PackedRegions.Count > 0))
        {
            Visit(type);
        }

        foreach(var type in declared.Cast<IMistType>().Concat(closings ?? []))
        {
            if(Declaration(type) is not StructType { PackedRegions.Count: > 0 } owner)
            {
                continue;
            }

            foreach(var region in owner.PackedRegions)
            {
                foreach(var part in PackedLayout.Region(type, region).Parts)
                {
                    Walk(part.Shape);
                }
            }
        }

        return reached;

        void Walk(PackedShape shape)
        {
            if(Declaration(shape.Type) is StructType { Assembly.HasMistSource: true } structure)
            {
                Visit(structure);
            }

            foreach(var part in shape.Parts ?? [])
            {
                Walk(part.Shape);
            }
        }

        void Visit(MemberType type)
        {
            if(type.TypeParametersList.Count == 0 && TypeParameterReach.Around(type.DeclaringType).Count == 0)
            {
                return;
            }

            if(seen.Add(type))
            {
                reached.Add(type);
            }

            for(var enclosing = type.DeclaringType; enclosing is MemberType owner; enclosing = owner.DeclaringType)
            {
                if(owner.TypeParametersList.Count > 0 && seen.Add(owner))
                {
                    reached.Add(owner);
                }
            }
        }
    }

    private static IMistType Declaration(IMistType type)
    {
        var bare = PackedStorage.Unwrap(type);
        return (bare as ConstructedType)?.Definition ?? bare;
    }
}