using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Whether a declaration's emitted members write a construction. The interner holds every type the binder met,
/// so it also holds those named only by an alias or by a copied member no closing reaches, which no C# spells. A copy
/// is closed over its own type parameters, so C# restates none of their constraints.
/// </summary>
internal sealed class EmittedMentions(ProgramModelClass model, Func<object, int?> copies)
{
    private readonly Lazy<ILookup<MistType?, SourceRoot>> bodies = new(() => StaticDefaults.Bodies(model).ToLookup(root => root.Owner));

    private readonly Dictionary<MemberType, List<(Method? Writer, HashSet<string> Names)>> written = [];

    public bool Writes(MemberType declaration, ConstructedType construction)
    {
        return IsEmitted(declaration)
            && (WrittenBy(declaration).Exists(entry => (entry.Writer is null || IsEmitted(entry.Writer)) && entry.Names.Contains(construction.FullyQualifiedName))
                || declaration.NestedTypes.OfType<MemberType>().Any(nested => Writes(nested, construction)));
    }

    private bool IsEmitted(object declaration)
    {
        return copies(declaration) is not 0;
    }

    private List<TypeParameter> Declared(IHasTypeParameters declaration)
    {
        return copies(declaration) is null ? declaration.TypeParametersList : [];
    }

    private List<(Method? Writer, HashSet<string> Names)> WrittenBy(MemberType declaration)
    {
        if(!written.TryGetValue(declaration, out var entries))
        {
            entries = [.. Types(declaration).GroupBy(entry => entry.Writer, entry => entry.Type)
                .Select(group => (group.Key, group.SelectMany(type => Names(type, [])).ToHashSet(StringComparer.Ordinal)))];
            written.Add(declaration, entries);
        }

        return entries;
    }

    private IEnumerable<string> Names(IMistType type, IReadOnlyList<TypeSlot> erasing)
    {
        foreach(var constructed in SlotSensitivity.Constructed(type))
        {
            yield return constructed.FullyQualifiedName;
        }

        foreach(var (slot, applied) in ParameterizedSlots(type).Where(entry => !erasing.Contains(entry.Slot)))
        {
            foreach(var name in SlotLift.Erased(applied) is { } bound ? Names(bound, [.. erasing, slot]) : [])
            {
                yield return name;
            }
        }
    }

    private IEnumerable<(TypeSlot Slot, IMistType Applied)> ParameterizedSlots(IMistType type)
    {
        return SlotSensitivity.Constructed(type).Where(constructed => constructed.Definition is TypeSlot)
            .Select(constructed => ((TypeSlot)constructed.Definition, (IMistType)constructed))
            .Concat(TypeParameterReach.Collect(type).OfType<AssociatedType>()
                .Where(slot => copies((object?)slot.Receiver.DeclaringMethod ?? slot.Receiver.DeclaringType ?? slot.Receiver) is null)
                .Select(slot => (slot.Slot, (IMistType)slot)));
    }

    private IEnumerable<(Method? Writer, IMistType Type)> Types(MemberType declaration)
    {
        var state = declaration.PropertiesList.Select(property => property.Type)
            .Concat(declaration.IndexersList.SelectMany(indexer => indexer.ParametersList.Select(parameter => parameter.Type).Append(indexer.Type)))
            .Concat(declaration.NestedTypes.OfType<Newtype>().Select(newtype => newtype.SourceType).OfType<IMistType>())
            .Concat(SlotLift.Reached(declaration).SelectMany(reached => SlotLift.Base(reached, declaration) is { } filled ? [reached, filled] : new[] { reached }))
            .Concat(ConstraintEmitter.Types(Declared(declaration).Concat(SlotLift.Lifted(declaration))));

        if(declaration is ConcreteType concrete)
        {
            state = state.Concat(concrete.FieldsList.Select(field => field.Type)).Concat(concrete.BaseType is { } basis ? [basis] : []);
        }

        return state.Select(type => ((Method?)null, type))
            .Concat(declaration.EnumerateDelegates().SelectMany(method => MethodEmitter.SignatureTypes(method, Declared(method)).Select(type => ((Method?)method, type))))
            .Concat(bodies.Value[declaration].SelectMany(root => BodyWalker.DescendantsAndSelf(root.Root)
                .SelectMany(NestedUnionDependencies.NamedTypes).Select(type => (root.Member as Method, type))));
    }
}