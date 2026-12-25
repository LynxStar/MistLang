using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The declarations whose nominal base is written once per closing of their ordinary parameters. One C# generic
/// serves every closing until a member it forwards writes a type that has no spelling over an open parameter, which
/// is what <see cref="UnionSpecialization"/> copies a declaration for; the base is then copied the same way, under
/// the ordinary arguments its closings are named with.
/// </summary>
internal sealed partial class SlotBases
{
    internal static IReadOnlyDictionary<MemberType, IReadOnlyList<ConstructedType>> Separate(
        TypeInterner interner, IReadOnlyDictionary<MemberType, IReadOnlyList<Forwarded>> forwarded)
    {
        var separate = new Dictionary<MemberType, IReadOnlyList<ConstructedType>>(ReferenceEqualityComparer.Instance);

        foreach(var (definition, forwards) in forwarded)
        {
            if(!UnionSpecialization.Specializes(definition) || Erases(definition) || definition.TypeParametersList.TrueForAll(parameter => parameter.IsDependent))
            {
                continue;
            }

            var signatures = forwards.SelectMany(forward => OpenSignature(definition, forward))
                .Select(type => BaseMembers.Unknown(definition).Apply(type, interner: null)).ToList();
            var closings = UnionSpecialization.InstancesOf(definition)
                .Concat(interner.ConstructedTypes.Where(type => ReferenceEquals(type.Definition, definition) && Asked(type) is not null))
                .Where(type => UnionSpecialization.IsClosed(Ordinary(type)))
                .DistinctBy(SeparateName, StringComparer.Ordinal)
                .ToList();

            if(!signatures.Exists(type => HasNoOpenSpelling(type, closings)))
            {
                continue;
            }

            foreach(var closing in closings)
            {
                var substitution = OverOrdinary(closing);

                foreach(var type in signatures)
                {
                    _ = substitution.Apply(type, interner);
                }
            }

            separate.Add(definition, closings);
        }

        return separate;
    }

    public static IReadOnlyList<ConstructedType> Separate(MemberType definition)
    {
        return current?.separate.GetValueOrDefault(definition) ?? [];
    }

    public static TypeSubstitution OverOrdinary(ConstructedType closing)
    {
        var ordinary = ((MemberType)closing.Definition).TypeParametersList.Where(parameter => !parameter.IsDependent).ToList();
        return TypeSubstitution.ForParameters(ordinary, Ordinary(closing));
    }

    private static List<IMistType> Ordinary(ConstructedType closing)
    {
        var parameters = ((MemberType)closing.Definition).TypeParametersList;
        return [.. closing.TypeArguments.Where((_, ordinal) => !parameters[ordinal].IsDependent)];
    }

    private static string SeparateName(ConstructedType closing)
    {
        return UnionSpecialization.Name(Name((MemberType)closing.Definition), [.. Ordinary(closing).Select(TypeNameEmitter.Closed)]);
    }

    private static bool HasNoOpenSpelling(IMistType type, List<ConstructedType> closings)
    {
        if(TypeParameterReach.Carried(type).Count == 0)
        {
            return false;
        }

        return type switch
        {
            UnionType union when OptionalUnion.InnerType(union) is { } inner => inner is TypeParameter parameter
                ? closings.Exists(closing => TypeNameEmitter.IsValueKind(OverOrdinary(closing).Apply(parameter, interner: null)))
                : HasNoOpenSpelling(inner, closings),
            UnionType => true,
            ConstructedType constructed when UnionSpecialization.Specializes(constructed.Definition) => true,
            _ => Declarations.Parts(type).Any(part => HasNoOpenSpelling(part, closings)),
        };
    }
}