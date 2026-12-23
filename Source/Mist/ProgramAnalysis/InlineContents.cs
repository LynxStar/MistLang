using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The struct definitions and type parameters a value of a type stores inside itself. Each definition is
/// solved in its open form and a construction maps that answer through its arguments: expanding the
/// constructions instead would never end for a struct that stores a larger construction of itself.
/// </summary>
internal sealed class InlineContents
{
    private readonly Dictionary<StructType, HashSet<IMistType>> known = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<StructType, List<IMistType>> stored = new(ReferenceEqualityComparer.Instance);
    private readonly IReadOnlySet<(StructType Owner, string? Slot)> excluded;

    public InlineContents(IEnumerable<StructType> definitions, IReadOnlySet<(StructType Owner, string? Slot)> excluded)
    {
        this.excluded = excluded;
        foreach(var definition in definitions)
        {
            _ = ContentsOf(definition);
        }

        bool settled;
        do
        {
            settled = true;
            foreach(var (definition, contents) in known.Reverse().ToArray())
            {
                settled &= !Extend(definition, contents);
            }
        }
        while(!settled);
    }

    public bool IsCyclic(StructType definition)
    {
        return ContentsOf(definition).Contains(definition);
    }

    public bool Holds(IMistType type, StructType definition)
    {
        var found = new HashSet<IMistType>(ReferenceEqualityComparer.Instance);
        Collect(type, found);
        return found.Contains(definition);
    }

    private HashSet<IMistType> ContentsOf(StructType definition)
    {
        if(!known.TryGetValue(definition, out var contents))
        {
            known.Add(definition, contents = new(ReferenceEqualityComparer.Instance));
            var layout = ValueStorage.Describe(definition);
            var held = layout.Fields.Where(slot => !excluded.Contains((definition, slot.Name))).Select(slot => slot.Type).ToList();
            if(layout.BaseType is { } inherited && !excluded.Contains((definition, null)))
            {
                held.Add(inherited);
            }

            stored.Add(definition, held);
            _ = Extend(definition, contents);
        }

        return contents;
    }

    private bool Extend(StructType definition, HashSet<IMistType> contents)
    {
        var before = contents.Count;
        foreach(var type in stored[definition])
        {
            Collect(type, contents);
        }

        return contents.Count != before;
    }

    private void Collect(IMistType type, HashSet<IMistType> found)
    {
        switch(type)
        {
            case AssociatedType:
                break;
            case TypeParameter:
                _ = found.Add(type);
                break;
            case StructType definition:
                CollectFrom(definition, TypeSubstitution.Empty, found);
                break;
            case ConstructedType { Definition: StructType definition } constructed:
                CollectFrom(definition, TypeSubstitution.ForReceiver(constructed), found);
                break;
            default:
                foreach(var part in PartsOf(type))
                {
                    Collect(part, found);
                }

                break;
        }
    }

    private void CollectFrom(StructType definition, TypeSubstitution arguments, HashSet<IMistType> found)
    {
        _ = found.Add(definition);
        foreach(var content in ContentsOf(definition).ToArray())
        {
            var closed = content is TypeParameter ? arguments.Apply(content, interner: null) : content;
            if(ReferenceEquals(closed, content))
            {
                _ = found.Add(content);
            }
            else
            {
                Collect(closed, found);
            }
        }
    }

    private static IEnumerable<IMistType> PartsOf(IMistType type)
    {
        return type switch
        {
            UnionType => OptionalUnion.InnerType(type) is { } inner ? [inner] : [],
            QualifiedType qualified => [qualified.ReferentType],
            RefinedType refined => [refined.BaseType],
            SpreadType spread => [spread.Operand],
            ITupleType tuple => tuple.ElementTypes,
            LiftedType { Value: TypePackValue pack } => pack.Elements,
            TypeAlias { AliasedType: { } aliased } => [aliased],
            ConstructedType { Definition: TypeAlias { AliasedType: not null } } alias => [AliasTransparency.Expand(alias, interner: null)],
            _ => [],
        };
    }
}