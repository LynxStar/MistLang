using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// A parameter's <c>where</c> is its anonymous refined type: checking belongs at the call, with no runtime
/// callee guard. <see cref="FactFlow"/> supplies path knowledge; exact literals also decide supported real,
/// string and regex predicates. A predicate with neither an interval nor a sound literal decision requires
/// a value already of that refinement, or a preceding <c>is</c> test. A refused declaration owes no further proof.
/// </summary>
internal sealed partial class RefinementAnalyzer(TimeSpan matchLimit, Budget budget, int alternativeCap = Bag.AlternativeCap) : IProgramAnalyzer
{
    public string Id => "refinement-proving";

    public void Analyze(AnalysisContext context)
    {
        var lifted = new LiftedReturns(context.GraphOf);
        var effects = new FieldEffects();
        var sites = ClosingSites.Of(context);
        var registry = context.Model.ConstructorConstraintClosures;
        var closings = registry.Closings.Concat(registry.OpenClosings)
            .Where(closing => closing.Parameter is { IsDependent: true, IsPack: false } && context.IsInSource(closing.Node)).ToList();
        var bodies = context.Bodies.Select(root => (Root: root, Graph: context.GraphOf(root))).ToList();
        var reading = new FactReading(lifted);
        var written = new WrittenClosings(closings, bodies.Select(body => body.Graph),
            (closing, state) => JudgeClosing(context, closing, state, reading));

        foreach(var (root, graph) in bodies)
        {
            new Proving(context, lifted, effects, BodyHolders.Of(root.Root), matchLimit, budget, alternativeCap, sites, written).Judge(
                graph, FactFlow.Nothing, root.Member switch
                {
                    Method method => method.ParametersList,
                    Indexer indexer => indexer.ParametersList,
                    _ => [],
                });
        }

        foreach(var method in ReturningLengths(context))
        {
            new Proving(context, lifted, effects, BodyHolders.None, matchLimit, budget, alternativeCap).NeedReturnLength(method);
        }

        foreach(var list in context.Nodes.OfType<ListPattern>())
        {
            if(list.Reads is { } reads)
            {
                new Proving(context, lifted, effects, BodyHolders.None, matchLimit, budget, alternativeCap).NeedElements(list, reads);
            }

            if(list.Slice is { Method: { } slice } sliced)
            {
                new Proving(context, lifted, effects, BodyHolders.None, matchLimit, budget, alternativeCap).NeedSliceElements(list, sliced, slice);
            }
        }

        written.JudgeRemaining();

        foreach(var concrete in context.Types.OfType<ConcreteType>())
        {
            RefinementContracts.Judge(context, concrete, lifted);

            foreach(var constructor in concrete.ConstructorsList)
            {
                if(constructor is { ChainedConstructor: { } chained, DeclarationNode: { } declared } && context.IsInSource(declared))
                {
                    new Proving(context, lifted, effects, BodyHolders.None, matchLimit, budget, alternativeCap).NeedArguments(
                        FactFlow.Nothing, constructor.ChainArgumentsList, constructor.ChainParameterTypes, chained.ParametersList, callee: chained);
                }
            }
        }
    }

    private sealed partial class Proving(
        AnalysisContext context, LiftedReturns lifted, FieldEffects effects, BodyHolders holders, TimeSpan matchLimit, Budget budget, int alternativeCap,
        ClosingSites? sites = null, WrittenClosings? written = null)
    {
        private readonly ClosingSites sites = sites ?? ClosingSites.None;

        public void Judge(FlowGraph graph, FactState entry, IReadOnlyList<Parameter>? parameters = null)
        {
            var checks = written?.ReplayIn(graph);
            if(checks is null && !NeedsFacts(graph))
            {
                foreach(var nested in graph.Nested.Values)
                {
                    JudgeNested(nested);
                }

                return;
            }

            entry = Prepare(entry with { Unseen = holders.Unseen }, graph, parameters ?? []);
            var flow = new FactFlow(holders, lifted, effects, graph, alternativeCap);
            var solution = FlowSolution<FactState>.Solve(graph, flow, entry);
            solution.Replay((state, step) => Replayed(graph, flow, state, step), checks);
        }

        private void JudgeNested(FlowGraph graph)
        {
            new Proving(context, lifted, effects, holders, matchLimit, budget, alternativeCap, sites, written).Judge(graph, FactFlow.Nothing);
        }

        private void Judge(FlowGraph graph, FactState state, FlowStep step)
        {
            if(step is { Kind: FlowStepKind.Evaluate, Node: Expression met } && sites.TargetOf(met) is { } closing)
            {
                NeedClosing(state, met, closing);
            }

            if(step is { Kind: FlowStepKind.Evaluate, Node: Expression evaluated })
            {
                NeedReceived(state, evaluated);
            }

            switch(step)
            {
                case { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement { Local: SlotCapture capture, Initializer: { } captured } }:
                    if(Sized(capture) is { } owed)
                    {
                        Need(state, captured, owed, captured, target: DiagnosticSnapshot.Type(capture.Type));
                    }
                    else
                    {
                        Need(state, captured, capture.Type, captured, reading: Reading.ForClosing(sites.ClosingOf(capture), bound => Later(state, capture, bound)));
                    }

                    NeedRelations(state, capture);
                    break;

                case { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement { Initializer: { } initializer } declaration }:
                    Need(state, initializer, declaration.Local.Type, initializer, meeting: declaration.Local.IsRef ? SlotMeeting.Equal : null);
                    break;

                case { Kind: FlowStepKind.Introduce, Node: ForEachStatement { ElementConversion: null } loop } when EnumerableElement.Of(loop.Collection.Type) is { } element:
                    NeedClosing(state, element, loop.Variable.Type, loop.Collection.Node, [loop.Collection]);
                    break;

                case { Kind: FlowStepKind.Introduce, Node: TupleDeconstructionStatement deconstruction, Variable: { } introduced }:
                    foreach(var (element, declared) in Deconstructed(deconstruction).Where(pair => ReferenceEquals(pair.Target, introduced)))
                    {
                        NeedClosing(state, element, declared.Type, deconstruction.Initializer.Node, [deconstruction.Initializer]);
                    }

                    break;

                case { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression assignment }
                    when StorageLocations.NotAssignable(assignment.Target) is null:
                    Need(state, assignment.Value, assignment.IsCoalescing ? StorageLocations.AssignedType(assignment, context.Model.TypeInterner) : Stored(assignment.Target), assignment.Value, onConstraint: RefinementFindings.Display(assignment.Target), meeting: new SlotMeeting(SlotCapture.Of(assignment.Target), Receiver: Through(assignment.Target)) { Declared = Declared(assignment.Target) });

                    if(!assignment.IsCoalescing && assignment.Target is IndexExpression written)
                    {
                        NeedIndex(state, written);
                    }

                    break;

                case { Kind: FlowStepKind.Evaluate, Node: CompoundAssignmentExpression compound }
                    when StorageLocations.NotAssignable(compound.Target) is null:
                    var result = CompoundValue(ref state, compound);
                    if(NeedOperands(state, (BinaryExpression)result))
                    {
                        Need(state, result, Stored(compound.Target), compound, onConstraint: RefinementFindings.Display(compound.Target), meeting: new SlotMeeting(SlotCapture.Of(compound.Target), Receiver: Through(compound.Target)) { Declared = Declared(compound.Target) });
                    }

                    if(compound.Target is IndexExpression incremented)
                    {
                        NeedIndex(state, incremented);
                    }

                    break;

                case { Kind: FlowStepKind.Evaluate, Node: SwapExpression or ReplaceExpression } when !context.HasFailure((Expression)step.Node):
                    foreach(var (target, value) in Exchanges.Stores(step.Node).Where(store => StorageLocations.NotAssignable(store.Target) is null))
                    {
                        Need(state, value, target.Type, value, onConstraint: RefinementFindings.Display(target), meeting: Exchanged(step.Node, target));

                        if(target is IndexExpression exchanged)
                        {
                            NeedIndex(state, exchanged);
                        }
                    }

                    break;

                case { Kind: FlowStepKind.Evaluate, Node: ReturnStatement { Value: { } value, TargetType: { } target } }:
                    Need(state, value, target, value);
                    break;

                case { Kind: FlowStepKind.Evaluate, Node: BinaryExpression { Operator.Modifiers.IsIntrinsic: false } operation }:
                    _ = NeedOperands(state, operation);
                    break;

                case { Kind: FlowStepKind.Evaluate, Node: IndexExpression index }:
                    NeedIndex(state, index);
                    break;

                case { Kind: FlowStepKind.Evaluate, Node: InvocationExpression call }:
                    NeedArguments(
                        state, call.Arguments, call.ParameterTypes, call.Parameters, (call.Receiver as MemberAccessExpression)?.Receiver, call.Signature,
                        [.. call.Captures, .. (call.Receiver as MemberAccessExpression)?.Captures ?? []], ClosingSites.Stated(call));
                    break;

                case { Node: NewExpression construction }
                    when step.Kind == (construction.Initializer.Count > 0 ? FlowStepKind.Run : FlowStepKind.Evaluate):
                    NeedArguments(state, construction.Arguments, construction.ParameterTypes, construction.Constructor?.ParametersList, callee: construction.Constructor, exact: construction.Captures, stated: ClosingSites.Stated(construction));
                    break;

                case { Kind: FlowStepKind.Evaluate, Node: ObjectInitializerAssignment { IsTargetFailed: false, Add: { } add } element }:
                    NeedArguments(state, [element.Value], element.AddParameterTypes, add.ParametersList, callee: add, exact: sites.CreatorOf(element), stated: sites.StatedFor(element));
                    break;

                case { Kind: FlowStepKind.Evaluate, Node: ObjectInitializerAssignment { IsTargetFailed: false, TargetType: { } member } entry }:
                    Need(state, entry.Value, member, entry.Value, onConstraint: entry.MemberName, meeting: new SlotMeeting(sites.CreatorOf(entry)) { Inner = SlotMeeting.Inside(sites.CreatorOf(entry), sites.StatedFor(entry)) });
                    break;

                case { Kind: FlowStepKind.Evaluate, Node: FunctionReferenceExpression { Type: IFunctionType target } reference }:
                    NeedSignature(state, reference, target);
                    break;

                case { Kind: FlowStepKind.Evaluate, Node: CastExpression cast } when CastAnalyzer.Converts(context, cast):
                    Need(state, cast.Operand, cast.ParameterType ?? cast.TargetType, cast);
                    break;

                case { Kind: FlowStepKind.Evaluate, Node: LambdaExpression or AsyncBlockExpression or LocalFunctionStatement } when graph.Nested.TryGetValue(step.Node, out var nested):
                    JudgeNested(nested);
                    break;
            }
        }

        private void NeedIndex(FactState state, IndexExpression index)
        {
            if(FactFlow.Refused(state, index.Receiver, lifted))
            {
                return;
            }

            var receiverType = index.Receiver.Type is TypeAlias { AliasedType: { } aliased } ? aliased : index.Receiver.Type;

            if((receiverType is ConstructedType { Definition: var definition, TypeArguments.Count: 2 } && Lengths.IsIndexable(definition))
                || (receiverType.FullyQualifiedName == "Standard.String" && RangeBound.IsIndex(index.Index.Type)))
            {
                var length = FactFlow.Length(state, index.Receiver, lifted);

                if(Lengths.IsRangeSlice(index))
                {
                    NeedRange(state, index, length);
                    return;
                }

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

            if(Lengths.IsRangeSlice(index))
            {
                NeedRange(state, index, FactFlow.Length(state, index.Receiver, lifted));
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
                var position = written is UnaryExpression { OperatorKind: UnaryOperatorKind.FromEnd, Operand: var offset }
                    ? Counted(counted).Minus(Known(state, offset).Values)
                    : Admitted.Everything;

                NeedPosition(position, counted, written.Node, RefinementFindings.Display(written), [written]);
                return;
            }

            if(index is { ParameterType: { } slot, Indexer.ParametersList: [var parameter] })
            {
                Need(state, index.Index, slot, index.Index, onConstraint: parameter.Name, reading: Reading.ForReceiver(index.Receiver), meeting: new SlotMeeting(index.Captures, Receiver: index.Receiver) { Declared = parameter.Type });
            }
        }

        private void NeedRange(FactState state, IndexExpression index, Admitted? length)
        {
            if(FactFlow.Refused(state, index.Receiver, lifted) || FactFlow.Range(state, index.Index, lifted) is not { } range || Lengths.SafetyOf(range, length) != RangeSafety.Violated)
            {
                return;
            }

            context.Report(
                ProgramAnalysisDiagnostics.IndexOutOfBounds, index.Index.Node, [index.Index, index.Receiver],
                new NameValue(RefinementFindings.Display(index.Index)), new NameValue(RefinementFindings.Display(index.Receiver)), new NameValue("0 <= start <= end <= Length"),
                RefinementFindings.Case(null));
        }

        // What is known of the value that meets an array's or a span's slot. `^k` names the position
        // `Length - k`, so its knowledge is the length less every k it may be, and below Length by
        // construction whenever every k is at least one -- the prover then asks of it what it asks of
        // any other index, and never learns what `^` means. Null for an index the slot's type refuses.
        private Knowledge? Reaching(FactState state, IndexExpression index, Admitted? length)
        {
            if(index.Index is not UnaryExpression { OperatorKind: UnaryOperatorKind.FromEnd } && !RangeBound.IsIndex(index.Index.Type))
            {
                return EntersBounds(index) ? Known(state, index.Index) : null;
            }

            var captured = RangeKnowledge.Index(state, index.Index, lifted);

            if(captured is null)
            {
                return RangeBound.IsIndex(index.Index.Type) ? Knowledge.Unknown : EntersBounds(index) ? Known(state, index.Index) : null;
            }

            if(!captured.FromEnd)
            {
                return new Knowledge(captured.Values, ImmutableHashSet<Bound>.Empty);
            }

            var back = captured.Values;

            if(length is null || back.Low is not { } nearest)
            {
                return Knowledge.Unknown;
            }

            var below = nearest >= 1 && FactFlow.Holder(index.Receiver) is { } holder
                ? ImmutableHashSet.Create(new Bound(holder, ComparisonKind.LessThan))
                : ImmutableHashSet<Bound>.Empty;

            return new Knowledge(Lengths.Exact(back) is { } exact ? length.Shifted(-exact) : length.Minus(back), below);
        }

        private static bool EntersBounds(IndexExpression index)
        {
            return index.ParameterType is { } bounds
                ? Accepts(bounds, index.Index.Type) || ConstantConversion.Fits(index.Index, bounds)
                : Requirement.IsIntegral(Requirement.Unrefined(index.Index.Type));
        }

        private void Need(
            FactState state, Expression value, IMistType target, Expression at, string? onConstraint = null,
            Expression? measured = null, Reading? reading = null, SlotMeeting? meeting = null)
        {
            reading ??= Reading.None;

            if(value.Type is ErrorType)
            {
                return;
            }

            if(SlotIdentity.Judge(state, value, target, factReading, budget, Met(meeting)) is { } unproven)
            {
                ReportClosing(unproven, at.Node, [value]);
                return;
            }

            var considered = Considered(target, value.Type, value);

            if(considered.Count == 0)
            {
                return;
            }

            if(onConstraint is not null && Requirement.IsAnonymous(target) && !LiteralPredicates.Applies(target)
                && Requirement.OfType(target) is { Bounds.Length: > 0 } constrained)
            {
                Need(state, value, constrained, at, onConstraint, measured: measured, reading: reading);
                return;
            }

            Proof? proof = null;
            var reported = 0;
            for(var i = 0; i < considered.Count; i++)
            {
                var contract = RealRequirement.KindOf(value.Type) is null ? Requirement.OfType(considered[i]) : Requirement.OfReal(considered[i]);
                var outcome = contract is not null ? Proves(state, value, contract, reading, measured, considered[i]) : ProvesMatch(state, value, considered[i]);
                if(outcome is Proven)
                {
                    return;
                }

                if(i == 0 || (outcome is Exhausted && proof is not Exhausted))
                {
                    (proof, reported) = (outcome, i);
                }
            }

            var known = Known(state, value);

            var literal = LiteralValue.Of(value, held => state.TryGetValue(held, out var exact) ? exact.Literal : null);

            var decided = considered.All(constituent => Requirement.OfType(constituent) is not { Bounds.Length: > 0 });

            if(decided
                ? RefinementDecision.Judge(value, target, known.Values, literal, known.Real, onConstraint is not null, matchLimit) is null
                : AnySatisfied(known, considered, value.Type, reading, measured, Length(state, measured), literal, value))
            {
                return;
            }

            if(LiteralPredicates.Applies(considered[reported]))
            {
                RefinementFindings.ReportLiteral(
                    context, value, considered[reported], DiagnosticSnapshot.Type(target), at,
                    Requirement.IsAnonymous(target) ? onConstraint : null, literal, matchLimit, proof);
            }
            else if(Requirement.OfType(considered[reported]) is { } required)
            {
                RefinementFindings.Report(
                    context, known.Values, value, Stated(Read(required, proving: false, reading), Length(state, measured)), DiagnosticSnapshot.Type(target), at,
                    onConstraint: Requirement.IsAnonymous(target) ? onConstraint : null, proof: proof);
            }
            else
            {
                RefinementFindings.ReportUnreadable(
                    context, value, considered[0], DiagnosticSnapshot.Type(target), at, Requirement.IsAnonymous(target) ? onConstraint : null);
            }
        }

        public void NeedElements(ListPattern list, CountedIndexer reads)
        {
            var elements = list.Elements;
            var slice = -1;

            for(var i = 0; i < elements.Count && slice < 0; i++)
            {
                slice = elements[i].IsSlice ? i : -1;
            }

            var fixedCount = elements.Count - (slice < 0 ? 0 : 1);
            var count = Counted(reads).And(slice < 0 ? Admitted.Exactly(fixedCount) : Admitted.AtLeast(fixedCount));

            if(count.Intervals.Length == 0)
            {
                return;
            }

            for(var i = 0; i < elements.Count; i++)
            {
                if(elements[i] is { IsSlice: false, Subpattern: { } element } && element is not CatchAllPattern { Binding: null })
                {
                    var back = elements.Count - i;
                    var (position, shown) = slice >= 0 && i > slice ? (count.Shifted(-back), $"^{back}") : (Admitted.Exactly(i), $"{i}");

                    NeedPosition(position, reads, element.Node, shown, []);
                }
            }
        }

        public void NeedSliceElements(ListPattern list, CountedSlice sliced, Method slice)
        {
            var elements = list.Elements;
            var at = 0;

            while(at < elements.Count && !elements[at].IsSlice)
            {
                at++;
            }

            var fixedCount = elements.Count - 1;
            var count = Counted(sliced.Count).And(Admitted.AtLeast(fixedCount));

            if(at == elements.Count || count.Intervals.Length == 0)
            {
                return;
            }

            var node = elements[at].Subpattern?.Node ?? list.Node;
            NeedSliceArguments(slice, sliced.Count, Admitted.Exactly(at), count.Shifted(-fixedCount), node, ($"{at}", "the length of the slice"), []);
        }

        private void NeedSliceArguments(
            Method slice, Property count, Admitted start, Admitted length, Storm.Runtime.SyntaxNode at, (string Start, string Length) shown, IReadOnlyList<Expression> about)
        {
            if(slice.ParametersList is [var first, var second])
            {
                NeedSlot(start, first.Type, count.Type, first.Name, at, shown.Start, about);
                NeedSlot(length, second.Type, count.Type, second.Name, at, shown.Length, about);
            }
        }

        private static (Admitted Start, Admitted Length) Offsets(StoredRange range, Admitted count)
        {
            var start = range.Start.FromEnd ? count.Minus(range.Start.Values) : range.Start.Values;
            var end = range.End.FromEnd ? count.Minus(range.End.Values) : range.End.Values;

            return (start, end.Minus(start));
        }

        private void NeedPosition(Admitted position, CountedIndexer counted, Storm.Runtime.SyntaxNode at, string shown, IReadOnlyList<Expression> about)
        {
            NeedSlot(position, counted.ParameterType, counted.Count.Type, counted.Indexer.ParametersList[0].Name, at, shown, about);
        }

        private void NeedSlot(Admitted value, IMistType slot, IMistType valueType, string parameter, Storm.Runtime.SyntaxNode at, string shown, IReadOnlyList<Expression> about)
        {
            var considered = Considered(slot, valueType, value: null);

            if(considered.Count == 0 || AnySatisfied(new Knowledge(value, ImmutableHashSet<Bound>.Empty), considered, valueType, Reading.None))
            {
                return;
            }

            if(Requirement.OfType(considered[0]) is { } required)
            {
                RefinementFindings.ReportPosition(context, value, Read(required, proving: false, Reading.None), at, shown, parameter, about);
            }
            else
            {
                RefinementFindings.ReportPositionUnreadable(context, considered[0], at, shown, parameter, about);
            }
        }

        private Admitted Counted(CountedIndexer counted)
        {
            return Counted(counted.Count);
        }

        private Admitted Counted(Property count)
        {
            return (Requirement.ValuesOf(count.Type) ?? Admitted.Everything).And(lifted.Of(count) ?? Admitted.Everything);
        }

        private static List<IMistType> Considered(IMistType target, IMistType valueType, Expression? value)
        {
            var constituents = target is UnionType union ? union.Constituents : [target];

            return constituents
                .Where(constituent => Requirement.Refined(constituent) is not null
                    && (Accepts(constituent, valueType) || (value is not null && ConstantConversion.Fits(value, constituent))))
                .ToList();
        }

        private bool AnySatisfied(
            Knowledge known, List<IMistType> considered, IMistType valueType, Reading reading, Expression? measured = null, Admitted? length = null,
            LiteralValue? literal = null, Expression? expression = null)
        {
            return considered.Any(constituent => LiteralPredicates.Applies(constituent)
                ? LiteralPredicates.Satisfied(constituent, valueType, literal, expression, matchLimit)
                    || (LiteralPredicates.Decide(constituent, literal, matchLimit) is null && RealKnowledge.Satisfied(known.Real, constituent))
                : Requirement.OfType(constituent) is { } required
                ? Satisfied(known, Read(required, proving: true, reading), measured, length)
                : !Requirement.IsUnreadable(constituent) || ReferenceEquals(Requirement.Refined(valueType), Requirement.Refined(constituent)));
        }

        // A bound naming a member is read through that member's type or lift, which every instance shares:
        // to prove, against the end of the member's interval every value it may take clears; to report,
        // only once the member is one value, so a value it merely might exceed stays unproven.
        private Requirement Read(Requirement required, bool proving, Reading reading)
        {
            required = reading.Owed(required);
            var values = required.Values;
            var bounds = ImmutableArray.CreateBuilder<SymbolicBound>();

            foreach(var bound in required.Bounds)
            {
                if(reading.Of(bound, this) is { } read && Limit(bound.Kind, read, proving) is { } limit)
                {
                    values = values.And(limit);
                }
                else
                {
                    bounds.Add(bound);
                }
            }

            return new Requirement(values, bounds.ToImmutable());
        }

        private static Admitted? Limit(ComparisonKind kind, Admitted member, bool proving)
        {
            if(!proving && Lengths.Exact(member) is null)
            {
                return null;
            }

            return kind switch
            {
                ComparisonKind.LessThan when member.Low is { } low && low > long.MinValue => Admitted.Below(low),
                ComparisonKind.LessThanOrEqual when member.Low is { } low && low > long.MinValue => Admitted.AtMost(low),
                ComparisonKind.GreaterThan when member.High is { } high && high < long.MaxValue => Admitted.Above(high),
                ComparisonKind.GreaterThanOrEqual when member.High is { } high && high < long.MaxValue => Admitted.AtLeast(high),
                _ => null,
            };
        }

        private Admitted Signature(object member)
        {
            return member switch
            {
                Property property => (Requirement.ValuesOf(property.Type) ?? Admitted.Everything).And(lifted.Of(property) ?? Admitted.Everything),
                Field field => Requirement.ValuesOf(field.Type) ?? Admitted.Everything,
                _ => Admitted.Everything,
            };
        }

        private void Need(
            FactState state, Expression value, Requirement required, Expression at,
            string? onConstraint = null, Expression? onIndex = null, Expression? measured = null, Reading? reading = null, SlotValue? target = null)
        {
            if(value.Type is ErrorType)
            {
                return;
            }

            var known = Known(state, value);
            reading ??= Reading.None;

            var proof = Proves(state, value, required, reading, onIndex ?? measured);
            if(proof is not Proven && !Satisfied(known, Read(required, proving: true, reading), onIndex ?? measured, Length(state, measured)))
            {
                RefinementFindings.Report(
                    context, known.Values, value, Stated(Read(required, proving: false, reading), Length(state, measured)),
                    target ?? new NameValue(onIndex is { } receiver ? RefinementFindings.Display(receiver) : ""), at, onConstraint, onIndex, proof);
            }
        }

        private Requirement? Sized(SlotCapture capture)
        {
            return sites.ClosingOf(capture)?.FirstOrDefault(pair => ReferenceEquals(pair.Value, capture.Value)).Key is { } slot
                ? ArraySizes.Owed(slot, capture.Initializer.Type)
                : null;
        }

        private void Need(Knowledge known, Expression value, Requirement required, Expression onIndex, Requirement alsoSatisfies, Proof? proof)
        {
            if(value.Type is ErrorType || Satisfied(known, required, onIndex) || Satisfied(known, alsoSatisfies, onIndex))
            {
                return;
            }

            RefinementFindings.Report(context, known.Values, value, required, new NameValue(RefinementFindings.Display(onIndex)), value, onConstraint: null, onIndex, proof);
        }

        private static Expression? Measured(Expression? receiver)
        {
            var receiverType = receiver?.Type is TypeAlias { AliasedType: { } aliased } ? aliased : receiver?.Type;

            return receiverType is ConstructedType { Definition: var definition, TypeArguments.Count: 2 } && Lengths.IsIndexable(definition)
                ? receiver
                : null
                ;
        }

        private Admitted? Length(FactState state, Expression? measured)
        {
            return FactFlow.Length(state, measured, lifted);
        }

        private static Requirement Stated(Requirement required, Admitted? length)
        {
            return Lengths.Exact(length) is { } exact && required.Bounds.Any(bound => bound is { Name: "Length", Kind: ComparisonKind.LessThan, Member: null })
                ? new Requirement(
                    required.Values.And(Admitted.Below(exact)), [.. required.Bounds.Where(bound => bound is not { Name: "Length", Kind: ComparisonKind.LessThan, Member: null })])
                : required
                ;
        }

        private static bool Satisfied(Knowledge known, Requirement required, Expression? onIndex, Admitted? length = null)
        {
            if(!known.Values.IsSubsetOf(required.Values))
            {
                return false;
            }

            foreach(var bound in required.Bounds)
            {
                if(bound is { Name: "Length", Kind: ComparisonKind.LessThan, Member: null } && Lengths.Shortest(length) is { } shortest
                    && known.Values.IsSubsetOf(Admitted.Below(shortest)))
                {
                    continue;
                }

                if(bound.Named is TypeParameter { IsDependent: true } dependent && Demanded(dependent) is { } own
                    && Limit(bound.Kind, own.Values, proving: true) is { } floor && known.Values.IsSubsetOf(floor))
                {
                    continue;
                }

                if(FactFlow.Holder(onIndex) is not { } holder || !known.Bounds.Contains(new Bound(holder, bound.Kind)))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool Accepts(IMistType constituent, IMistType valueType)
        {
            return ConversionClassifier.Classify(Requirement.Unrefined(valueType), Requirement.Unrefined(constituent)) is ConversionKind.Identity or ConversionKind.Implicit;
        }

    }
}