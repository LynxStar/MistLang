using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal readonly record struct StatedList(IReadOnlyList<IMistType> Arguments, IReadOnlyList<SlotCapture> Captures);

internal sealed record StatedResolution(
    IReadOnlyList<IMistType> Arguments, IReadOnlyList<SlotCapture> Captures, BindingAttempt<StatedList>? Attempt) : IStatedReading;

internal sealed class StatedFacts : IStatedFacts
{
    public static readonly StatedFacts Instance = new();

    public int? AbsorbingSlot(IMethod candidate)
    {
        return PackBinding.AbsorbingSlot(Slots(candidate));
    }

    public bool AcceptsSpread(IMethod candidate, int written, int position)
    {
        return PackBinding.AcceptsSpread(Slots(candidate), written, position);
    }

    public bool HasSlot(IMethod candidate, int written)
    {
        return ScopeResolver.HasSlot(Slots(candidate), written);
    }

    public bool IsDependent(ITypeParameter slot)
    {
        return ((TypeParameter)slot).IsDependent;
    }

    public bool IsPack(ITypeParameter slot)
    {
        return ((TypeParameter)slot).IsPack;
    }

    public bool IsSpread(IMistType argument)
    {
        return argument is SpreadType;
    }

    public bool IsFailed(IMistType argument)
    {
        return argument is ErrorType;
    }

    public bool IsValue(IMistType argument)
    {
        return argument is CapturedValue or LiftedType or UnknownValueType or TypeParameter { IsDependent: true };
    }

    private static List<TypeParameter> Slots(IMethod candidate)
    {
        return ((Method)candidate).TypeParametersList;
    }
}

internal sealed class StatedReadings(TypeArgumentListNode stated, BindingContext ctx, BuilderContext context) : IStatedReadings
{
    private Dictionary<Method, StatedResolution>? perCandidate;
    private StatedList? common;

    public IReadOnlyDictionary<Method, StatedResolution>? PerCandidate => perCandidate;

    public BindingAttempt<StatedList>? Shared { get; private set; }

    public IReadOnlyList<SlotCapture> SharedCaptures => common?.Captures ?? [];

    public IStatedReading Resolve()
    {
        return Common(Read(null, ctx, context));
    }

    public IStatedReading TryShared()
    {
        Shared = ctx.Attempt(context, (child, builder) => Read(null, child, builder));
        return Common(Shared.Bound);
    }

    public void ReplayShared()
    {
        foreach(var report in Shared!.Reports.Occurrences)
        {
            Shared.Reports.Replay(report);
        }
    }

    public IStatedReading TryFor(IMethod candidate)
    {
        var attempt = ctx.Attempt(context, (child, builder) => Read(((Method)candidate).TypeParametersList, child, builder));
        return new StatedResolution(attempt.Bound.Arguments, attempt.Bound.Captures, attempt);
    }

    public IReadOnlyList<IMistType>? Pack(IMethod candidate, int absorbing, IReadOnlyList<IMistType> written)
    {
        var parameters = ((Method)candidate).TypeParametersList;
        var domain = parameters[absorbing].Domain
            ?? context.Resolver.ConstructArray(context.Resolver.LookupWellKnown(WellKnownTypes.Type), length: null);
        return PackBinding.Bind(parameters, written, absorbing, context.ProgramModel.TypeInterner, domain);
    }

    public IStatedReading Packed(IStatedReading reading, IReadOnlyList<IMistType> bound)
    {
        return (StatedResolution)reading with { Arguments = bound };
    }

    public IStatedReading? Of(IMethod candidate)
    {
        return perCandidate?.GetValueOrDefault((Method)candidate);
    }

    public void Keep(IMethod candidate, IStatedReading reading)
    {
        perCandidate ??= new(ReferenceEqualityComparer.Instance);
        perCandidate[(Method)candidate] = (StatedResolution)reading;
    }

    public void Forget(IMethod candidate)
    {
        _ = perCandidate?.Remove((Method)candidate);
    }

    // The attempt stays off the reading, so a pack bound from it settles through the shared attempt.
    private StatedResolution Common(StatedList list)
    {
        common = list;
        return new StatedResolution(list.Arguments, list.Captures, null);
    }

    private StatedList Read(IReadOnlyList<TypeParameter>? parameters, BindingContext reading, BuilderContext builder)
    {
        var values = new SlotValueBinder(reading, builder);
        var arguments = parameters is null
            ? builder.Resolver.ResolveTypeArguments(stated, reading.Scope, values)
            : builder.Resolver.ResolveTypeArguments(stated, reading.Scope, parameters, values);
        return new StatedList(arguments, values.Captures);
    }
}

internal sealed class StatedAttempts(MethodGroupExpression group) : IStatedAttempts
{
    public bool SharedSpreads { get; } = group.StatedShared?.Bound.Arguments.Any(argument => argument is SpreadType) == true;

    public IStatedAttempt? Shared => Wrap(group.StatedShared);

    public IStatedAttempt? Of(IMethod selected)
    {
        return Wrap(group.StatedPerCandidate?.GetValueOrDefault((Method)selected)?.Attempt);
    }

    public IReadOnlyList<IStatedAttempt> All()
    {
        return [.. (group.StatedPerCandidate?.Values ?? []).Select(resolution => Wrap(resolution.Attempt)).OfType<IStatedAttempt>()];
    }

    private static Reading? Wrap(BindingAttempt<StatedList>? attempt)
    {
        return attempt is null ? null : new Reading(attempt);
    }

    private sealed class Reading(BindingAttempt<StatedList> attempt) : IStatedAttempt
    {
        public bool IsSilent => attempt.Reports.Occurrences.IsEmpty;

        public bool IsDecided => attempt.Reports.Decided;

        public void Apply(bool report)
        {
            _ = attempt.Apply(report);
        }

        public void Commit()
        {
            attempt.Reports.Commit();
        }
    }
}