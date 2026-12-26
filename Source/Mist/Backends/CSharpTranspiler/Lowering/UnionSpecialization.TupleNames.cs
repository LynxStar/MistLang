using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Closings that differ only in tuple element names are one type (assembly-type-provider 7.7), so they share the copy
/// closed over the unnamed tuples. C# finds none of those names in it, and an element is then read by its position. A
/// closing the program spells one way keeps the names it is written with. The model is planned more than once and each plan
/// reads every closing it holds, so an unnamed closing enters the model only where it is a copy, and is otherwise built apart.
/// </summary>
internal sealed partial class UnionSpecialization
{
    private readonly IReadOnlyDictionary<(IMistType Definition, string Name), ConstructedType> unnamedCopies;

    public static bool SharesTupleSpellings()
    {
        return active is { unnamedCopies.Count: > 0 };
    }

    public static TypeSubstitution Shared(TypeSubstitution closing)
    {
        return !SharesTupleSpellings() ? closing
            : closing.Bindings.Keys.Select(parameter => parameter.DeclaringType).OfType<AbstractType>().Distinct().ToList()
                .Aggregate(closing, (each, definition) => Shared(definition, each));
    }

    private static TypeSubstitution Shared(AbstractType definition, TypeSubstitution closing)
    {
        var named = new ConstructedType(definition, definition.TypeParametersList.ConvertAll(parameter => TypeNameEmitter.Closed(closing.Apply(parameter, interner: null))));
        return Shared(named) is var unnamed && ReferenceEquals(unnamed, named) ? closing
            : closing.Extend(TypeSubstitution.ForParameters(definition.TypeParametersList, unnamed.TypeArguments));
    }

    private static ConstructedType Shared(ConstructedType instance)
    {
        return active is { unnamedCopies.Count: > 0 } plan ? plan.unnamedCopies.GetValueOrDefault((instance.Definition, SpelledName(instance)), instance) : instance;
    }

    private static IReadOnlyList<IMistType> Unnamed(IReadOnlyList<IMistType> arguments)
    {
        return SharedCopies.Unnamed(arguments, new TypeInterner()) ?? arguments;
    }

    private sealed class SharedCopies(TypeInterner interner)
    {
        private readonly TypeInterner apart = new();
        private readonly Dictionary<(IMistType Definition, string Name), string> spellings = [];

        public Dictionary<(IMistType Definition, string Name), ConstructedType> Copies { get; } = [];

        public List<ConstructedType> Admitted(ConstructedType closing, IReadOnlyList<ConstructedType> admitted)
        {
            var (definition, name, spelling) = (closing.Definition, UnnamedName(closing), SpelledName(closing));
            if(spellings.TryAdd((definition, name), spelling) || (spellings[(definition, name)] == spelling && !Copies.ContainsKey((definition, spelling))))
            {
                return [];
            }

            var alike = admitted.Where(each => SpelledName(each) != name && UnnamedName(each) == name).ToList();
            alike.ForEach(each => Copies[(definition, SpelledName(each))] = Unnamed(each, interner));
            return alike.ConvertAll(each => Unnamed(each, interner));
        }

        private string UnnamedName(ConstructedType closing)
        {
            return SpelledName(Unnamed(closing, apart));
        }

        private static ConstructedType Unnamed(ConstructedType closing, TypeInterner interner)
        {
            return Unnamed(closing.TypeArguments, interner) is { } arguments
                ? interner.GetOrCreateConstructedType(closing.Definition, arguments, closing.Enclosing, closing.ClrNonVectorArrayRank) : closing;
        }

        public static IMistType[]? Unnamed(IReadOnlyList<IMistType> parts, TypeInterner interner)
        {
            IMistType[] unnamed = [.. parts.Select(part => Unnamed(part, interner))];
            return unnamed.SequenceEqual(parts, ReferenceEqualityComparer.Instance) ? null : unnamed;
        }

        private static IMistType Unnamed(IMistType type, TypeInterner interner)
        {
            return type switch
            {
                NamedTupleType named => Unnamed(named.Underlying, interner),
                TupleType tuple when Unnamed(tuple.ElementTypes, interner) is { } elements => interner.GetOrCreateTupleType(elements),
                ConstructedType constructed => Unnamed(constructed, interner),
                UnionType union when Unnamed(union.Constituents, interner) is { } constituents => interner.GetOrCreateUnionType(constituents),
                QualifiedType qualified when Unnamed([qualified.ReferentType], interner) is [var referent] => interner.GetOrCreateQualifiedType(referent, qualified.Ownership),
                LiftedType { Value: TypePackValue pack } lifted when Unnamed(pack.Elements, interner) is { } elements => interner.LiftPack(lifted.Type, new TypePackValue(elements)),
                FunctionType function when Unnamed([function.ReturnType, .. function.ParameterTypes], interner) is [var result, .. var parameters]
                    => interner.GetOrCreateFunctionType(parameters, result, function.IsPure, function.ClrDelegateType),
                _ => type,
            };
        }
    }
}