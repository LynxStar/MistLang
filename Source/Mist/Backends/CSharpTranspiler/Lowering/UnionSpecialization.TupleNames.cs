using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Closings that differ only in tuple element names are one type (assembly-type-provider 7.7), so they share the copy
/// closed over the unnamed tuples. C# finds none of those names in it, and an element is then read by its position. A
/// closing the program spells one way keeps the names it is written with.
/// </summary>
internal sealed partial class UnionSpecialization
{
    private readonly IReadOnlyDictionary<(IMistType Definition, string Name), ConstructedType> unnamedCopies;

    public static bool SharesTupleSpellings()
    {
        return active is { unnamedCopies.Count: > 0 };
    }

    public static TypeSubstitution Shared(AbstractType definition, TypeSubstitution closing)
    {
        if(!SharesTupleSpellings() || definition.TypeParametersList.Count == 0)
        {
            return closing;
        }

        var named = new ConstructedType(definition, definition.TypeParametersList.ConvertAll(parameter => TypeNameEmitter.Closed(closing.Apply(parameter, interner: null))));
        return Shared(named) is var unnamed && ReferenceEquals(unnamed, named) ? closing
            : closing.Extend(TypeSubstitution.ForParameters(definition.TypeParametersList, unnamed.TypeArguments));
    }

    private static ConstructedType Shared(ConstructedType instance)
    {
        return active is { unnamedCopies.Count: > 0 } plan ? plan.unnamedCopies.GetValueOrDefault((instance.Definition, SpelledName(instance)), instance) : instance;
    }

    private sealed class SharedCopies(TypeInterner interner)
    {
        private readonly Dictionary<(IMistType Definition, string Name), string> spellings = [];

        public Dictionary<(IMistType Definition, string Name), ConstructedType> Copies { get; } = [];

        public List<ConstructedType> Admitted(ConstructedType closing, IReadOnlyList<ConstructedType> admitted)
        {
            var (definition, name, spelling) = (closing.Definition, SpelledName(Unnamed(closing)), SpelledName(closing));
            if(spellings.TryAdd((definition, name), spelling) || (spellings[(definition, name)] == spelling && !Copies.ContainsKey((definition, spelling))))
            {
                return [];
            }

            var alike = admitted.Where(each => SpelledName(each) != name && SpelledName(Unnamed(each)) == name).ToList();
            alike.ForEach(each => Copies[(definition, SpelledName(each))] = Unnamed(each));
            return alike.ConvertAll(Unnamed);
        }

        private ConstructedType Unnamed(ConstructedType closing)
        {
            return Unnamed(closing.TypeArguments) is { } arguments
                ? interner.GetOrCreateConstructedType(closing.Definition, arguments, closing.Enclosing, closing.ClrNonVectorArrayRank) : closing;
        }

        private IMistType[]? Unnamed(IReadOnlyList<IMistType> parts)
        {
            IMistType[] unnamed = [.. parts.Select(Unnamed)];
            return unnamed.SequenceEqual(parts, ReferenceEqualityComparer.Instance) ? null : unnamed;
        }

        private IMistType Unnamed(IMistType type)
        {
            return type switch
            {
                NamedTupleType named => Unnamed(named.Underlying),
                TupleType tuple when Unnamed(tuple.ElementTypes) is { } elements => interner.GetOrCreateTupleType(elements),
                ConstructedType constructed => Unnamed(constructed),
                UnionType union when Unnamed(union.Constituents) is { } constituents => interner.GetOrCreateUnionType(constituents),
                QualifiedType qualified when Unnamed([qualified.ReferentType]) is [var referent] => interner.GetOrCreateQualifiedType(referent, qualified.Ownership),
                LiftedType { Value: TypePackValue pack } lifted when Unnamed(pack.Elements) is { } elements => interner.LiftPack(lifted.Type, new TypePackValue(elements)),
                FunctionType function when Unnamed([function.ReturnType, .. function.ParameterTypes]) is [var result, .. var parameters]
                    => interner.GetOrCreateFunctionType(parameters, result, function.IsPure, function.ClrDelegateType),
                _ => type,
            };
        }
    }
}