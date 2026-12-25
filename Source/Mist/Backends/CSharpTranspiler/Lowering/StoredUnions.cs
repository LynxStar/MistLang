using System.Runtime.CompilerServices;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The unions only the fields of a type the CLR stores write (<see cref="EmittedSources"/>). Closing such a type interns
/// them beside the program's own, and no emitted code names one, so neither a carrier nor a copy per closing is owed to it.
/// </summary>
internal sealed class StoredUnions
{
    private readonly HashSet<string> made;
    private readonly HashSet<string> written = new(StringComparer.Ordinal);
    private readonly bool closesOptionals;

    public StoredUnions(ProgramModelClass model)
    {
        made = [.. model.TypeInterner.ConstructedTypes.Where(closing => EmittedSources.IsStored(closing.Definition as MistType)).ToList().SelectMany(Fields).Select(Key)];
        if(made.Count == 0)
        {
            return;
        }

        var seen = new HashSet<IMistType>(ReferenceEqualityComparer.Instance);
        foreach(var union in Mentioned(model).SelectMany(type => Unions(type, seen)))
        {
            _ = written.Add(Key(union));
            closesOptionals |= OptionalUnion.InnerType(union) is { } inner && TypeParameterReach.Collect(inner).Count > 0;
        }
    }

    public bool Holds(UnionType union)
    {
        return made.Contains(Key(union)) && !written.Contains(Key(union)) && (!closesOptionals || TypeParameterReach.Collect(union).Count > 0);
    }

    private static IEnumerable<UnionType> Fields(ConstructedType closing)
    {
        var substitution = TypeSubstitution.ForReceiver(closing);
        var seen = new HashSet<IMistType>(ReferenceEqualityComparer.Instance);
        return ((closing.Definition as ConcreteType)?.FieldsList ?? []).SelectMany(field => Unions(substitution.Apply(field.Type, interner: null), seen)).ToList();
    }

    private static IEnumerable<IMistType> Mentioned(ProgramModelClass model)
    {
        var declared = EmittedSources.Types(model).SelectMany(Declared);
        var extended = SourceTypes.ExtensionsOf(model).SelectMany(block => block.MethodsList.SelectMany(MethodEmitter.SignatureTypes)
            .Concat(block.PropertiesList.Select(property => property.Type)).Append(block.ResolvedReceiverType).OfType<IMistType>());
        var named = EmittedSources.Bodies(model).SelectMany(root => BodyWalker.DescendantsAndSelf(root.Root)).SelectMany(NestedUnionDependencies.NamedTypes);
        return declared.Concat(extended).Concat(named);
    }

    private static IEnumerable<IMistType> Declared(MistType type)
    {
        if(type is not MemberType member)
        {
            return type switch
            {
                Newtype { SourceType: { } source } => [source],
                _ => [],
            };
        }

        return member.PropertiesList.Select(property => property.Type)
            .Concat(member.IndexersList.SelectMany(indexer => indexer.ParametersList.Select(parameter => parameter.Type).Append(indexer.Type)))
            .Concat(member.EnumerateDelegates().SelectMany(MethodEmitter.SignatureTypes))
            .Concat(member.BaseAbstractTypes)
            .Concat(ConstraintEmitter.Types(member.TypeParametersList))
            .Concat(member is ConcreteType concrete ? concrete.FieldsList.Select(field => field.Type).Concat(concrete.BaseType is { } parent ? [parent] : []) : []);
    }

    private static IEnumerable<UnionType> Unions(IMistType type, HashSet<IMistType> seen)
    {
        var written = BodyEmitter.Unaliased(type);
        if(!seen.Add(written))
        {
            yield break;
        }

        if(written is UnionType union)
        {
            yield return union;
        }

        var parts = written switch
        {
            IQualifiedType qualified => [qualified.ReferentType],
            ConstructedType { Enclosing: { } enclosing } closing => CarrierVisibility.Parts(closing).Append(enclosing),
            _ => CarrierVisibility.Parts(written),
        };
        foreach(var found in parts.SelectMany(part => Unions(part, seen)))
        {
            yield return found;
        }
    }

    private static string Key(UnionType union)
    {
        return $"{union.FullyQualifiedName}|{string.Join(',', TypeParameterReach.Collect(union).Select(parameter => RuntimeHelpers.GetHashCode(TypeParameterReach.Declared(parameter))))}";
    }
}