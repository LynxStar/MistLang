using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Targets come from the binder and <see cref="ArgumentTargets"/>; conversion decisions belong to
/// <see cref="Assignability"/>. Report at the value because that is what must change.
/// </summary>
internal sealed class AssignabilityAnalyzer : IProgramAnalyzer
{
    public string Id => "assignability-core";

    public void Analyze(AnalysisContext context)
    {
        var interner = context.Model.TypeInterner;
        var lent = SlotBorrowArguments.All(context).Select(site => site.Argument).ToHashSet(ReferenceEqualityComparer.Instance);

        foreach(var node in context.Nodes)
        {
            switch(node)
            {
                case LocalDeclarationStatement { Initializer: ReplaceExpression { IsTake: true } take } local:
                    if(ExchangeDecision.NotAnOperand(take.Slot) is null && !Assignability.Identical(take.Type, local.Local.Type))
                    {
                        context.Report(
                            ProgramAnalysisDiagnostics.TakeDeclarationTypeDiffers, take.Slot.Node, [take],
                            new NameValue(local.Local.Name), RefinementFindings.Snapshot(local.Local.Type), RefinementFindings.Snapshot(take.Type));
                    }

                    break;

                case SwapExpression swap when ExchangeDecision.NotAnOperand(swap.Left) is null && ExchangeDecision.NotAnOperand(swap.Right) is null
                    && !Assignability.Identical(swap.Left.Type, swap.Right.Type):
                    context.Report(
                        ProgramAnalysisDiagnostics.SwapTypesDiffer, swap.Node, [swap.Left, swap.Right],
                        RefinementFindings.Snapshot(swap.Left.Type), RefinementFindings.Snapshot(swap.Right.Type));
                    break;

                case ImplicitConversionExpression conversion when Assignability.JudgeSelection(conversion.AmbiguousOperators.Count) is { } ambiguity:
                    context.Report(
                        ambiguity,
                        conversion.Node,
                        [conversion, conversion.Operand],
                        DiagnosticSnapshot.Type(conversion.Operand.Type),
                        DiagnosticSnapshot.Type(conversion.TargetType),
                        new SequenceValue(SlotKind.Symbol, [.. conversion.AmbiguousOperators.Select(candidate => DiagnosticSnapshot.Symbol(candidate, CastAnalyzer.Signature(candidate)))]));
                    break;
            }

            foreach(var target in ValueTargets.Of(node, interner).Where(target => target.Value is null || !lent.Contains(target.Value)))
            {
                Check(context, target);
            }
        }

        foreach(var type in context.Types)
        {
            foreach(var target in ValueTargets.Declared(type, interner).Where(target => target.Value is null || !lent.Contains(target.Value)))
            {
                Check(context, target);
            }
        }

        foreach(var block in context.Extensions)
        {
            foreach(var target in ValueTargets.Getters(block))
            {
                Check(context, target);
            }
        }
    }

    private static void Check(AnalysisContext context, ValueTarget target)
    {
        var interner = context.Model.TypeInterner;
        var descriptor = target.Value is { } value
            ? Assignability.Judge(value, target.To, interner) ?? Assignability.Boxing(value.Type, target.To, interner)
            : Assignability.Judge(target.From, target.To, interner) ?? Assignability.Boxing(target.From, target.To, interner);

        if(descriptor is not null && target.At is { } at && !UnheldCopies.Report(context, target.From, target.To, at, target.About))
        {
            context.Report(descriptor, at, target.About, DiagnosticSnapshot.Type(target.From), DiagnosticSnapshot.Type(target.To));
        }
    }
}