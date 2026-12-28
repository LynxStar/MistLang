using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal readonly record struct StatedList(IReadOnlyList<IMistType> Arguments, IReadOnlyList<SlotCapture> Captures);

internal sealed record StatedResolution(
    IReadOnlyList<IMistType> Arguments, IReadOnlyList<SlotCapture> Captures, BindingAttempt<StatedList>? Attempt);

internal static class StatedMethodArguments
{
    public static Expression Bind(
        Expression member, TypeArgumentListNode stated, string name, SyntaxNode node, BindingContext ctx, BuilderContext context)
    {
        if(member is ErrorExpression)
        {
            return member;
        }

        if(member is not MethodGroupExpression group)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.TypeArgumentsOnANonMethod, node, null, new NameValue(name));
            return new ErrorExpression(node);
        }

        var written = 1 + stated.TypeArguments.Length;
        var candidates = group.Candidates;
        var perCandidate = ResolvePerCandidate(candidates, stated, written, ctx, context);
        StatedList? common = null;
        BindingAttempt<StatedList>? shared = null;
        if(perCandidate is null)
        {
            common = Resolve(stated, null, ctx, context);
        }
        else if(candidates.Any(candidate => !perCandidate.ContainsKey(candidate) && PackBinding.AbsorbingSlot(candidate.TypeParametersList) is not null)
            || perCandidate.Values.Any(resolved => resolved.Arguments.Any(argument => argument is SpreadType)))
        {
            shared = ctx.Attempt(context, (child, builder) => Resolve(stated, null, child, builder));
            common = shared.Bound;
            if(shared.Bound.Arguments.Any(argument => argument is SpreadType))
            {
                foreach(var report in shared.Reports.Occurrences)
                {
                    shared.Reports.Replay(report);
                }
            }
        }

        var arguments = common?.Arguments;
        if(perCandidate is not null)
        {
            candidates = Taking(candidates, perCandidate, shared is null ? null : arguments);
        }

        var shape = arguments ?? perCandidate!.Values.First().Arguments;
        var spreads = Enumerable.Range(0, shape.Count).Where(index => shape[index] is SpreadType).ToList();
        if(spreads.Count > 0 && arguments is not null)
        {
            var byArity = candidates.Where(candidate => candidate.TypeParametersList.Count == arguments.Count
                || (PackBinding.AbsorbingSlot(candidate.TypeParametersList) is not null
                    && candidate.TypeParametersList.Count - 1 <= arguments.Count)).ToList();
            if(byArity.Count > 0)
            {
                candidates = byArity.Where(candidate => spreads.All(index =>
                    PackBinding.AcceptsSpread(candidate.TypeParametersList, arguments.Count, index))).ToList();
                if(candidates.Count == 0)
                {
                    var rejected = byArity[0];
                    var index = spreads.First(index => !PackBinding.AcceptsSpread(rejected.TypeParametersList, arguments.Count, index));
                    var argumentNodes = new[] { stated.TypeArgument }.Concat(stated.TypeArguments).ToList();
                    var anchor = argumentNodes[index] is TypeReferenceTypeArgumentTypeArgumentNode type
                        ? type.Type.First : (SyntaxNode)argumentNodes[index];
                    var spread = (SpreadType)arguments[index];
                    ProjectedWithholding.Report(context.Diagnostics, ProgramModelDiagnostics.SpreadNonPackArgument, anchor,
                        ProjectedWithholding.Frames(group, ctx.Scope, context.ProgramModel.TypeInterner), new NameValue(spread.Operand.Name), new NameValue(name));
                    return new ErrorExpression(node, [group]);
                }
            }
        }

        foreach(var candidate in candidates)
        {
            var parameters = candidate.TypeParametersList;
            if(PackBinding.AbsorbingSlot(parameters) is not { } absorbing
                || (perCandidate?.GetValueOrDefault(candidate)?.Arguments ?? arguments) is not { } writtenArguments)
            {
                continue;
            }

            var domain = parameters[absorbing].Domain
                ?? context.Resolver.ConstructArray(context.Resolver.LookupWellKnown(WellKnownTypes.Type), length: null);
            if(PackBinding.Bind(parameters, writtenArguments, absorbing, context.ProgramModel.TypeInterner, domain) is { } bound)
            {
                perCandidate ??= new(ReferenceEqualityComparer.Instance);
                var resolved = perCandidate.GetValueOrDefault(candidate);
                perCandidate[candidate] = new StatedResolution(bound, resolved?.Captures ?? common!.Value.Captures, resolved?.Attempt);
            }
        }

        return new MethodGroupExpression(group.Node, group.Receiver, group.MemberName, candidates, group.ReceiverConstructed, group.IsConditional)
        {
            Paths = group.Paths,
            LessSpecific = perCandidate is null
                ? [.. group.LessSpecific.Where(method => PackBinding.AbsorbingSlot(method.TypeParametersList) is null && !ScopeResolver.HasSlot(method.TypeParametersList, written))]
                : [],
            BoundReceiverType = group.BoundReceiverType,
            EnclosingType = group.EnclosingType,
            CallerConditions = group.CallerConditions,
            StatedTypeArguments = arguments ?? shape,
            StatedShared = shared,
            StatedSharedCaptures = common?.Captures ?? [],
            StatedPerCandidate = perCandidate,
        };
    }

    private static StatedList Resolve(
        TypeArgumentListNode stated, IReadOnlyList<TypeParameter>? parameters, BindingContext ctx, BuilderContext context)
    {
        var values = new SlotValueBinder(ctx, context);
        var arguments = parameters is null
            ? context.Resolver.ResolveTypeArguments(stated, ctx.Scope, values)
            : context.Resolver.ResolveTypeArguments(stated, ctx.Scope, parameters, values);
        return new StatedList(arguments, values.Captures);
    }

    /// <summary>
    /// A candidate reads the stated list by the kind of its own slots, so one that reads a type where it
    /// has a dependent slot, a value where it has an ordinary one, or a name that is neither does not
    /// take the list while another does, and leaves the call with its reports. A pack candidate reads it
    /// as the shared resolution does, every name a type. With none taking it the group is kept whole, so
    /// a single declaration is refused as it is without an overload.
    /// </summary>
    private static IReadOnlyList<Method> Taking(
        IReadOnlyList<Method> candidates, Dictionary<Method, StatedResolution> perCandidate, IReadOnlyList<IMistType>? shared)
    {
        bool judged(Method candidate)
        {
            return perCandidate.ContainsKey(candidate)
                ? PackBinding.AbsorbingSlot(candidate.TypeParametersList) is null
                : shared is not null && PackBinding.AbsorbingSlot(candidate.TypeParametersList) is not null;
        }

        bool takes(Method candidate)
        {
            return perCandidate.TryGetValue(candidate, out var resolved)
                ? candidate.TypeParametersList.Zip(resolved.Arguments).All(pair => pair.Second is not ErrorType
                    && pair.First.IsDependent == (pair.Second is CapturedValue or LiftedType or UnknownValueType or TypeParameter { IsDependent: true }))
                : !shared!.Any(argument => argument is ErrorType);
        }

        var refusing = candidates.Where(candidate => judged(candidate) && !takes(candidate)).ToList();
        if(refusing.Count == 0 || !candidates.Any(candidate => judged(candidate) && takes(candidate)))
        {
            return candidates;
        }

        foreach(var candidate in refusing)
        {
            _ = perCandidate.Remove(candidate);
        }

        return [.. candidates.Except(refusing)];
    }

    /// <summary>
    /// Only a candidate says whether a written position is a dependent slot, so a list is resolved once
    /// per distinct shape of slots and shared by the candidates of that shape, with each resolution's
    /// reports withheld for the call or the conversion to settle once it has chosen. A candidate without a
    /// slot reads it as the shared resolution does, every written position a type.
    /// </summary>
    private static Dictionary<Method, StatedResolution>? ResolvePerCandidate(
        IReadOnlyList<Method> candidates, TypeArgumentListNode stated, int written, BindingContext ctx, BuilderContext context)
    {
        bool slotted(Method candidate)
        {
            return candidate.TypeParametersList.Count == written && ScopeResolver.HasSlot(candidate.TypeParametersList, written);
        }

        if(!candidates.Any(slotted))
        {
            return null;
        }

        var resolved = new Dictionary<Method, StatedResolution>(ReferenceEqualityComparer.Instance);
        var shapes = new List<(TypeParameter?[] Slots, StatedResolution Resolution)>();

        foreach(var candidate in candidates.OrderBy(candidate => !slotted(candidate)))
        {
            if(candidate.TypeParametersList.Count != written
                || (!slotted(candidate) && PackBinding.AbsorbingSlot(candidate.TypeParametersList) is not null))
            {
                continue;
            }

            var slots = candidate.TypeParametersList.Select(parameter => parameter is { IsDependent: true, IsPack: false } ? parameter : null).ToArray();
            var shape = shapes.Find(shape => shape.Slots.SequenceEqual(slots, ReferenceEqualityComparer.Instance));

            if(shape.Resolution is null)
            {
                var attempt = ctx.Attempt(context, (child, builder) => Resolve(stated, candidate.TypeParametersList, child, builder));
                shape = (slots, new StatedResolution(attempt.Bound.Arguments, attempt.Bound.Captures, attempt));
                shapes.Add(shape);
            }

            resolved[candidate] = shape.Resolution;
        }

        return resolved;
    }
}