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
        var choice = MethodGroupSelection.Select(targetType, new MethodGroupFacts(group, interner, constructTask));
        selected = (Method?)choice.Winner?.Method;
        ambiguous = choice.Ambiguous;
        if(choice.Winner is not MethodGroupFacts.Closing match)
        {
            return ambiguous ? DefaultOverloads.Refusal(group.Node, group, choice.Matches.Select(each => (Method)each.Method).ToList(), []) : null;
        }

        var target = (IFunctionType)targetType!;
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
    /// type arguments from a group's result. Where no overload or several do, the answer is null, unless
    /// <paramref name="admitsRefusedEnum"/> is set and an overload's bound refuses an enum: the first such
    /// overload then answers. The same choice <see cref="Convert"/> makes, with the result left for the
    /// overload to say -- a Catch group's task-adapted return (<see cref="ClrCatch.Adapt"/>), so an outer
    /// generic method learns the shape its reference produces rather than the declared one.
    /// </summary>
    internal static IMistType? ResultType(
        MethodGroupExpression group, IReadOnlyList<IMistType> parameterTypes, TypeInterner interner,
        Func<IMistType, IMistType>? constructTask = null, bool admitsRefusedEnum = false)
    {
        return MethodGroupSelection.ResultType(parameterTypes, new MethodGroupFacts(group, interner, constructTask), admitsRefusedEnum);
    }

    internal static EnumBoundRefusal? RefusedEnum(
        MethodGroupExpression group, IMistType? targetType, TypeInterner interner, Func<IMistType, IMistType>? constructTask = null)
    {
        return MethodGroupSelection.Refused(targetType, new MethodGroupFacts(group, interner, constructTask)) is { } refused
            ? MethodGroupFacts.AnchoredRefusal(refused, group)
            : null;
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
        return MethodGroupSelection.Accepts(parameterType, new MethodGroupFacts(group, interner, constructTask),
            admitRefusal is null ? null : refused => admitRefusal(MethodGroupFacts.AnchoredRefusal(refused, group)));
    }

    internal static IReadOnlyList<Expression> Settle(
        IReadOnlyList<Expression> arguments,
        CallForm form,
        BuilderContext context,
        Scope? boundIn = null)
    {
        if(!arguments.Any(argument => argument is MethodGroupExpression))
        {
            return arguments;
        }

        var settled = new List<Expression>(arguments.Count);

        for(var i = 0; i < arguments.Count; i++)
        {
            if(arguments[i] is not MethodGroupExpression group)
            {
                settled.Add(arguments[i]);
                continue;
            }

            var target = i < form.Arguments.Count ? form.Arguments[i].Target : null;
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
}