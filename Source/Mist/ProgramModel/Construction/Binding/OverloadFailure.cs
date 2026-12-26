using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class OverloadFailure
{
    public static ErrorExpression Retain<T>(
        OverloadChoice<T> choice,
        IReadOnlyList<T> candidates,
        IReadOnlyList<Expression> arguments,
        string description,
        Storm.Runtime.SyntaxNode node,
        DiagnosticBag diagnostics,
        IReadOnlyList<Expression>? children = null,
        ImmutableArray<Frame> frames = default)
        where T : class, IOverload
    {
        var retained = children ?? arguments;

        return choice.FailedEarlier
            ? new ErrorExpression(node, retained)
            : Retain(retained, node, diagnostics, () => Report(choice, candidates, arguments, description, node, diagnostics, frames));
    }

    public static ErrorExpression Retain(
        IReadOnlyList<Expression> retained, Storm.Runtime.SyntaxNode node, DiagnosticBag diagnostics, Action report)
    {
        if(retained.Any(PriorFailure.Of))
        {
            return new ErrorExpression(node, retained);
        }

        if(retained.Any(FailureDependency.NeedsAnalysis))
        {
            var pending = diagnostics.Withhold(report);
            var diagnostic = pending.Occurrences.Single();
            pending.Discard();
            return new ErrorExpression(node, retained, diagnostic);
        }

        report();
        return new ErrorExpression(node, retained);
    }

    /// <summary>
    /// Reports whichever failure a null <see cref="OverloadChoice{T}.Selected"/> stands for. One place for
    /// all of them rather than a test per call site: every failure member but the one that fired is empty,
    /// so a site examining only some of them reports a tie between no candidates at all.
    /// </summary>
    /// <param name="description">
    /// Names the callee, and appears mid-sentence in every message, so it is lower case and carries
    /// its own kind: <c>method 'Format'</c>.
    /// </param>
    public static void Report<T>(
        OverloadChoice<T> choice,
        IReadOnlyList<T> candidates,
        IReadOnlyList<Expression> arguments,
        string description,
        Storm.Runtime.SyntaxNode node,
        DiagnosticBag diagnostics,
        ImmutableArray<Frame> frames = default)
        where T : class, IOverload
    {
        if(arguments.Any(PriorFailure.Of)
            || (candidates.Count > 0 && candidates.All(candidate => candidate.ParametersList.Any(parameter => parameter.IsFailed))))
        {
            return;
        }

        frames = frames.IsDefault ? [] : frames;

        if(choice.NoArityMatch)
        {
            ProjectedWithholding.Report(diagnostics,
                ProgramModelDiagnostics.NoApplicableOverload, node, frames,
                SnapshotCallee(candidates, description), new QuantityValue(arguments.Count),
                new SequenceValue(SlotKind.Quantity, [.. candidates.Select(candidate => candidate.ParametersList.Count).Distinct().Order().Select(arity => (SlotValue)new QuantityValue(arity))]));

            return;
        }

        if(choice.TypeArgumentMismatch.Count > 0)
        {
            ProjectedWithholding.Report(diagnostics,
                ProgramModelDiagnostics.TypeArgumentCountMismatch, node, frames,
                SnapshotCallee(candidates, description),
                new SequenceValue(SlotKind.Quantity, [.. choice.TypeArgumentMismatch.Select(candidate => candidate.TypeParametersList.Count).Distinct().Order().Select(arity => (SlotValue)new QuantityValue(arity))]));

            return;
        }

        if(choice.RefusedEnum is { } refusal)
        {
            ReportRefusedEnum(refusal, node, diagnostics, frames);

            return;
        }

        if(choice.UninferredConflict is { } conflict)
        {
            var declared = choice.Uninferred[0].TypeParametersList;
            var spelled = TypeDisplay.Distinguished([conflict.Parameter, .. conflict.Bounds, .. declared]);
            ProjectedWithholding.Report(diagnostics,
                ProgramModelDiagnostics.TypeArgumentsConflict, node, frames,
                SnapshotCallee(candidates, description), DiagnosticSnapshot.Type(conflict.Parameter, spelled[0]),
                new SequenceValue(SlotKind.Type, [.. conflict.Bounds.Select((type, index) => (SlotValue)DiagnosticSnapshot.Type(type, spelled[index + 1]))], ItemPrefix: "'", ItemSuffix: "'"),
                new SequenceValue(SlotKind.Type, [.. declared.Select((type, index) => (SlotValue)DiagnosticSnapshot.Type(type, spelled[index + 1 + conflict.Bounds.Count]))], ItemPrefix: "'", ItemSuffix: "'"));

            return;
        }

        if(choice.Uninferred.Count > 0)
        {
            ProjectedWithholding.Report(diagnostics,
                ProgramModelDiagnostics.TypeArgumentsNotInferred, node, frames,
                SnapshotCallee(candidates, description),
                new SequenceValue(SlotKind.Type, [.. choice.Uninferred[0].TypeParametersList.Select(parameter => (SlotValue)DiagnosticSnapshot.Type(parameter, parameter.Name))], ItemPrefix: "'", ItemSuffix: "'"));

            return;
        }

        if(choice.Unresolvable.Count > 0)
        {
            ProjectedWithholding.Report(diagnostics,
                ProgramModelDiagnostics.UnresolvableOverload, node, frames,
                SnapshotCallee(candidates, description), SnapshotSignatures(choice.Unresolvable));

            return;
        }

        ProjectedWithholding.Report(diagnostics,
            ProgramModelDiagnostics.AmbiguousOverload, node, frames,
            SnapshotCallee(candidates, description), SnapshotTied(choice.Ambiguous));
    }

    internal static void ReportRefusedEnum(
        EnumBoundRefusal refusal, Storm.Runtime.SyntaxNode node, DiagnosticBag diagnostics, ImmutableArray<Frame> frames)
    {
        ProjectedWithholding.Report(diagnostics,
            ProgramAnalysisDiagnostics.ConstraintNotSatisfied, refusal.Node ?? node, frames,
            DiagnosticSnapshot.Type(refusal.Argument), new OptionalValue(SlotKind.Type, DiagnosticSnapshot.Type(refusal.Bound)),
            new OptionalValue(SlotKind.Name, null), new NameValue(refusal.Parameter.Name),
            new OptionalValue(SlotKind.Name, new NameValue($" because {refusal.Reason}")));
    }

    /// <summary>
    /// The tied candidates as parameter lists, spelled the way source spells types, so the reader can
    /// match them against what they wrote.
    /// </summary>
    internal static string DescribeSignatures<T>(IReadOnlyList<T> candidates)
        where T : class, IOverload
    {
        return string.Join(", ", candidates.Select(candidate => DescribeSignature(candidate)));
    }

    internal static IEnumerable<IReadOnlyList<T>> PrintAlike<T>(IReadOnlyList<T> candidates, bool forResolution = false)
        where T : class, IOverload
    {
        return candidates.GroupBy(candidate => DescribeSignature(candidate, forResolution: forResolution), StringComparer.Ordinal)
            .Where(alike => alike.Count() > 1)
            .Select(alike => alike.ToList());
    }

    private static string DescribeSignature(IOverload candidate, bool qualified = false, bool conditioned = false, bool forResolution = false)
    {
        string spell(IMistType type)
        {
            if(forResolution)
            {
                return TypeDisplay.Mist(type);
            }

            return qualified ? TypeDisplay.QualifiedMist(type, writtenArguments: null) : TypeDisplay.Diagnostic(type);
        }

        var signature = $"({string.Join(", ", candidate.ParametersList.Select(parameter => spell(parameter.Type)))})";
        if(candidate is not Method method || (!conditioned && !SpellsConditions(method)))
        {
            return signature;
        }

        var clauses = method.TypeParametersList.Concat(method.EnclosingConditions).Where(parameter => parameter.ConstraintsList.Count > 0)
            .Select(parameter => parameter.IsCopied ? $" where a stored {parameter.Name} can be copied" : $" where {parameter.Name} : {string.Join(", ", parameter.ConstraintsList.Select(constraint => constraint switch
            {
                TypeConstraint bound => spell(bound.ConstraintType),
                ConstructorConstraint constructor => $"new({string.Join(", ", constructor.ParameterTypes.Select(spell))})",
                _ => constraint.Kind.ToString().ToLowerInvariant(),
            }))}");
        return signature + string.Concat(clauses);
    }

    internal static bool SpellsConditions(IOverload candidate)
    {
        return candidate is Method method && (method.ConstraintOverloadName is not null || method.EnclosingConditions.Count > 0);
    }

    private static SymbolValue SnapshotCallee<T>(IReadOnlyList<T> candidates, string description)
        where T : class, IOverload
    {
        return new SymbolValue(string.Join("|", candidates.Select(candidate => DiagnosticSnapshot.Symbol(candidate, "").Identity)), description);
    }

    private static SequenceValue SnapshotTied<T>(IReadOnlyList<T> tied)
        where T : class, IOverload
    {
        var qualified = PrintAlike(tied).Any();

        return tied.Any(candidate => ExtensionRanking.InDifferentNamespaces(tied[0], candidate))
            ? new SequenceValue(SlotKind.Symbol, [.. tied.OfType<Method>().Select(method =>
                DiagnosticSnapshot.Symbol(method, $"{method.ReceiverBlock?.NamespaceName}.{method.Name}{DescribeSignature(method, qualified)}"))])
            : SnapshotSignatures(tied, qualified);
    }

    private static SequenceValue SnapshotSignatures<T>(IReadOnlyList<T> candidates, bool qualified = false)
        where T : class, IOverload
    {
        var conditioned = InheritedConditions.SetApart(candidates);
        return new SequenceValue(SlotKind.Symbol,
            [.. candidates.Select(candidate => DiagnosticSnapshot.Symbol(candidate, DescribeSignature(candidate, qualified, conditioned)))]);
    }
}