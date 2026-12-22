using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// The constructor constraints of a type parameter are the overloads <c>new T(...)</c> selects from. Where no
/// constraint takes the arguments by Mist's conversions there are no candidates, so the arguments keep their own
/// types; unless they cannot be bound that way either, when the ordinary selection says what is wrong with them.
/// </summary>
internal static class TypeParameterConstruction
{
    public static IReadOnlyList<Constructor> Candidates(
        TypeParameter parameter, ArgumentListNode? argumentList, SyntaxNode node, BindingContext ctx, BuilderContext context)
    {
        var declared = ConstructorConstraintSelection.Overloads(parameter);

        if(argumentList is null || declared.Count == 0 || parameter.HasInvalidConstraints
            || argumentList.Arguments.Prepend(argumentList.Argument).Any(argument => argument is RefArgumentArgumentNode))
        {
            return [];
        }

        return IsSettled(parameter, declared, argumentList, node, ctx, context) || !BindsUntargeted(parameter, argumentList, node, ctx, context)
            ? declared
            : [];
    }

    private static bool IsSettled(
        TypeParameter parameter, IReadOnlyList<Constructor> declared, ArgumentListNode argumentList, SyntaxNode node,
        BindingContext ctx, BuilderContext context)
    {
        var (arguments, choice, failed) = Trial(parameter, declared, argumentList, node, ctx, context);

        return choice.Ambiguous.Count > 0
            || (!failed && choice.Selected is { } selected && arguments.Zip(selected.ParametersList).All(pair =>
                pair.First is not SpreadExpression
                && Assignability.Judge(pair.First, pair.Second.Type, context.ProgramModel.TypeInterner) is null));
    }

    private static bool BindsUntargeted(
        TypeParameter parameter, ArgumentListNode argumentList, SyntaxNode node, BindingContext ctx, BuilderContext context)
    {
        var (arguments, _, failed) = Trial(parameter, [], argumentList, node, ctx, context);

        return !failed && !arguments.Any(argument => argument is ErrorExpression);
    }

    private static (IReadOnlyList<Expression> Arguments, OverloadChoice<Constructor> Choice, bool Failed) Trial(
        TypeParameter parameter, IReadOnlyList<Constructor> candidates, ArgumentListNode argumentList, SyntaxNode node,
        BindingContext ctx, BuilderContext context)
    {
        IReadOnlyList<Expression> arguments = [];
        OverloadChoice<Constructor> choice = null!;
        var enclosing = ctx.Scope;
        ctx.Scope = new BodyScope(enclosing);
        var trial = context.Diagnostics.Withhold(() => (arguments, _, choice) = context.ProgramModel.Discarding(
            () => ExpressionBinder.BindConstructorCall(parameter, argumentList, node, ctx, context, candidates)));
        ctx.Scope = enclosing;
        var failed = trial.Occurrences.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        trial.Discard();

        return (arguments, choice, failed);
    }
}