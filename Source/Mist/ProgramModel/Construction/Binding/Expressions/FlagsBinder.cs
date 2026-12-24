using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static class FlagsBinder
{
    internal static EnumType? Expected(BindingContext ctx, BuilderContext context)
    {
        if(ctx.IsOperand || ctx.TargetTypeIsFailed || Target(ctx.TargetType, context) is not { } flags)
        {
            return null;
        }

        if(ctx.Flags.IsWithheld)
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
        return receiver is TypeReferenceExpression { ReferencedType: not TypeParameter }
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

        if(PriorFailure.Of(receiver) || PriorFailure.Of(flags))
        {
            return new ErrorExpression(node, [receiver, flags]);
        }

        if(ctx.AccessAt(node) == StorageAccess.ReadWrite)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.FlagIsNotAVariable, node, null, new NameValue(FlagReadDecision.Spelled(receiver)));
            return new ErrorExpression(node, [receiver, flags]);
        }

        return new FlagReadExpression(node, receiver, flags, type, context.Resolver.LookupWellKnown(WellKnownTypes.Boolean));
    }

    /// <summary>
    /// Exploration (specs/packed-structs/explore-values.md): <c>x.Member</c> on a value of a flags enum is
    /// <c>x[E.Member]</c>, so the value reads as a struct with one <c>bool</c> field for each member.
    /// </summary>
    internal static Expression? BindNamed(Storm.Runtime.SyntaxNode node, Expression receiver, string name, BindingContext ctx, BuilderContext context)
    {
        if(receiver is TypeReferenceExpression or NamespaceReferenceExpression
            || FlagsTarget.Enum(receiver.Type, context.ProgramModel.TypeInterner) is not { } type
            || type.MembersList.Find(member => member.Name == name) is not { } named)
        {
            return null;
        }

        var flags = new MemberAccessExpression(node, new TypeReferenceExpression(node, type), name, type, member: new EnumMemberResult(named, type));

        if(ctx.AccessAt(node) == StorageAccess.ReadWrite)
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
        return Compared(Trial(() => OperatorBinder.BindRelational(operand, ctx, context, out _), ctx, context).Bound, context);
    }

    internal static string? Comparison(IMistType type, BuilderContext context)
    {
        if(FlagsTarget.Enum(type, context.ProgramModel.TypeInterner) is not { } flags)
        {
            return null;
        }

        return FlagSet.FlagMembers(flags) is [var member, ..]
            ? $"'x == [{flags.Name}.{member.Name}]' or 'x[{flags.Name}.{member.Name}]'"
            : "'x == []'";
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

        var (bound, failed) = Trial(() => ContextualExpressionTrials.BindAgainst(new UnboundContextualExpression(expression), null, ctx, context), ctx, context);

        return failed && MayCombine(bound, context);
    }

    /// <summary>
    /// Chooses with every literal an array, and only where that reaches nothing callable chooses again with the
    /// literals that could be flags values left to each candidate's slot. A second choice that finds nothing
    /// leaves the first one's answer standing, so its error stays the call's. Selection accepts a lambda for its
    /// result's type alone, so a candidate whose array refuses what the lambda lists is not one that can be called.
    /// Nor is one that would construct a primitive from such a literal, which selection accepts for want of a constructor.
    /// </summary>
    internal static (IReadOnlyList<Expression> Arguments, OverloadChoice<T> Choice) Choose<T>(
        IReadOnlyList<Expression> arguments, ArgumentListNode? written, BindingContext ctx, BuilderContext context,
        Func<IReadOnlyList<Expression>, OverloadChoice<T>> select)
        where T : class, IOverload
    {
        var (first, wanted) = ctx.Flags.Withhold(() => select(arguments));

        if(written is null || (Answers(first, arguments, context) && !(wanted && CannotBeCalled(first, arguments, ctx, context))) || !(wanted || arguments.Any(argument => MayCombine(argument, context))))
        {
            return (arguments, first);
        }

        if(ctx.Flags.IsWithheld)
        {
            ctx.Flags.WasWanted = true;
        }
        else
        {
            var expressions = written.GetAllExpressions();
            IReadOnlyList<Expression> open = [.. arguments.Select(argument =>
                MayCombine(argument, context) ? new UnboundContextualExpression(expressions.First(expression => holds(expression, argument.Node))) : argument)];
            var second = ctx.Flags.ChooseAgain(() => select(open));

            if(second.Selected is not null || second.Ambiguous.Count > 0)
            {
                return (open, second);
            }
        }

        return first.Selected is null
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

        if(first is not null || !wanted)
        {
            return first;
        }

        if(ctx.Flags.IsWithheld)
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

        var (natural, failed) = Trial(() => ExpressionBinder.BindExpression(written, ctx, context), ctx, context);

        if(!MayCombine(natural, context) || (!failed && select(natural) is { } first && Answers(first, [natural], context)))
        {
            return null;
        }

        if(ctx.Flags.IsWithheld)
        {
            ctx.Flags.WasWanted = true;
            return null;
        }

        var open = new UnboundContextualExpression(written);

        return select(open) is { Selected: { } } second && Slot(second, 0, 1, context) is var slot && Target(slot, context) is not null
            ? ContextualExpressionTrials.BindAgainst(open, slot, ctx, context)
            : null;
    }

    internal static bool HoldsForeignElement(Expression bound, bool inSecondChoice, TypeInterner interner)
    {
        return BodyWalker.DescendantsAndSelf(bound).Any(part => part switch
        {
            FlagsLiteralExpression flags => flags.Elements.Any(element => misfits(element, flags.Type)),
            ArrayLiteralExpression array when inSecondChoice && LiteralBinder.ArrayElementType(array.Type) is { } type => array.Elements.Any(element => misfits(element, type)),
            SwitchExpression selection when inSecondChoice => selection.Arms.Any(arm => misfits(arm.Result, selection.Type)),
            _ => false,
        });

        bool misfits(Expression element, IMistType slot)
        {
            return !ConversionClassifier.IsImplicit(element.Type, slot, interner) && !ConstantConversion.Fits(element, slot)
                && !TupleLiteralConversion.Fits(element, slot, interner);
        }
    }

    internal static bool MisfitsLambda<T>(OverloadChoice<T> choice, IReadOnlyList<Expression> arguments, BindingContext ctx, BuilderContext context)
        where T : class, IOverload
    {
        return choice.Selected is not null && ctx.Flags.Withhold(() => arguments.Where((argument, i) => argument is UnboundLambdaExpression lambda
            && HoldsForeignElement(
                Trial(() => LambdaTrials.BindAgainst(lambda, Slot(choice, i, arguments.Count, context), ctx, context), ctx, context).Bound,
                inSecondChoice: true, context.ProgramModel.TypeInterner)).Any()).Result;
    }

    private static bool CannotBeCalled<T>(OverloadChoice<T> choice, IReadOnlyList<Expression> arguments, BindingContext ctx, BuilderContext context)
        where T : class, IOverload
    {
        return MisfitsLambda(choice, arguments, ctx, context) || (choice.Selected is not null && arguments.Where((argument, i) =>
            argument is UnboundContextualExpression { Syntax: var written }
            && ArgumentBinder.TargetTypedArguments(written) is { } given
            && EmittedType.IsPrimitive(Slot(choice, i, arguments.Count, context))
            && given.GetAllExpressions().Any(expression => IsLiteral(expression)
                && MayCombine(Trial(() => ContextualExpressionTrials.BindAgainst(new(expression), null, ctx, context), ctx, context).Bound, context))).Any());
    }

    private static bool Answers<T>(OverloadChoice<T> choice, IReadOnlyList<Expression> arguments, BuilderContext context)
        where T : class, IOverload
    {
        return choice.Ambiguous.Count > 0
            || (choice.Selected is not null && !arguments.Where((argument, i) =>
                MayCombine(argument, context) && Target(Slot(choice, i, arguments.Count, context), context) is not null).Any());
    }

    private static IMistType Slot<T>(OverloadChoice<T> choice, int index, int count, BuilderContext context)
        where T : class, IOverload
    {
        var interner = context.ProgramModel.TypeInterner;
        var parameters = ValuePack.Expand(choice.Selected!.ParametersList, choice.Substitution, interner);
        var parameter = parameters[ValuePack.SlotOf(parameters, count, index)];

        return choice.Substitution.Apply(
            count != parameters.Count && ValuePack.ElementOf(parameter) is { } element ? element : parameter.Type, interner);
    }

    private static bool MayCombine(Expression value, BuilderContext context)
    {
        EnumType? shared = null;

        return isLiteral(value) && combines(value);

        static bool isLiteral(Expression part)
        {
            return part.Node is ArrayLiteralExpressionPrimaryNode || (Arms(part) is { Count: > 0 } arms && arms.All(isLiteral));
        }

        bool combines(Expression part)
        {
            if(Arms(part) is { } arms)
            {
                return arms.All(combines);
            }

            if(part.Node is ArrayLiteralExpressionPrimaryNode literal)
            {
                return literal.Elements is null || (Elements(part) is { Count: > 0 } elements && elements.All(combines));
            }

            return Compared(part, context) is { } flags && ReferenceEquals(shared ??= flags, flags);
        }
    }

    private static IReadOnlyList<Expression>? Arms(Expression value)
    {
        return value switch
        {
            SwitchExpression selection => [.. selection.Arms.Select(arm => arm.Result)],
            ErrorExpression { Children: [SwitchExpression selection] } => Arms(selection),
            _ => null,
        };
    }

    private static IReadOnlyList<Expression> Elements(Expression literal)
    {
        return literal switch
        {
            ArrayLiteralExpression array => array.Elements,
            FlagsLiteralExpression flags => flags.Elements,
            ErrorExpression failed => failed.Children,
            _ => [],
        };
    }

    internal static (T Bound, bool Failed) Trial<T>(Func<T> bind, BindingContext ctx, BuilderContext context)
    {
        T bound = default!;
        var enclosing = ctx.Scope;
        ctx.Scope = new BodyScope(enclosing);

        try
        {
            var withheld = context.Diagnostics.Withhold(() => bound = context.ProgramModel.Discarding(bind));
            withheld.Discard();

            return (bound, withheld.Occurrences.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        }
        finally
        {
            ctx.Scope = enclosing;
        }
    }
}