using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static class FlagsBinder
{
    internal static EnumType? Expected(BindingContext ctx, BuilderContext context)
    {
        if(!FlagTrials.CanTarget(ctx.IsOperand, ctx.TargetTypeIsFailed) || Target(ctx.TargetType, context) is not { } flags)
        {
            return null;
        }

        if(FlagTrials.Request(ctx.Flags.IsWithheld) == FlagTrial.Notify)
        {
            ctx.Flags.WasWanted = true;
            return null;
        }

        return flags;
    }

    internal static Expression BindLiteral(ArrayLiteralExpressionPrimaryNode node, EnumType flags, BindingContext ctx, BuilderContext context)
    {
        var elements = new List<Expression>();
        var recoveredThrough = 0;

        if(node.Elements is { } list)
        {
            using(ctx.PushTargetType(flags))
            {
                foreach(var written in list.Expressions.Prepend(list.First))
                {
                    var bound = LiteralBinder.BindLiteralElement(written, ctx, context, ref recoveredThrough);
                    elements.Add(ImplicitConversions.At(bound, flags, context.ProgramModel.TypeInterner, (ctx.Scope, context)));
                }
            }
        }

        return new FlagsLiteralExpression(node, elements, flags);
    }

    internal static EnumType? Indexed(Expression receiver, BuilderContext context)
    {
        return !FlagTrials.CanIndex(receiver is TypeReferenceExpression, receiver is TypeReferenceExpression { ReferencedType: TypeParameter })
            ? null
            : FlagsTarget.Enum(receiver.Type, context.ProgramModel.TypeInterner);
    }

    internal static Expression BindRead(IndexSuffixPostfixSuffixNode node, Expression receiver, EnumType type, BindingContext ctx, BuilderContext context)
    {
        Expression flags;
        using(ctx.PushTargetType(type))
        {
            flags = ctx.Flags.Settle(() => ExpressionBinder.BindExpression(node.Index, ctx, context));
        }

        flags = ImplicitConversions.At(flags, type, context.ProgramModel.TypeInterner, (ctx.Scope, context));

        var read = FlagTrials.Read(PriorFailure.Of(receiver) || PriorFailure.Of(flags), () => ctx.AccessAt(node) == StorageAccess.ReadWrite);
        if(read == FlagRead.Failed)
        {
            return new ErrorExpression(node, [receiver, flags]);
        }

        if(read == FlagRead.NotVariable)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.FlagIsNotAVariable, node, null, new NameValue(FlagReadDecision.Spelled(receiver)));
            return new ErrorExpression(node, [receiver, flags]);
        }

        return new FlagReadExpression(node, receiver, flags, type, context.Resolver.LookupWellKnown(WellKnownTypes.Boolean));
    }

    internal static Expression BindChange(ExpressionNode node, FlagReadExpression flag, ExpressionNode value, BindingContext ctx, BuilderContext context)
    {
        Expression on;
        using(ctx.PushTargetType(flag.Type))
        {
            on = ExpressionBinder.BindExpression(value, ctx, context);
        }

        on = ImplicitConversions.At(on, flag.Type, context.ProgramModel.TypeInterner, (ctx.Scope, context));

        if(UnknownViews.HiddenWrite(flag.Receiver, context) is { } hidden)
        {
            UnknownViews.Report(hidden.Member, hidden.Receiver, flag.Receiver.Node, context);
            return new ErrorExpression(node, [flag.Receiver, flag.Flags, on]);
        }

        var change = new FlagChangeExpression(flag.Node, flag.Flags, on, flag.FlagsType, flag.Type);

        return new CompoundAssignmentExpression(
            node, CompoundAssignmentBinder.Unnarrowed(flag.Receiver), BinaryOperatorKind.SetFlags, change, flag.Type, null, IncrementForm.None)
        {
            TargetRead = flag.Receiver,
            ResultType = flag.FlagsType,
        };
    }

    internal static bool IsLiteral(ExpressionNode expression)
    {
        return expression.AsAssignmentOrNull() is { Group0: null } bare && IsLiteral(AssignmentTargets.BarePostfix(bare.Target));
    }

    internal static bool IsLiteral(PostfixNode? value)
    {
        return Literal(value) is not null || SelectsLiteral(value);
    }

    private static bool SelectsLiteral(PostfixNode? value)
    {
        return value switch
        {
            { Suffix: [.., SwitchExpressionSuffixPostfixSuffixNode { Arms: { } arms }] } => arms.SwitchArms.Prepend(arms.SwitchArm).All(arm => IsLiteral(arm.Result)),
            { Suffix.IsDefaultOrEmpty: true, Target: ParenthesizedExpressionPrimaryNode { Inner: var inner } }
                => inner.AsAssignmentOrNull() is { Group0: null } bare && SelectsLiteral(AssignmentTargets.BarePostfix(bare.Target)),
            _ => false,
        };
    }

    internal static ArrayLiteralExpressionPrimaryNode? Literal(ExpressionNode expression)
    {
        return expression.AsAssignmentOrNull() is { Group0: null } bare ? Literal(AssignmentTargets.BarePostfix(bare.Target)) : null;
    }

    private static ArrayLiteralExpressionPrimaryNode? Literal(PostfixNode? value)
    {
        return value is not { Suffix.IsDefaultOrEmpty: true } ? null : value.Target switch
        {
            ArrayLiteralExpressionPrimaryNode literal => literal,
            ParenthesizedExpressionPrimaryNode parenthesized => Literal(parenthesized.Inner),
            _ => null,
        };
    }

    internal static EnumType? Compared(Expression operand, BuilderContext context)
    {
        return FlagsTarget.Enum(operand.Type, context.ProgramModel.TypeInterner);
    }

    internal static EnumType? Compared(RelationalNode operand, BindingContext ctx, BuilderContext context)
    {
        return Compared(ctx.Attempt(context, (child, builder) => OperatorBinder.BindRelational(operand, child, builder, out _), nestedScope: true).Bound, context);
    }

    internal static string? Comparison(IMistType type, BuilderContext context)
    {
        if(FlagsTarget.Enum(type, context.ProgramModel.TypeInterner) is not { } flags)
        {
            return null;
        }

        return FlagSet.FlagMembers(flags) is [var member, ..]
            ? $"'x is {flags.Name}.{member.Name}' or 'x is == {flags.Name}.{member.Name}'"
            : "'x == default'";
    }

    internal static EnumType? Target(IMistType? type, BuilderContext context)
    {
        return FlagsTarget.Of(type, element => context.Resolver.ConstructArray(element, null), context.ProgramModel.TypeInterner);
    }

    internal static bool AwaitsOverload(ExpressionNode expression, BindingContext ctx, BuilderContext context)
    {
        var mayFailAlone = Literal(expression) is { } literal
            ? literal.Elements is { } elements && elements.Expressions.Prepend(elements.First).Any(IsLiteral)
            : IsLiteral(expression);

        if(!mayFailAlone)
        {
            return false;
        }

        var (bound, failed) = AsArray(expression, ctx, context);
        return FlagTrials.AwaitsOverload(failed, bound, new FlagElementFacts(context.ProgramModel.TypeInterner));
    }

    /// <summary>
    /// Chooses with every literal an array, and only where that reaches nothing callable chooses again with the
    /// literals that could be flags values left to each candidate's slot. A second choice that finds nothing
    /// leaves the first one's answer standing, so its error stays the call's. Selection accepts a lambda for its
    /// result's type alone, so a candidate whose array refuses what the lambda lists is not one that can be called.
    /// </summary>
    internal static (IReadOnlyList<Expression> Arguments, OverloadChoice<T> Choice) Choose<T>(
        IReadOnlyList<Expression> arguments, ArgumentListNode? written, BindingContext ctx, BuilderContext context,
        Func<IReadOnlyList<Expression>, OverloadChoice<T>> select)
        where T : class, IOverload
    {
        var (first, wanted) = ctx.Flags.Withhold(() => select(arguments));

        var call = new Call<T>(first, arguments, ctx, context);
        var action = FlagTrials.Choose(call, written is not null, wanted, ctx.Flags.IsWithheld);
        if(action == FlagTrial.Keep)
        {
            return (arguments, first);
        }

        if(action == FlagTrial.Notify)
        {
            ctx.Flags.WasWanted = true;
        }
        else
        {
            var expressions = written!.GetAllExpressions();
            IReadOnlyList<Expression> open = [.. arguments.Select(argument =>
                MayCombine(argument, context) ? new UnboundContextualExpression(expressions.First(expression => holds(expression, argument.Node))) : argument)];
            var second = ctx.Flags.ChooseAgain(() => select(open));

            if(FlagTrials.KeepSecond(second.Selected is not null, second.Ambiguous.Count > 0))
            {
                return (open, second);
            }
        }

        return FlagTrials.RecoverArguments(call)
            ? ([.. arguments.Select(argument => argument is UnboundContextualExpression { Syntax: var syntax } deferred && !ArgumentBinder.NeedsTarget(syntax)
                ? ContextualExpressionTrials.BindAgainst(deferred, null, ctx, context)
                : argument)], first)
            : (arguments, first);

        static bool holds(Storm.Runtime.SyntaxNode? part, Storm.Runtime.SyntaxNode argument)
        {
            return ReferenceEquals(part, argument) || part?.Children().Any(child => holds(child, argument)) == true;
        }
    }

    internal static T? Retry<T>(BindingContext ctx, Func<T?> attempt)
        where T : class
    {
        var (first, wanted) = ctx.Flags.Withhold(attempt);

        var action = FlagTrials.Retry(first is not null, wanted, ctx.Flags.IsWithheld);
        if(action == FlagTrial.Keep)
        {
            return first;
        }

        if(action == FlagTrial.Notify)
        {
            ctx.Flags.WasWanted = true;
            return null;
        }

        return attempt();
    }

    internal static Expression? BindIndex(
        ExpressionNode written, Func<Expression, OverloadChoice<Indexer>?> select, BindingContext ctx, BuilderContext context)
    {
        if(!IsLiteral(written))
        {
            return null;
        }

        var (natural, failed) = ctx.Attempt(context, (child, builder) => ExpressionBinder.BindExpression(written, child, builder), nestedScope: true);

        var action = FlagTrials.Index(MayCombine(natural, context), failed,
            () => select(natural) is { } first && FlagTrials.Answers(new Call<Indexer>(first, [natural], ctx, context)), ctx.Flags.IsWithheld);
        if(action == FlagTrial.Keep)
        {
            return null;
        }

        if(action == FlagTrial.Notify)
        {
            ctx.Flags.WasWanted = true;
            return null;
        }

        var open = new UnboundContextualExpression(written);

        return select(open) is { Selected: { } } second && second.Form.Arguments[0].Target is var slot && Target(slot, context) is not null
            ? ContextualExpressionTrials.BindAgainst(open, slot, ctx, context)
            : null;
    }

    internal static bool HoldsForeignElement(Expression bound, bool inSecondChoice, TypeInterner interner)
    {
        var facts = new FlagElementFacts(interner);
        return BodyWalker.DescendantsAndSelf(bound).Any(part => part is Expression value && FlagElements.Foreign(value, inSecondChoice, facts));
    }

    internal static bool MisfitsLambda<T>(OverloadChoice<T> choice, IReadOnlyList<Expression> arguments, BindingContext ctx, BuilderContext context)
        where T : class, IOverload
    {
        return new Call<T>(choice, arguments, ctx, context).MisfitsLambda();
    }

    private static BindingAttempt<Expression> AsArray(ExpressionNode expression, BindingContext ctx, BuilderContext context)
    {
        return ctx.Attempt(context, (child, builder) => ContextualExpressionTrials.BindAgainst(new(expression), null, child, builder), nestedScope: true);
    }

    private static bool MayCombine(Expression value, BuilderContext context)
    {
        return FlagElements.MayCombine(value, new FlagElementFacts(context.ProgramModel.TypeInterner));
    }

    private sealed class Call<T>(OverloadChoice<T> choice, IReadOnlyList<Expression> arguments, BindingContext ctx, BuilderContext context) : IFlagCall
        where T : class, IOverload
    {
        public bool Selected => choice.Selected is not null;
        public bool Ambiguous => choice.Ambiguous.Count > 0;
        public int Count => arguments.Count;

        public bool MayCombine(int index)
        {
            return FlagsBinder.MayCombine(arguments[index], context);
        }

        public bool FlagsSlot(int index)
        {
            return Target(choice.Form.Arguments[index].Target, context) is not null;
        }

        public bool MisfitsLambda()
        {
            return Selected && ctx.Flags.Withhold(() => FlagTrials.MisfitsLambda(this)).Result;
        }

        public bool LambdaHasForeignElement(int index)
        {
            return arguments[index] is UnboundLambdaExpression lambda && HoldsForeignElement(
                LambdaTrials.TryAgainst(lambda, choice.Form.Arguments[index].Target, ctx, context).Bound,
                inSecondChoice: true, context.ProgramModel.TypeInterner);
        }
    }
}