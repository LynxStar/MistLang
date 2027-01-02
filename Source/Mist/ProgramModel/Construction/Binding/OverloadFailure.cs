using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Construction.Binding;

internal static partial class OverloadFailure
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
        var site = new RetentionSite(retained, diagnostics, () => Report(choice, candidates, arguments, description, node, diagnostics, frames));
        _ = OverloadRetention.Retain(choice.FailedEarlier, site);
        return new ErrorExpression(node, retained, site.Pending);
    }

    public static ErrorExpression Retain(
        IReadOnlyList<Expression> retained, Storm.Runtime.SyntaxNode node, DiagnosticBag diagnostics, Action report)
    {
        var site = new RetentionSite(retained, diagnostics, report);
        _ = OverloadRetention.Retain(false, site);
        return new ErrorExpression(node, retained, site.Pending);
    }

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
        OverloadReporting.Report(new ReportSite<T>(choice, candidates, arguments, description, node, diagnostics, frames.IsDefault ? [] : frames));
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

    internal static string DescribeSignatures<T>(IReadOnlyList<T> candidates)
        where T : class, IOverload
    {
        var family = new Family<T>(candidates);
        return string.Join(", ", Enumerable.Range(0, family.Count).Select(index => OverloadDescriptions.Describe(family, index, false, false, false)));
    }

    internal static IEnumerable<IReadOnlyList<T>> PrintAlike<T>(IReadOnlyList<T> candidates, bool forResolution = false)
        where T : class, IOverload
    {
        // Grouping snapshots references only when enumeration starts, so each enumeration sees the current family.
        var snapshot = candidates.ToArray();
        foreach(var group in OverloadDescriptions.Group(new Family<T>(snapshot), forResolution))
        {
            yield return group.Select(index => snapshot[index]).ToList();
        }
    }

    internal static bool SpellsConditions(IOverload candidate)
    {
        return OverloadDescriptions.SpellsConditions(new Family<IOverload>([candidate]), 0);
    }
}