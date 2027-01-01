using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class RefinementAnalyzer
{
    private sealed partial class Proving
    {
        public void NeedChain(Constructor constructor, Constructor chained)
        {
            var arguments = constructor.ChainArgumentsList;
            var closings = ArgumentClosing.Of(context.Model.TypeInterner, arguments, constructor.ChainParameterTypes,
                chained.ParametersList, null, chained, null, null, null, constructor.ChainForm);
            var replay = ProofReplay.Empty;
            NeedArguments(ref replay, FactFlow.Nothing, arguments, closings, chained, chained.ParametersList, null);
        }

        private Check? Arguments(
            IReadOnlyList<Expression> arguments, IReadOnlyList<IMistType>? parameterTypes, IReadOnlyList<Parameter>? parameters,
            Expression? receiver = null, Method? callee = null, IReadOnlyCollection<SlotCapture>? exact = null,
            IEnumerable<IMistType>? stated = null, IReadOnlyList<ConstructedType>? path = null, Expression? invoked = null, CallForm? form = null)
        {
            var closings = ArgumentClosing.Of(context.Model.TypeInterner, arguments, parameterTypes, parameters, receiver, callee, exact, stated, path, form)
                .Where(argument => new ValueProof(argument.Value, argument.Target, argument.Value, argument.Meeting).Owed).ToList();
            if(closings.Count == 0)
            {
                return null;
            }

            return (state, ref replay, _) =>
            {
                if(invoked is null || !context.HasFailure(invoked))
                {
                    NeedArguments(ref replay, state, arguments, closings, callee, parameters, receiver);
                }
            };
        }

        private void NeedArguments(ref ProofReplay replay, FactState state, IReadOnlyList<Expression> arguments, IEnumerable<ArgumentClosing> closings,
            Method? callee, IReadOnlyList<Parameter>? parameters, Expression? receiver)
        {
            var reading = Reading.Of(state, arguments, callee?.SourceDeclaration ?? callee, ArgumentTargets.HasPack(parameters), this, receiver);
            foreach(var (argument, target, parameter, meeting, typeOnly) in closings)
            {
                if(typeOnly)
                {
                    NeedClosing(ref replay, state, argument.Type, target, argument.Node, [argument], meeting);
                    continue;
                }

                if(parameter is { IsFlattened: true } && PlainConstituent.Takes(target, argument, PlainEntry.Factory))
                {
                    NeedClosing(ref replay, state, argument, target, meeting);
                    continue;
                }

                Need(ref replay, state, argument, target, argument, onConstraint: parameter?.Name ?? RefinementFindings.Display(argument),
                    measured: Measured(receiver), reading: reading, meeting: meeting);
            }
        }

        private Check? Signature(FunctionReferenceExpression reference, IFunctionType target)
        {
            var written = SlotMeeting.Inside(reference.Captures, reference.TypeArguments);
            var signature = SlotMeeting.Fit with { WrittenSignatureCaptures = written };
            var taking = signature with { Exact = reference.Captures, Receiver = reference.Receiver, Inner = written, Path = reference.ReceiverPath };
            var pairs = target.ParameterTypes.Zip(reference.ClosedParameterTypes)
                .Select((pair, i) => (Source: pair.First, Target: pair.Second, Meeting: taking with { Declared = SlotIdentity.Declared(reference.Method, i) }));

            if(reference.ClosedReturnType is { } returned)
            {
                pairs = pairs.Append((returned, target.ReturnType, signature));
            }

            var checks = pairs.Where(pair => SlotIdentity.Owes(pair.Source, pair.Target)
                || SlotIdentity.OwesThrough(pair.Meeting.Receiver, pair.Target, pair.Meeting.Declared, pair.Meeting.Path)).ToList();
            if(checks.Count == 0)
            {
                return null;
            }

            return (state, ref replay, _) =>
            {
                foreach(var (source, met, meeting) in checks)
                {
                    if(source is not ErrorType && SlotIdentity.Judge(state, source, met, through: null, factReading, budget, Met(replay, meeting)) is { } unproven)
                    {
                        ReportClosing(ref replay, unproven, reference.Node, [reference]);
                        return;
                    }
                }
            };
        }

        private OperandCheck? Operands(BinaryExpression operation, Expression? stored = null)
        {
            var shift = BitwiseOperators.IsShift(operation.OperatorKind) && BitwiseOperators.Width(operation.Right.Type) > 0
                ? BitwiseOperators.Width(operation.Left.Type) : 0;
            var closer = SlotIdentity.Closer(operation);
            var operands = new List<ValueProof>();
            if(operation.ParameterTypes is [var left, var right])
            {
                add(operation.Left, left, 0);
                add(operation.Right, right, 1);
            }

            if(shift <= 0 && operands.Count == 0)
            {
                return null;
            }

            return (state, ref replay) =>
            {
                if(shift > 0)
                {
                    Need(state, operation.Right, new Requirement(Admitted.Between(0, shift - 1), []), operation.Right,
                        target: DiagnosticSnapshot.Type(operation.Right.Type, "shift count"));
                }

                foreach(var (operand, target, at, meeting) in operands)
                {
                    if(SlotIdentity.Judge(state, operand, target, factReading, budget, Met(replay, meeting)) is { } unproven)
                    {
                        ReportClosing(ref replay, unproven, at.Node, [operand]);
                        return false;
                    }

                    NeedRefinement(state, operand, target, at, RefinementFindings.Display(operand), measured: null, Reading.None, PlainEntry.Conversion,
                        position: ReferenceEquals(operand, stored) ? operation : null);
                }

                return true;
            };

            void add(Expression operand, IMistType target, int ordinal)
            {
                var meeting = new SlotMeeting([], Receiver: closer) { Declared = SlotIdentity.Declared(operation.Operator, ordinal) };
                var proof = new ValueProof(operand, target, operand, meeting);
                if(operand.Type is not ErrorType && (proof.Owed || TupleEntry.HoldsRefinedSlot(target)))
                {
                    operands.Add(proof);
                }
            }
        }
    }
}