using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class RefinementAnalyzer
{
    private sealed partial class Proving
    {
        private Check? Stores(Expression site, IReadOnlyList<SourceWrite> writes)
        {
            Check? checks = null;
            if(site is ReplaceExpression replace)
            {
                foreach(var (element, expected, meeting) in sites.Replaced(replace))
                {
                    checks += (_, ref replay, replacements) =>
                    {
                        if(replacements.Value.AtWrite(element, replace) is { } reached)
                        {
                            NeedClosing(ref replay, reached, element, expected, meeting with { Continuing = value => replacements.Value.AtWrite(value, replace) });
                        }
                    };
                }
            }

            foreach(var write in writes)
            {
                if(StorageLocations.NotAssignable(write.Target) is null)
                {
                    checks += Store(write);
                }
            }

            if(checks is null || site is not (SwapExpression or ReplaceExpression))
            {
                return checks;
            }

            return (state, ref replay, replacements) =>
            {
                if(!context.HasFailure(site))
                {
                    checks(state, ref replay, replacements);
                }
            };
        }

        private Check? Store(SourceWrite write)
        {
            var location = write.Target;
            var value = write.Computed(context.Graphs.Compounds);
            var target = write.Site switch
            {
                AssignmentExpression assignment => StorageClosing.Assigned(assignment, context.Model.TypeInterner),
                CompoundAssignmentExpression => StorageClosing.Stored(location),
                _ => location.Type,
            };
            var proof = new ValueProof(value, target, write.Kind == WriteKind.Compound ? write.Site : value,
                StorageClosing.Meeting(location, alike: write.Kind == WriteKind.Swap));
            var operands = write.Kind == WriteKind.Compound ? Operands((BinaryExpression)value, location) : null;
            var index = write.Coalescing ? null : location as IndexExpression;
            var owed = proof.Owed;
            if(!owed && operands is null && index is null)
            {
                return null;
            }

            return (state, ref replay, replacements) =>
            {
                if(write.Site is CompoundAssignmentExpression compound)
                {
                    state = CompoundValue(state, compound, write, (BinaryExpression)value);
                }

                if(operands?.Invoke(state, ref replay) != false && owed)
                {
                    var meeting = write.Site is ReplaceExpression replace
                        ? proof.Meeting with { Continuing = part => replacements.Value.AtWrite(part, replace) }
                        : proof.Meeting;
                    Need(ref replay, state, proof.Value, proof.Target, proof.At, onConstraint: RefinementFindings.Display(location),
                        meeting: meeting, plain: write.Kind == WriteKind.Compound ? PlainEntry.None : PlainEntry.Factory);
                }

                if(index is not null)
                {
                    NeedIndex(ref replay, state, index);
                }
            };
        }
    }
}