using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class RefinementAnalyzer
{
    private sealed partial class Proving
    {
        // Every site judged by Judge must participate here; nested bodies own independent entry facts.
        private bool NeedsFacts(FlowGraph graph, TupleRefinementSites tupleSites)
        {
            return graph.Blocks.SelectMany(block => block.Steps).Any(step => sites.OwesProof(step.Node) || step switch
            {
                { Kind: FlowStepKind.Evaluate, Node: Expression met }
                    when sites.TargetOf(met) is { OwesRefinement: true } owed && (Refined(owed.Type) || (owed.Plain == PlainEntry.Conversion && TupleEntry.HoldsRefinedSlot(owed.Type)))
                        && !EntersPlain(met, owed) => true,
                { Kind: FlowStepKind.Evaluate, Node: Expression element } when tupleSites.Judges(element) => true,
                { Node: ForEachStatement loop } => Iterated(loop) is { } read && OwesElement(read),
                { Node: TupleDeconstructionStatement deconstruction } => Deconstructed(deconstruction).Any(OwesElement),
                { Node: LocalDeclarationStatement { Local: SlotCapture } } => true,
                { Node: LocalDeclarationStatement declaration } => Refined(declaration.Local.Type) || SlotIdentity.OwesThroughOperands(declaration.Initializer, declaration.Local.Type)
                    || (declaration.Local.IsRef && SlotReads.HasSlots(declaration.Local.Type)),
                { Node: AssignmentExpression assignment } => Refined(assignment.Target.Type) || assignment.Target is IndexExpression || SlotIdentity.OwesThroughOperands(assignment.Value, assignment.Target.Type)
                    || StorageClosing.OwesThrough(assignment.Target, StorageClosing.Assigned(assignment, context.Model.TypeInterner)),
                { Node: CompoundAssignmentExpression compound } => Refined(compound.Target.Type) || compound.Target is IndexExpression
                    || Operates((BinaryExpression)context.Graphs.Compounds.LongForm(compound).Value) || StorageClosing.OwesThrough(compound.Target, StorageClosing.Stored(compound.Target)),
                { Node: SwapExpression or ReplaceExpression } => SourceWrite.Exchanged(step.Node).Any(written => Refined(written.Type) || written is IndexExpression)
                    || SourceWrite.ExchangePairs(step.Node).Any(store => SlotIdentity.OwesThroughOperands(store.Value, store.Target.Type) || StorageClosing.OwesThrough(store.Target, store.Target.Type)),
                { Node: BinaryExpression operation } => Operates(operation),
                { Node: ReturnStatement returned } => Refined(returned.TargetType) || SlotIdentity.OwesThroughOperands(returned.Value, returned.TargetType),
                { Node: IndexExpression } => true,
                { Node: InvocationExpression call } => Targets(call.ParameterTypes) || Flattened(call.Arguments, call.ParameterTypes, call.Parameters) || Owed(call.Arguments, call.ParameterTypes) || Lent(call.Parameters)
                    || call.ParameterTypes?.Where((type, i) => SlotIdentity.OwesThrough((call.Receiver as MemberAccessExpression)?.Receiver, type, SlotIdentity.Declared(call.Signature, i), OwnSlots.Path(call))).Any() == true,
                { Node: NewExpression creation } => Targets(creation.ParameterTypes) || Flattened(creation.Arguments, creation.ParameterTypes, creation.Constructor?.ParametersList) || Owed(creation.Arguments, creation.ParameterTypes) || Lent(creation.Constructor?.ParametersList),
                { Node: ObjectInitializerAssignment entry } => Refined(entry.TargetType) || Targets(entry.AddParameterTypes) || Flattened([entry.Value], entry.AddParameterTypes, entry.Add?.ParametersList)
                    || SlotIdentity.OwesThroughOperands(entry.Value, entry.TargetType) || Owed([entry.Value], entry.AddParameterTypes),
                { Node: CastExpression cast } => Refined(cast.ParameterType ?? cast.TargetType) || SlotIdentity.OwesThroughOperands(cast.Operand, cast.ParameterType ?? cast.TargetType),
                { Node: AsExpression { Kind: AsConversionKind.Widening } converted } => Refined(converted.TargetType),
                { Node: ImplicitConversionExpression conversion } => EntersRefined(conversion),
                { Node: FunctionReferenceExpression { Type: IFunctionType function } reference } => function.ParameterTypes.Zip(reference.ClosedParameterTypes).Any(pair => SlotIdentity.Owes(pair.First, pair.Second))
                    || SlotIdentity.Owes(reference.ClosedReturnType, function.ReturnType) || reference.ClosedParameterTypes.Where((type, i) => SlotIdentity.OwesThrough(reference.Receiver, type, SlotIdentity.Declared(reference.Method, i), reference.ReceiverPath)).Any(),
                _ => false,
            });
        }

        private void NeedExchanges(FactState state, Expression exchange, Lazy<ReplacementFacts> replacements)
        {
            Func<Expression, FactState?>? continuing = null;
            if(exchange is ReplaceExpression replace)
            {
                continuing = value => replacements.Value.AtWrite(value, replace);
                foreach(var (element, expected, meeting) in sites.Replaced(replace))
                {
                    if(continuing(element) is { } reached)
                    {
                        NeedClosing(reached, element, expected, meeting with { Continuing = continuing });
                    }
                }
            }

            foreach(var (target, value) in SourceWrite.ExchangePairs(exchange).Where(store => StorageLocations.NotAssignable(store.Target) is null))
            {
                var meeting = StorageClosing.Meeting(target, alike: exchange is SwapExpression) with { Continuing = continuing };
                Need(state, value, target.Type, value, onConstraint: RefinementFindings.Display(target), meeting: meeting);

                if(target is IndexExpression exchanged)
                {
                    NeedIndex(state, exchanged);
                }
            }
        }

        private static IndexExpression AsWritten(IndexExpression index)
        {
            return (index.Receiver, index.Index) is (SpreadSourceExpression, _) or (_, SpreadSourceExpression)
                ? new IndexExpression(
                    index.Node, (index.Receiver as SpreadSourceExpression)?.Operand ?? index.Receiver,
                    (index.Index as SpreadSourceExpression)?.Operand ?? index.Index, index.Type)
                { ParameterType = index.ParameterType }
                : index;
        }

        private void NeedIndex(FactState state, IndexExpression index)
        {
            if(index.IsRepeated)
            {
                return;
            }

            index = AsWritten(index);
            if(FactFlow.Refused(state, index.Receiver, lifted, factReading))
            {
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
                Need(state, index.Index, slot, index.Index, onConstraint: parameter.Name, reading: Reading.ForReceiver(index.Receiver), meeting: new SlotMeeting(index.Captures, Receiver: index.Receiver) { Declared = parameter.Type, Path = OwnSlots.Path(index) });
            }
        }

        private bool ProvesFromEnd(FactState state, Expression receiver, CountedIndexer counted, Expression offset)
        {
            var position = new BinaryExpression(
                offset.Node, FactReading.Through(receiver, counted.Count), BinaryOperatorKind.Subtract, offset, Requirement.Unrefined(counted.Count.Type));

            return Considered(counted.ParameterType, position.Type, value: null)
                .Exists(constituent => ProveRefinement(state, position, constituent, Reading.ForReceiver(receiver), measured: null) is Proven);
        }

        public void NeedArguments(
            FactState state, IReadOnlyList<Expression> arguments,
            IReadOnlyList<IMistType>? parameterTypes, IReadOnlyList<Parameter>? parameters, Expression? receiver = null, Method? callee = null,
            IReadOnlyCollection<SlotCapture>? exact = null, IEnumerable<IMistType>? stated = null, IReadOnlyList<ConstructedType>? path = null)
        {
            if(parameterTypes is null)
            {
                return;
            }

            var reading = Reading.Of(state, arguments, callee?.SourceDeclaration ?? callee, ArgumentTargets.HasPack(parameters), this, receiver);

            foreach(var closing in ArgumentClosing.Of(
                context.Model.TypeInterner, arguments, parameterTypes, parameters, receiver, callee, exact, stated, path))
            {
                var (argument, target, parameter, meeting, typeOnly) = closing;
                if(typeOnly)
                {
                    NeedClosing(state, argument.Type, target, argument.Node, [argument], meeting);
                    continue;
                }

                if(EntersPlain(closing))
                {
                    NeedClosing(state, argument, target, meeting);
                    continue;
                }

                Need(
                    state, argument, target, argument, onConstraint: parameter?.Name ?? RefinementFindings.Display(argument), measured: Measured(receiver),
                    reading: reading, meeting: meeting);
            }
        }

        public bool NeedOperands(FactState state, BinaryExpression operation, Expression? stored = null)
        {
            if(BitwiseOperators.IsShift(operation.OperatorKind) && BitwiseOperators.Width(operation.Left.Type) is > 0 and var width
                && BitwiseOperators.Width(operation.Right.Type) > 0)
            {
                Need(state, operation.Right, new Requirement(Admitted.Between(0, width - 1), []), operation.Right,
                    target: DiagnosticSnapshot.Type(operation.Right.Type, "shift count"));
            }

            if(operation.ParameterTypes is not [var left, var right])
            {
                return true;
            }

            var closer = SlotIdentity.Closer(operation);

            foreach(var (operand, target, declared) in new[] { (operation.Left, left, SlotIdentity.Declared(operation.Operator, 0)), (operation.Right, right, SlotIdentity.Declared(operation.Operator, 1)) })
            {
                var meeting = new SlotMeeting([], Receiver: closer) { Declared = declared };

                if(operand.Type is not ErrorType && SlotIdentity.Judge(state, operand, target, factReading, budget, Met(meeting)) is { } unproven)
                {
                    ReportClosing(unproven, operand.Node, [operand]);
                    return false;
                }

                if(operand.Type is not ErrorType)
                {
                    NeedRefinement(
                        state, operand, target, operand, RefinementFindings.Display(operand), measured: null, Reading.None, PlainEntry.Conversion,
                        position: ReferenceEquals(operand, stored) ? operation : null);
                }
            }

            return true;
        }

        private static bool Operates(BinaryExpression operation)
        {
            return BitwiseOperators.IsShift(operation.OperatorKind) || Targets(operation.ParameterTypes) || operation.ParameterTypes?.Any(TupleEntry.HoldsRefinedSlot) == true || SlotIdentity.Closer(operation) is not null || Owed([operation.Left, operation.Right], operation.ParameterTypes);
        }

        private static bool Lent(IReadOnlyList<Parameter>? parameters)
        {
            return parameters?.Any(parameter => parameter.Modifier.Direction is ByRefDirection.Ref or ByRefDirection.Out && SlotReads.HasSlots(parameter.Type)) == true;
        }

        private static bool Owed(IReadOnlyList<Expression> arguments, IReadOnlyList<IMistType>? types)
        {
            return types is not null && arguments.Any(argument => types.Any(type => SlotIdentity.OwesThroughOperands(argument, type)));
        }

        private bool Flattened(IReadOnlyList<Expression> arguments, IReadOnlyList<IMistType>? types, IReadOnlyList<Parameter>? parameters)
        {
            return ArgumentTargets.HasPack(parameters)
                && ArgumentClosing.Of(context.Model.TypeInterner, arguments, types, parameters, null, null, null, null, null).Any(argument => Refined(argument.Target) && !EntersPlain(argument));
        }

        private static bool EntersPlain(ArgumentClosing closing)
        {
            return closing is { Parameter.IsFlattened: true, TypeOnly: false } && PlainConstituent.Takes(closing.Target, closing.Value, PlainEntry.Factory);
        }

        private static bool EntersPlain(Expression value, ClosingSites.Target owed)
        {
            return PlainConstituent.Takes(owed.Type, value, owed.Plain);
        }

        private static bool Targets(IReadOnlyList<IMistType>? types)
        {
            return types?.Any(Refined) == true;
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