using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramModel.Construction.Binding;

internal static partial class OverloadFailure
{
    private sealed class ReportSite<T>(
        OverloadChoice<T> choice, IReadOnlyList<T> candidates, IReadOnlyList<Expression> arguments,
        string description, SyntaxNode node, DiagnosticBag diagnostics, ImmutableArray<Frame> frames) : IOverloadReportSite
        where T : class, IOverload
    {
        public int ArgumentCount => arguments.Count;
        public IOverloadDescriptionFamily Candidates => new Family<T>(candidates);
        public IOverloadDescriptionFamily TypeArgumentMismatch => new Family<T>(choice.TypeArgumentMismatch);
        public IOverloadDescriptionFamily Uninferred => new Family<T>(choice.Uninferred);
        public IOverloadDescriptionFamily Unresolvable => new Family<T>(choice.Unresolvable);
        public IOverloadDescriptionFamily Ambiguous => new Family<T>(choice.Ambiguous);
        public bool NoArityMatch => choice.NoArityMatch;
        public bool HasEnumRefusal => choice.RefusedEnum is not null;
        public bool HasConflict => choice.UninferredConflict is not null;

        public bool ArgumentFailed(int index)
        {
            return PriorFailure.Of(arguments[index]);
        }

        public void Arity()
        {
            ProjectedWithholding.Report(diagnostics,
                ProgramModelDiagnostics.NoApplicableOverload, node, frames,
                Callee(), new QuantityValue(arguments.Count), Quantities(OverloadReporting.Counts(Candidates, false)));
        }

        public void TypeArgumentCount()
        {
            ProjectedWithholding.Report(diagnostics,
                ProgramModelDiagnostics.TypeArgumentCountMismatch, node, frames,
                Callee(), Quantities(OverloadReporting.Counts(TypeArgumentMismatch, true)));
        }

        public void RefusedEnum()
        {
            ReportRefusedEnum(choice.RefusedEnum!, node, diagnostics, frames);
        }

        public void Conflict()
        {
            var conflict = choice.UninferredConflict!;
            var declared = choice.Uninferred[0].TypeParametersList;
            var spelled = TypeDisplay.Distinguished([conflict.Parameter, .. conflict.Bounds, .. declared]);
            ProjectedWithholding.Report(diagnostics,
                ProgramModelDiagnostics.TypeArgumentsConflict, node, frames,
                Callee(), DiagnosticSnapshot.Type(conflict.Parameter, spelled[0]),
                new SequenceValue(SlotKind.Type, [.. conflict.Bounds.Select((type, index) => (SlotValue)DiagnosticSnapshot.Type(type, spelled[index + 1]))], ItemPrefix: "'", ItemSuffix: "'"),
                new SequenceValue(SlotKind.Type, [.. declared.Select((type, index) => (SlotValue)DiagnosticSnapshot.Type(type, spelled[index + 1 + conflict.Bounds.Count]))], ItemPrefix: "'", ItemSuffix: "'"));
        }

        public void NotInferred()
        {
            ProjectedWithholding.Report(diagnostics,
                ProgramModelDiagnostics.TypeArgumentsNotInferred, node, frames,
                Callee(),
                new SequenceValue(SlotKind.Type, [.. choice.Uninferred[0].TypeParametersList.Select(parameter => (SlotValue)DiagnosticSnapshot.Type(parameter, parameter.Name))], ItemPrefix: "'", ItemSuffix: "'"));
        }

        public void CannotResolve()
        {
            ProjectedWithholding.Report(diagnostics,
                ProgramModelDiagnostics.UnresolvableOverload, node, frames, Callee(), Snapshot(choice.Unresolvable, OverloadDescriptions.Signatures(Unresolvable, false)));
        }

        public void Tied()
        {
            ProjectedWithholding.Report(diagnostics,
                ProgramModelDiagnostics.AmbiguousOverload, node, frames,
                Callee(), Snapshot(choice.Ambiguous, OverloadDescriptions.Tied(Ambiguous)));
        }

        private SymbolValue Callee()
        {
            return new SymbolValue(OverloadDescriptions.CalleeIdentity(Candidates), description);
        }

        private static SequenceValue Quantities(IReadOnlyList<int> counts)
        {
            return new SequenceValue(SlotKind.Quantity, [.. counts.Select(count => (SlotValue)new QuantityValue(count))]);
        }

        private static SequenceValue Snapshot(IReadOnlyList<T> selected, IReadOnlyList<OverloadDescription> signatures)
        {
            return new SequenceValue(SlotKind.Symbol,
                [.. signatures.Select(signature => DiagnosticSnapshot.Symbol(selected[signature.Index], signature.Spelling))]);
        }
    }
}