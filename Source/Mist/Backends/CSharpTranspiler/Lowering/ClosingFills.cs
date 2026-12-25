using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// What closes a declaration's own type parameters, with what the same use closes those of the declarations around it. A
/// parameter around it that the use leaves alone, as an unqualified call does, stands for itself. A call through an
/// abstract closes the slot and not the type that answers it, so <see cref="Ties"/> holds what the two agree on: each
/// parameter of the abstract is what the answering type implements it with. The interner also holds closings that later
/// stages derived, so <see cref="IsWritten"/> tells the ones a use in source writes.
/// </summary>
internal sealed record ClosingFill(IReadOnlyList<TypeParameter> Own, IReadOnlyList<TypeParameter> Parameters, IReadOnlyList<IMistType> Arguments)
{
    public TypeParameter Owner => Own[0];

    public IReadOnlyList<(TypeParameter Slot, IMistType Implemented)> Ties { get; init; } = [];

    public bool IsWritten { get; init; } = true;

    public IEnumerable<IMistType> Sources => Arguments.Concat(Ties.SelectMany(tie => new[] { tie.Slot, tie.Implemented }));

    public bool Nests { get; } = Arguments.Any(argument => argument is not TypeParameter && TypeParameterReach.Spelled(argument).Count > 0);
}

internal static class ClosingFills
{
    public static IEnumerable<ClosingFill> Of(ProgramModelClass model)
    {
        var calls = model.ConstructorConstraintClosures.MemberClosings.Where(closing => closing.Target is MemberScope { TypeParameters.Count: > 0 })
            .SelectMany(closing => Create(((MemberScope)closing.Target).TypeParameters, Around(closing.Target), closing.Substitution))
            .ToList();
        var called = calls.Select(fill => fill.Owner).ToHashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        var roots = StaticDefaults.Bodies(model).Select(root => root.Root).ToList();
        var written = Written(model);
        var types = model.TypeInterner.ConstructedTypes.Where(constructed => constructed.Definition is IHasTypeParameters)
            .SelectMany(constructed => Create(((IHasTypeParameters)constructed.Definition).TypeParametersList,
                TypeParameterReach.Around((constructed.Definition as MistType)?.DeclaringType), TypeSubstitution.ForReceiver(constructed))
                .Select(fill => fill with { IsWritten = written.Contains(constructed.FullyQualifiedName) }));
        var others = SlotSensitivity.Closings(model, roots)
            .Where(closing => closing.Definition is not MistType && closing.Definition.TypeParametersList is [var first, ..] && !called.Contains(first))
            .SelectMany(closing => Create(closing.Definition.TypeParametersList, TypeParameterReach.Around((closing.Definition as Method)?.DeclaringType),
                TypeSubstitution.ForParameters(closing.Definition.TypeParametersList, closing.Arguments)));

        return calls.Concat(types).Concat(others)
            .Concat(SlotRoutes.ClosedAnswers(model, slot => slot.TypeParametersList.Count > 0).SelectMany(answer => Answer(answer.Slot, answer.Answer, answer.Closing)));
    }

    public static HashSet<string> Written(ProgramModelClass model)
    {
        return model.ConstructorConstraintClosures.TypeClosings.Where(closing => closing.Definition is MemberType or TypeAlias)
            .Select(closing => closing.Resolve(interner: null)).OfType<IMistType>()
            .SelectMany(SlotSensitivity.Constructed).Select(constructed => constructed.FullyQualifiedName).ToHashSet(StringComparer.Ordinal);
    }

    private static IEnumerable<ClosingFill> Answer(Method slot, ConformanceAnswers.MethodAnswer answer, TypeSubstitution closing)
    {
        var around = TypeParameterReach.Around(answer.Member.DeclaringType);
        var ties = TypeParameterReach.Around(slot.DeclaringType).Where(closing.Bindings.ContainsKey).Select(parameter => (parameter, closing.Bindings[parameter])).ToList();
        var closed = answer.Source.Extend(TypeSubstitution.ForParameters(answer.Member.TypeParametersList, slot.TypeParametersList));

        return Create(answer.Member.TypeParametersList, around, closed).Select(fill => fill with { Ties = ties });
    }

    private static IEnumerable<ClosingFill> Create(IReadOnlyList<TypeParameter> own, IReadOnlyList<TypeParameter> around, TypeSubstitution closing)
    {
        if(own.Count == 0 || !own.All(closing.Bindings.ContainsKey))
        {
            return [];
        }

        var parameters = own.Union(around).ToList();
        return [new ClosingFill(own, parameters, parameters.ConvertAll(parameter => closing.Bindings.GetValueOrDefault(parameter, parameter)))];
    }

    private static List<TypeParameter> Around(Scope scope)
    {
        var around = new List<TypeParameter>();

        for(var enclosing = scope.Parent; enclosing is not null; enclosing = enclosing.Parent)
        {
            around.AddRange(ConstraintClosureRegistry.Declared(enclosing));
        }

        return around;
    }
}