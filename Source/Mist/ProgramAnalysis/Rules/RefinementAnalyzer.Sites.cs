using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class RefinementAnalyzer
{
    private sealed partial class Proving
    {
        private static IndexExpression AsWritten(IndexExpression index)
        {
            return (index.Receiver, index.Index) is (SpreadSourceExpression, _) or (_, SpreadSourceExpression)
                ? new IndexExpression(
                    index.Node, (index.Receiver as SpreadSourceExpression)?.Operand ?? index.Receiver,
                    (index.Index as SpreadSourceExpression)?.Operand ?? index.Index, index.Type)
                { ParameterType = index.ParameterType }
                : index;
        }

        private void NeedIndex(ref ProofReplay replay, FactState state, IndexExpression index)
        {
            if(index.IsRepeated)
            {
                return;
            }

            index = index.ParameterTypes is null ? AsWritten(index) : index;
            if(FactFlow.Refused(state, index.Receiver, lifted, factReading))
            {
                return;
            }

            if(index is { Indexer: { } accessor, ParameterTypes: not null })
            {
                var closings = ArgumentClosing.Of(context.Model.TypeInterner, index);
                NeedArguments(ref replay, state, index.Arguments, closings, null, accessor.ParametersList, index.Receiver);
                return;
            }

            var receiverType = Requirement.Unrefined(index.Receiver.Type);

            if(Lengths.IsRangeSlice(index))
            {
                NeedRange(state, index);
                return;
            }

            if((receiverType is ConstructedType { Definition: var definition, TypeArguments.Count: 2 } && Lengths.IsIndexable(definition))
                || (receiverType.FullyQualifiedName == "Standard.String" && RangeBound.IsIndex(index.Index.Type)))
            {
                var length = FactFlow.Length(state, index.Receiver, lifted);

                var known = Reaching(state, index, length);

                if(known is null)
                {
                    return;
                }

                var symbolic = new Requirement(Admitted.AtLeast(0), [new SymbolicBound("Length", ComparisonKind.LessThan)]);
                var required = Lengths.Shortest(length) is { } shortest ? new Requirement(Admitted.Between(0, shortest - 1), []) : symbolic;

                if(!Satisfied(known, symbolic, index.Receiver) && Proves(state, index.Index, symbolic, Reading.None, index.Receiver) is var proof and not Proven)
                {
                    Need(known, index.Index, Lengths.Exact(length) is null ? symbolic : required, onIndex: index.Receiver, alsoSatisfies: required, proof);
                }

                return;
            }

            if(index.Slice is { Method: { } slice } sliced)
            {
                var (start, length) = FactFlow.Range(state, index.Index, lifted) is { } range
                    ? Offsets(range, Counted(sliced.Count))
                    : (Admitted.Everything, Admitted.Everything);
                var shown = RefinementFindings.Display(index.Index);

                NeedSliceArguments(slice, sliced.Count, start, length, index.Index.Node, ($"the start of {shown}", $"the length of {shown}"), [index.Index]);
                return;
            }

            if(index.FromEnd is { } counted)
            {
                var written = index.Index is ImplicitConversionExpression conversion ? conversion.Operand : index.Index;
                var position = Admitted.Everything;

                if(written is UnaryExpression { OperatorKind: UnaryOperatorKind.FromEnd, Operand: var offset })
                {
                    if(ProvesFromEnd(state, index.Receiver, counted, offset))
                    {
                        return;
                    }

                    position = Counted(counted).Minus(Known(state, offset).Values);
                }

                NeedPosition(position, counted, written.Node, RefinementFindings.Display(written), [written]);
                return;
            }

            if(index.ParameterType is { } slot && ArgumentInput.SingleIndex(index) is { } parameter)
            {
                Need(ref replay, state, index.Index, slot, index.Index, onConstraint: parameter.Name, reading: Reading.ForReceiver(index.Receiver), meeting: new SlotMeeting(index.Captures, Receiver: index.Receiver) { Declared = parameter.Type, Path = OwnSlots.Path(index) });
            }
        }

        private bool ProvesFromEnd(FactState state, Expression receiver, CountedIndexer counted, Expression offset)
        {
            var position = new BinaryExpression(
                offset.Node, FactReading.Through(receiver, counted.Count), BinaryOperatorKind.Subtract, offset, Requirement.Unrefined(counted.Count.Type));

            return RefinementDestination.Bind(position.Type, counted.ParameterType).Candidates
                .Any(candidate => ProveRefinement(state, position, candidate, Reading.ForReceiver(receiver), measured: null) is Proven);
        }

        private static bool EntersRefined(ImplicitConversionExpression conversion)
        {
            return conversion.Operator is { Modifiers.IsIntrinsic: false } && Refined(conversion.ParameterType);
        }

        private static bool Refined(IMistType? type)
        {
            return type is UnionType union ? union.Constituents.Any(Refined) : type is not null && Requirement.Refined(type) is not null;
        }
    }
}