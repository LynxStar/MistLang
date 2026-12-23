using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Whether a declaration's emitted members write a construction. The interner holds every type the binder met,
/// so it also holds those named only by an alias or by a copied member no closing reaches, which no C# spells.
/// </summary>
internal sealed class EmittedMentions(ProgramModelClass model, Func<object, bool> isEmitted)
{
    private readonly Lazy<ILookup<MistType?, SourceRoot>> bodies = new(() => SourceBodies.Of(model).ToLookup(root => root.Owner));

    private readonly Dictionary<MemberType, List<(Method? Writer, HashSet<string> Names)>> written = [];

    public bool Writes(MemberType declaration, ConstructedType construction)
    {
        return isEmitted(declaration)
            && (WrittenBy(declaration).Exists(entry => (entry.Writer is null || isEmitted(entry.Writer)) && entry.Names.Contains(construction.FullyQualifiedName))
                || declaration.NestedTypes.OfType<MemberType>().Any(nested => Writes(nested, construction)));
    }

    private List<(Method? Writer, HashSet<string> Names)> WrittenBy(MemberType declaration)
    {
        if(!written.TryGetValue(declaration, out var entries))
        {
            entries = [.. Types(declaration).GroupBy(entry => entry.Writer, entry => entry.Type)
                .Select(group => (group.Key, group.SelectMany(SlotSensitivity.Constructed).Select(type => type.FullyQualifiedName).ToHashSet(StringComparer.Ordinal)))];
            written.Add(declaration, entries);
        }

        return entries;
    }

    private IEnumerable<(Method? Writer, IMistType Type)> Types(MemberType declaration)
    {
        var state = declaration.PropertiesList.Select(property => property.Type)
            .Concat(declaration.IndexersList.SelectMany(indexer => indexer.ParametersList.Select(parameter => parameter.Type).Append(indexer.Type)))
            .Concat(declaration.NestedTypes.OfType<Newtype>().Select(newtype => newtype.SourceType).OfType<IMistType>())
            .Concat(declaration.BaseAbstractTypes);

        if(declaration is ConcreteType concrete)
        {
            state = state.Concat(concrete.FieldsList.Select(field => field.Type)).Concat(concrete.BaseType is { } basis ? [basis] : []);
        }

        return state.Select(type => ((Method?)null, type))
            .Concat(declaration.EnumerateDelegates().SelectMany(method => MethodEmitter.SignatureTypes(method).Select(type => ((Method?)method, type))))
            .Concat(bodies.Value[declaration].SelectMany(root => BodyWalker.DescendantsAndSelf(root.Root)
                .SelectMany(NestedUnionDependencies.NamedTypes).Select(type => (root.Member as Method, type))));
    }
}