using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// A <see cref="MethodGroupExpression"/> constrained to the one overload a function-typed position
/// asks for.
/// <para>
/// An argument position reaches this TWICE. <see cref="Accepts"/> answers applicability while
/// <see cref="OverloadResolution.Select"/> is still choosing, and <see cref="Settle"/> performs the
/// conversion once the choice is made. Neither half can stand alone: without the first the call has
/// no reason to prefer the overload whose parameter the group fits, and without the second the group
/// would reach emission, which it has no representation in.
/// </para>
/// <para>
/// A group left with NO parameter to settle against is silent, because the selection that failed to
/// supply one has already reported itself; refusing it here too would say the same thing twice. One
/// whose parameter refuses it is refused here, since nothing further would say so at all.
/// </para>
/// </summary>
internal static class MethodGroupConversion
{
    private sealed record Match(
        Method Method, TypeSubstitution Substitution, IReadOnlyList<Parameter> Parameters, IMistType ReturnType, ClrCatchAdapter? Adapter);

    /// <summary>
    /// A group in a slot expecting a function type resolves to the one overload whose signature IS that
    /// type, selected by the TARGET rather than by arguments since there are none.
    /// <para>
    /// Identity per position rather than assignability, matching how the CLR binds a delegate: a method
    /// taking an <c>int</c> does not convert to a function type taking a <c>long</c> even though the
    /// argument would widen at a call. A GENERIC method takes the type arguments stated after its name, or
    /// else reads them off the target's positions (<see cref="TypeArgumentInference.FromSignature"/>), and
    /// is then held to the same identity; one the target leaves open is declined, and yields to a plain
    /// overload of the same signature as it does at a call. Overloads matching the target use the
    /// call's signature preference (method-overloading Requirement 3.12); an explicit type argument
    /// list also lets a fixed arity break a tie with a pack closed at a different arity.
    /// </para>
    /// </summary>
    internal static Expression? Convert(
        MethodGroupExpression group, IMistType? targetType, TypeInterner interner)
    {
        return Convert(group, targetType, interner, out _);
    }

    internal static Expression? Convert(
        MethodGroupExpression group, IMistType? targetType, TypeInterner interner, out bool ambiguous,
        Func<IMistType, IMistType>? constructTask = null)
    {
        return Convert(group, targetType, interner, out ambiguous, constructTask, out _);
    }

    private static Expression? Convert(
        MethodGroupExpression group, IMistType? targetType, TypeInterner interner, out bool ambiguous,
        Func<IMistType, IMistType>? constructTask, out Method? selected)
    {
        selected = null;
        ambiguous = false;

        if(targetType is not IFunctionType target)
        {
            return null;
        }

        var preferred = Preferred(group, target.ParameterTypes, target.ReturnType, interner, constructTask);

        if(preferred is not [var match])
        {
            ambiguous = preferred.Count > 1;
            return ambiguous ? DefaultOverloads.Refusal(group.Node, group, preferred.ConvertAll(each => each.Method), []) : null;
        }

        selected = match.Method;
        List<IMistType> closedParameters = [.. match.Parameters.Select(parameter => parameter.Type)];
        var closedReturn = match.ReturnType;
        var (receiver, method) = Reached(group, match.Method.DefaultDeclaration ?? match.Method.ConstraintDeclaration ?? match.Method, interner);

        return new FunctionReferenceExpression(group.Node, receiver, method, target)
        {
            ReceiverPath = group.Paths?.GetValueOrDefault(match.Method) ?? [],
            CatchAdapter = match.Adapter,
            DefaultClosing = match.Method.DefaultClosing,
            TypeArguments = match.Method.TypeParametersList.ConvertAll(parameter => match.Substitution.Apply(parameter, interner)),
            ContextTypes = ContextBinding.TypesOf(match.Method, type => match.Substitution.Apply(type, interner)),
            Captures = [.. group.ClosingCaptures, .. group.StatedCapturesFor(match.Method), .. ReceiverSlots.Used(group.ReceiverCaptures, [closedReturn, .. closedParameters])],
            ClosedParameterTypes = closedParameters,
            ClosedReturnType = closedReturn,
        };
    }

    private static (Expression? Receiver, Method Method) Reached(MethodGroupExpression group, Method method, TypeInterner interner)
    {
        if(group.Receiver is not null || method is not { ClosedBlock: null, DeclaringBlock: { DeclarationNode: not null } block })
        {
            return (group.Receiver, method);
        }

        return (method.Modifiers.IsStatic || block.Receiver is not { } self ? null : new LocalReferenceExpression(group.Node, self),
            block.TypeParametersList.Count == 0 ? method : ExtensionSpecialization.Close(method, block, block.TypeParametersList, interner));
    }

    /// <summary>
    /// What the one overload taking exactly these parameter types returns, for a call that learns its own
    /// type arguments from a group's result, or null where no overload or several do. The same choice
    /// <see cref="Convert"/> makes, with the result left for the overload to say -- a Catch group's
    /// task-adapted return (<see cref="ClrCatch.Adapt"/>), so an outer generic method learns the shape its
    /// reference produces rather than the declared one.
    /// </summary>
    internal static IMistType? ResultType(
        MethodGroupExpression group, IReadOnlyList<IMistType> parameterTypes, TypeInterner interner,
        Func<IMistType, IMistType>? constructTask = null, bool admitsRefusedEnum = false)
    {
        return Preferred(group, parameterTypes, returnType: null, interner, constructTask) is [var match] ? match.ReturnType
            : admitsRefusedEnum && RefusedByEnum(group, parameterTypes, returnType: null, interner, constructTask) is [var refused, ..] ? refused.Match.ReturnType
            : null;
    }

    internal static EnumBoundRefusal? RefusedEnum(
        MethodGroupExpression group, IMistType? targetType, TypeInterner interner, Func<IMistType, IMistType>? constructTask = null)
    {
        return targetType is IFunctionType target
            && Convert(group, target, interner, out var ambiguous, constructTask) is null && !ambiguous
            && RefusedByEnum(group, target.ParameterTypes, target.ReturnType, interner, constructTask) is [var refused, ..]
                ? refused.Refusal with { Node = group.Node }
                : null;
    }

    private static List<(Match Match, EnumBoundRefusal Refusal)> RefusedByEnum(
        MethodGroupExpression group, IReadOnlyList<IMistType> parameterTypes, IMistType? returnType, TypeInterner interner,
        Func<IMistType, IMistType>? constructTask)
    {
        return [.. from proof in new[] { false, true }
                   from candidate in @group.Candidates.Concat(@group.LessSpecific)
                   let match = Closing(candidate, @group.StatedArgumentsFor(candidate), parameterTypes, returnType, Receiver(@group, candidate, interner), interner, constructTask, proof)
                   where match is not null
                   let refusal = OverloadResolution.RefusedEnum(match.Method, match.Substitution, interner)
                   where refusal is not null
                   select (match, refusal)];
    }

    private static List<Match> Preferred(
        MethodGroupExpression group, IReadOnlyList<IMistType> parameterTypes, IMistType? returnType, TypeInterner interner,
        Func<IMistType, IMistType>? constructTask)
    {
        TypeSubstitution substitutionOf(Method candidate)
        {
            return Receiver(group, candidate, interner);
        }

        Dictionary<Method, Match> closedBy(IReadOnlyList<Method> candidates, bool proof, bool defers)
        {
            var closings = candidates
                .Select(candidate => Closing(candidate, group.StatedArgumentsFor(candidate), parameterTypes, returnType, substitutionOf(candidate), interner, constructTask, proof))
                .OfType<Match>()
                .ToList();
            return closings
                .Where(match => !OverloadResolution.BreaksOverload(
                    match.Method, match.Substitution, closings.Select(rival => ((IOverload)rival.Method, rival.Substitution)), interner, group.CallerConditions)
                    && !(defers && OverloadResolution.DefersToOthers(
                        match.Method, match.Substitution, closings.Select(rival => ((IOverload)rival.Method, rival.Substitution)), interner)))
                .ToDictionary(match => match.Method);
        }

        var closed = new Dictionary<Method, Match>();

        foreach(var defers in new[] { true, false })
        {
            foreach(var (candidates, proof) in new[] { (group.Candidates, false), (group.Candidates, true), (group.LessSpecific, false), (group.LessSpecific, true) })
            {
                closed = closed.Count == 0 ? closedBy(candidates, proof, defers) : closed;
            }
        }

        var matches = ExtensionRanking.MostSpecific(
                OverloadResolution.WithoutRefusedRivals(
                    OverloadResolution.WithoutHidden([.. closed.Keys], substitutionOf, interner), candidate => closed[candidate].Substitution, interner),
                candidate => candidate, interner)
            .ConvertAll(candidate => closed[candidate]);

        return matches.FindAll(candidate => !matches.Exists(other => !ReferenceEquals(other, candidate)
            && BeatsOnSignature(other, candidate, group.StatedTypeArguments?.Count, returnType is not null)));
    }

    private static bool BeatsOnSignature(Match left, Match right, int? statedTypeArity, bool matchReturn)
    {
        return OverloadResolution.MoreSpecificSignature(left.Method, right.Method, left.Parameters.Count)
            || (OverloadResolution.PrefersFixedTypeArity(left.Method, right.Method, statedTypeArity, left.Parameters.Count)
                && (!matchReturn || IsTheSame(left.ReturnType, right.ReturnType))
                && left.Parameters.Zip(right.Parameters).All(pair => IsTheSame(pair.First.Type, pair.Second.Type)));
    }

    internal static Expression? Convert(
        MethodGroupExpression group, IMistType? targetType, BuilderContext context, out bool ambiguous, Scope? boundIn = null)
    {
        var converted = Convert(group, targetType, context.ProgramModel.TypeInterner, out ambiguous, context.Resolver.ConstructTask, out var selected);
        group.SettleStated(selected);

        if(converted is FunctionReferenceExpression reference)
        {
            var receiver = reference.DefaultClosing is ConstructedType constructed
                ? TypeSubstitution.ForReceiver(constructed)
                : Receiver(group, reference.Method, context.ProgramModel.TypeInterner);
            var closing = receiver
                .Extend(TypeSubstitution.ForMethod(reference.Method, reference.TypeArguments));

            if(SlotInference.RefuseUncarriedReceiver(reference.Method.ClosedBlock, reference.Method.BlockClosing,
                    !reference.Method.Modifiers.IsStatic && reference.Receiver is not null and not TypeReferenceExpression, group.Node, context)
                || SlotInference.RefuseUncarriedMethod(reference.Method, closing, readsArguments: true, group.Node, context))
            {
                return new ErrorExpression(group.Node, [group]);
            }

            context.ProgramModel.ConstructorConstraintClosures.RecordMethod(reference.Method, reference.TypeArguments, closing, group.Node, boundIn, reference.CatchAdapter?.AdaptedStorage, group.SourceReceiver);
            if(reference.TypeArguments.Count > 0)
            {
                context.ProgramModel.VariadicUses.Record(reference.Method, reference.TypeArguments);
            }

            if(reference.TypeArguments.Count > 0 || reference.Method.TypeParametersList.Count == 0)
            {
                context.ProgramModel.GenericCalls.Record(reference.Method, reference.TypeArguments);
            }
        }

        return converted;
    }

    private static TypeSubstitution Receiver(MethodGroupExpression group, Method candidate, TypeInterner interner)
    {
        return TypeSubstitution.ForPath(group.ReceiverConstructed, group.Paths?.GetValueOrDefault(candidate), interner)
            .WithAssociatedTypes(group.SourceReceiver, candidate, interner);
    }

    internal static bool Accepts(MethodGroupExpression group, IMistType parameterType, TypeInterner interner,
        Func<IMistType, IMistType>? constructTask = null, Action<EnumBoundRefusal>? admitRefusal = null)
    {
        if(Convert(group, parameterType, interner, out _, constructTask) is FunctionReferenceExpression)
        {
            return true;
        }

        if(admitRefusal is null || RefusedEnum(group, parameterType, interner, constructTask) is not { } refusal)
        {
            return false;
        }

        admitRefusal(refusal);
        return true;
    }

    internal static IReadOnlyList<Expression> Settle(
        IReadOnlyList<Expression> arguments,
        IReadOnlyList<Parameter>? parameters,
        TypeSubstitution substitution,
        BuilderContext context,
        Scope? boundIn = null)
    {
        if(!arguments.Any(argument => argument is MethodGroupExpression))
        {
            return arguments;
        }

        var interner = context.ProgramModel.TypeInterner;
        var settled = new List<Expression>(arguments.Count);

        for(var i = 0; i < arguments.Count; i++)
        {
            if(arguments[i] is not MethodGroupExpression group)
            {
                settled.Add(arguments[i]);
                continue;
            }

            var target = parameters is not null && i < parameters.Count
                ? substitution.Apply(parameters[i].Type, interner)
                : null;

            settled.Add(SettleArgument(group, target, context, boundIn));
        }

        return settled;
    }

    internal static Expression SettleArgument(MethodGroupExpression group, IMistType? target, BuilderContext context, Scope? boundIn)
    {
        return Convert(group, target, context, out var ambiguous) ?? Refuse(group, target, ambiguous, context, boundIn);
    }

    private static Expression Refuse(MethodGroupExpression group, IMistType? target, bool ambiguous, BuilderContext context, Scope? boundIn)
    {
        if(target is not null)
        {
            Report(group, target, ambiguous, context, boundIn);
        }

        return new ErrorExpression(group.Node);
    }

    internal static void Report(MethodGroupExpression group, IMistType? target, bool ambiguous, BuilderContext context, Scope? boundIn)
    {
        var interner = context.ProgramModel.TypeInterner;
        var frames = ProjectedWithholding.Frames(group, boundIn, interner);

        if(RefusedEnum(group, target, interner, context.Resolver.ConstructTask) is { } refusal)
        {
            OverloadFailure.ReportRefusedEnum(refusal, group.Node, context.Diagnostics, frames);
            return;
        }

        ProjectedWithholding.Report(context.Diagnostics,
            ambiguous ? ProgramModelDiagnostics.MethodGroupAmbiguous : ProgramModelDiagnostics.MethodGroupNotConverted,
            group.Node, frames, new NameValue(group.MemberName));
    }

    private static Match? Closing(
        Method candidate,
        IReadOnlyList<IMistType>? stated,
        IReadOnlyList<IMistType> parameterTypes,
        IMistType? returnType,
        TypeSubstitution substitution,
        TypeInterner interner,
        Func<IMistType, IMistType>? constructTask,
        bool proof)
    {
        if(stated is not null && stated.Count != candidate.TypeParametersList.Count)
        {
            return null;
        }

        if(candidate.TypeParametersList.Count > 0)
        {
            if((stated ?? TypeArgumentInference.FromSignature(candidate, parameterTypes, returnType)) is not { } closing)
            {
                return null;
            }

            substitution = substitution.Extend(TypeSubstitution.ForMethod(candidate, closing));
        }

        var parameters = ValuePack.Expand(candidate.ParametersList, substitution, interner);
        if(candidate.Modifiers.IsRef || !ParametersMatch(parameters, parameterTypes, proof))
        {
            return null;
        }

        // A Catch group named as a value is held to the same task-adapted return the direct call produces
        // (exceptions Requirement 5.13): its reference carries Task<Result<T, E>>, not the declared
        // Result<Task<T>, E>, so completion is intercepted rather than left as a success payload.
        var (effectiveReturn, adapter) = ClrCatch.Adapt(candidate, substitution.Apply(candidate.ReturnType, interner), constructTask, interner);

        return returnType is null || IsTheSame(effectiveReturn, returnType) || (proof && ConversionClassifier.AgreesUpToProof(effectiveReturn, returnType))
            ? new Match(candidate, substitution, parameters, effectiveReturn, adapter)
            : null;
    }

    private static bool ParametersMatch(
        IReadOnlyList<Parameter> parameters, IReadOnlyList<IMistType> parameterTypes, bool proof)
    {
        if(parameters.Count != parameterTypes.Count || parameters.Any(parameter => parameter.Modifier.IsRef))
        {
            return false;
        }

        for(var i = 0; i < parameters.Count; i++)
        {
            if(!IsTheSame(parameters[i].Type, parameterTypes[i]) && !(proof && ConversionClassifier.AgreesUpToProof(parameterTypes[i], parameters[i].Type)))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsTheSame(IMistType declared, IMistType expected)
    {
        return (declared is TypeParameter && ReferenceEquals(declared, expected)) || ConversionRelation.IsIdentity(declared, expected);
    }
}