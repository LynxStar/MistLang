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
using Storm.Runtime;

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
        var tupleSites = TupleRefinementSites.Of(context);
        var sites = ClosingSites.Of(context);
        var registry = context.Model.ConstructorConstraintClosures;
        var closings = registry.Closings.Concat(registry.OpenClosings)
            .Where(closing => closing.Parameter is { IsDependent: true, IsPack: false } && context.IsInSource(closing.Node)).ToList();
        var bodies = context.Bodies.Select(root => (Root: root, Graph: context.GraphOf(root))).ToList();
        var reading = new FactReading(lifted);
        var written = new WrittenClosings(closings, bodies.Select(body => body.Graph),
            (closing, state) => RefuseClosing(context, closing, state, reading));
        written.JudgeUnplaced();

        JudgeSizes(context);

        foreach(var (root, graph) in bodies)
        {
            new Proving(context, lifted, effects, BodyHolders.Of(root.Root), matchLimit, budget, alternativeCap, sites, written, SlotIdentity.ReturnSite(root.Member)).Judge(
                graph, FactFlow.Nothing, tupleSites, root.Member switch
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

        foreach(var (value, target) in tupleSites.Entries)
        {
            NeedTuple(context, value, target);
        }

        foreach(var concrete in context.Types.OfType<ConcreteType>())
        {
            RefinementContracts.Judge(context, concrete, lifted);

            foreach(var constructor in concrete.ConstructorsList)
            {
                if(constructor is { ChainedConstructor: { } chained, DeclarationNode: { } declared } && context.IsInSource(declared))
                {
                    new Proving(context, lifted, effects, BodyHolders.None, matchLimit, budget, alternativeCap, sites, written).NeedArguments(
                        FactFlow.Nothing, constructor.ChainArgumentsList, constructor.ChainParameterTypes, chained.ParametersList, callee: chained);
                }
            }
        }
    }

    private sealed partial class Proving(
        AnalysisContext context, LiftedReturns lifted, FieldEffects effects, BodyHolders holders, TimeSpan matchLimit, Budget budget, int alternativeCap,
        ClosingSites? sites = null, WrittenClosings? written = null, SyntaxNode? returnSite = null)
    {
        private readonly ClosingSites sites = sites ?? ClosingSites.None;

        private void JudgeTupleElement(FactState state, FlowStep step, TupleRefinementSites tupleSites)
        {
            // The element's result is available before subsequent elements can change its facts.
            if(step is { Kind: FlowStepKind.Evaluate, Node: Expression tupleElement })
            {
                foreach(var slot in tupleSites.Owed[tupleElement])
                {
                    Need(state, tupleElement, slot, tupleElement);
                }

                foreach(var slot in tupleSites.Contested[tupleElement])
                {
                    context.Refinements.Prove(tupleElement, slot, Meets(state, tupleElement, slot, Reading.None, measured: null));
                }

                foreach(var (element, slot) in tupleSites.Stored[tupleElement])
                {
                    NeedStored(state, element, slot, tupleElement);
                }
            }
        }

        private void JudgeOwedRefinement(FactState state, FlowStep step)
        {
            // What an assignment or an increment yields is known only once its own step has run.
            if(step is { Kind: FlowStepKind.Evaluate, Node: Expression { Type: not ErrorType } met }
                && sites.TargetOf(met) is { OwesRefinement: true } owed && !EntersPlain(met, owed) && !refused.Contains(met))
            {
                NeedRefinement(state, met, owed.Type, met, onConstraint: null, measured: null, Reading.None, owed.Plain);
            }
        }

        private void Judge(FactState state, FlowStep step, Lazy<ReplacementFacts> replacements)
        {
            if(step is { Kind: FlowStepKind.Evaluate, Node: Expression met } && sites.TargetOf(met) is { } closing)
            {
                NeedClosing(state, met, closing.Type, closing.Meeting);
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
                    Need(state, initializer, declaration.Local.Type, initializer,
                        meeting: SlotMeeting.Fit with { Alike = declaration.Local.IsRef, Declared = declaration.Local.Type, TargetSite = declaration.Local.DeclarationNode });
                    break;

                case { Kind: FlowStepKind.Evaluate, Node: RefRebindStatement { Local: { } local } rebind }
                    when StorageLocations.NotALocation(rebind.Source) is null:
                    Need(state, rebind.Source, local.Type, rebind.Source,
                        meeting: SlotMeeting.Fit with { Alike = true, Declared = local.Type, TargetSite = local.DeclarationNode });
                    break;

                case { Kind: FlowStepKind.Introduce, Node: ForEachStatement loop } when Iterated(loop) is { } read:
                    NeedElement(state, read);
                    break;

                case { Kind: FlowStepKind.Introduce, Node: TupleDeconstructionStatement deconstruction, Variable: { } introduced }:
                    foreach(var read in Deconstructed(deconstruction).Where(read => ReferenceEquals(read.Variable, introduced)))
                    {
                        NeedElement(state, read);
                    }

                    break;

                case { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression assignment }
                    when StorageLocations.NotAssignable(assignment.Target) is null:
                    Need(state, assignment.Value, StorageClosing.Assigned(assignment, context.Model.TypeInterner), assignment.Value, onConstraint: RefinementFindings.Display(assignment.Target), meeting: StorageClosing.Meeting(assignment.Target));

                    if(!assignment.IsCoalescing && assignment.Target is IndexExpression written)
                    {
                        NeedIndex(state, written);
                    }

                    break;

                case { Kind: FlowStepKind.Evaluate, Node: CompoundAssignmentExpression compound }
                    when StorageLocations.NotAssignable(compound.Target) is null:
                    var result = CompoundValue(ref state, compound);
                    if(NeedOperands(state, (BinaryExpression)result, stored: compound.Target))
                    {
                        Need(state, result, StorageClosing.Stored(compound.Target), compound, onConstraint: RefinementFindings.Display(compound.Target), meeting: StorageClosing.Meeting(compound.Target), plain: PlainEntry.None);
                    }

                    if(compound.Target is IndexExpression incremented)
                    {
                        NeedIndex(state, incremented);
                    }

                    break;

                case { Kind: FlowStepKind.Evaluate, Node: SwapExpression or ReplaceExpression } when !context.HasFailure((Expression)step.Node):
                    NeedExchanges(state, (Expression)step.Node, replacements);
                    break;

                case { Kind: FlowStepKind.Evaluate, Node: ReturnStatement { Value: { } value, TargetType: { } target } }:
                    Need(state, value, target, value, meeting: SlotMeeting.Fit with { Declared = target, TargetSite = returnSite });
                    break;

                case { Kind: FlowStepKind.Evaluate, Node: BinaryExpression { Operator.Modifiers.IsIntrinsic: false } operation }:
                    _ = NeedOperands(state, operation);
                    break;

                case { Kind: FlowStepKind.Evaluate, Node: IndexExpression index }:
                    NeedIndex(state, index);
                    break;

                case { Kind: FlowStepKind.Evaluate, Node: InvocationExpression call } when !context.HasFailure(call.Receiver):
                    NeedArguments(
                        state, call.Arguments, call.ParameterTypes, call.Parameters, (call.Receiver as MemberAccessExpression)?.Receiver, call.Signature,
                        [.. call.Captures, .. (call.Receiver as MemberAccessExpression)?.Captures ?? []], ClosingSites.Stated(call), OwnSlots.Path(call));
                    break;

                case { Node: NewExpression construction }
                    when step.Kind == (construction.Initializer.Count > 0 ? FlowStepKind.Run : FlowStepKind.Evaluate):
                    NeedArguments(state, construction.Arguments, construction.ParameterTypes, construction.Constructor?.ParametersList, callee: construction.Constructor, exact: construction.Captures, stated: ClosingSites.Stated(construction));
                    break;

                case { Kind: FlowStepKind.Evaluate, Node: ObjectInitializerAssignment { IsTargetFailed: false, Add: { } add } element }:
                    NeedArguments(state, [element.Value], element.AddParameterTypes, add.ParametersList, callee: add, exact: sites.CreatorOf(element), stated: sites.StatedFor(element));
                    break;

                case { Kind: FlowStepKind.Evaluate, Node: ObjectInitializerAssignment { IsTargetFailed: false, TargetType: { } member } entry }:
                    Need(state, entry.Value, member, entry.Value, onConstraint: entry.MemberName, meeting: sites.MemberMeeting(entry));
                    break;

                case { Kind: FlowStepKind.Evaluate, Node: FunctionReferenceExpression { Type: IFunctionType target } reference }:
                    NeedSignature(state, reference, target);
                    break;

                case { Kind: FlowStepKind.Evaluate, Node: CastExpression cast } when CastAnalyzer.Converts(context, cast):
                    Need(state, cast.Operand, cast.ParameterType ?? cast.TargetType, cast, meeting: SlotMeeting.Fit with { TargetSite = cast.Node });
                    break;

                case { Kind: FlowStepKind.Evaluate, Node: ImplicitConversionExpression conversion } when EntersRefined(conversion):
                    NeedRefinement(state, conversion.Operand, conversion.ParameterType!, conversion.Operand, onConstraint: null, measured: null, Reading.None, PlainEntry.Factory);
                    break;

                case { Kind: FlowStepKind.Evaluate, Node: AsExpression { Kind: AsConversionKind.Widening } converted } when Refined(converted.TargetType):
                    NeedRefinement(state, converted.Operand, converted.TargetType, converted, onConstraint: null, measured: null, Reading.None, PlainEntry.Factory);
                    break;
            }
        }

        private void NeedRange(FactState state, IndexExpression index)
        {
            var safety = RangeProof.Judge(state, index, lifted, factReading);
            if(safety == RangeSafety.Proven)
            {
                return;
            }

            context.Report(
                safety == RangeSafety.Violated ? ProgramAnalysisDiagnostics.IndexOutOfBounds : ProgramAnalysisDiagnostics.IndexUnproven,
                index.Index.Node, [index.Index, index.Receiver],
                new NameValue(RefinementFindings.Display(index.Index)), new NameValue(RefinementFindings.Display(index.Receiver)), new NameValue("0 <= start <= end <= Length"),
                RefinementFindings.Case(null));
        }

        // What is known of the position an array's or a span's slot is indexed at. `^k` names `Length - k`, so that is
        // the length less every k it may be, and below Length whenever every k is at least one. Null for an index the
        // slot's type refuses.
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
            Expression? measured = null, Reading? reading = null, SlotMeeting? meeting = null, PlainEntry plain = PlainEntry.Factory)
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

            NeedRefinement(state, value, target, at, onConstraint, measured, reading, plain);
        }

        private void NeedRefinement(
            FactState state, Expression value, IMistType target, Expression at, string? onConstraint, Expression? measured, Reading reading,
            PlainEntry plain, object? position = null)
        {
            var considered = Considered(target, value.Type, value);

            if(considered.Count == 0)
            {
                if(plain != PlainEntry.None && PlainConstituent.Present(value, target) is var (optional, payload))
                {
                    NeedRefinement(state, new ElementReadExpression(value.Node, payload), target, at, onConstraint, measured, reading, PlainEntry.Factory, optional);
                }
                else if(plain == PlainEntry.Conversion
                    && TupleEntry.Of(value, target, (element, slot) => Meets(state, element, slot, reading, measured: null)) is { } entry)
                {
                    if(entry.Constituent is { } entered)
                    {
                        context.Refinements.Enter(position ?? value, entered, target);
                    }
                    else
                    {
                        RefinementFindings.ReportUnreadable(context, value, entry.Refused, DiagnosticSnapshot.Type(target), at, onConstraint: null);
                    }
                }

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
                var outcome = ProveRefinement(state, value, considered[i], reading, measured);
                if(outcome is Proven)
                {
                    EnterProven(state, value, target, considered, reading, measured, plain, position);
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

            IMistType? spelled = null;
            if(decided
                ? RefinementDecision.Judge(value, target, known.Values, literal, known.Real, onConstraint is not null, matchLimit, plain, out spelled) is null
                : AnySatisfied(known, considered, value.Type, reading, measured, Length(state, measured), literal, value)
                    || PlainConstituent.Admits(target, value, plain, out spelled))
            {
                if(spelled is not null && value is ElementReadExpression && position is Expression optional)
                {
                    context.Refinements.EnterPresent(optional, spelled, target);
                }
                else if(spelled is not null)
                {
                    context.Refinements.Enter(position ?? value, spelled, target);
                }
                else
                {
                    EnterProven(state, value, target, considered, reading, measured, plain, position);
                }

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
            Method slice, Property count, Admitted start, Admitted length, SyntaxNode at, (string Start, string Length) shown, IReadOnlyList<Expression> about)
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

        private void NeedPosition(Admitted position, CountedIndexer counted, SyntaxNode at, string shown, IReadOnlyList<Expression> about)
        {
            NeedSlot(position, counted.ParameterType, counted.Count.Type, counted.Indexer.ParametersList[0].Name, at, shown, about);
        }

        private void NeedSlot(Admitted value, IMistType slot, IMistType valueType, string parameter, SyntaxNode at, string shown, IReadOnlyList<Expression> about)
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