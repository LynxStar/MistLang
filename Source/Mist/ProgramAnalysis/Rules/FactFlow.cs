using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class FactFlow(FlowGraphs flowGraphs,
    BodyHolders holders, LiftedReturns lifted, FieldEffects? effects = null, FlowGraph? graph = null,
    int alternativeCap = Bag.AlternativeCap, IReadOnlyDictionary<object, List<object>>? closureSites = null)
    : IFlowLattice<FactState>
{
    private readonly BodyHolders holders = holders;
    private readonly FactReading reading = new(lifted, flowGraphs.FactValues);
    private readonly ChangeIndex changeIndex = new(graph, holders, effects ?? new FieldEffects(flowGraphs));
    public static readonly FactState Nothing = FactState.Empty;

    public FactState Transfer(FactState state, FlowStep step)
    {
        state = state with { Holders = holders, Unseen = holders.Unseen, Bag = state.Bag.WithCap(alternativeCap), WideningEntry = null, WideningHeader = null };
        if(state.Bag.Unreachable)
        {
            return state;
        }

        if(step.Kind == FlowStepKind.Evaluate && closureSites?.TryGetValue(step.Node, out var closures) == true)
        {
            state = state with { SeenClosures = state.SeenClosures.Union(closures) };
        }

        var changes = changeIndex.At(step);
        var after = Step(state, step, changes);
        return after.Bag.Unreachable ? after : FollowObjects(after, step, changes);
    }

    private FactState Step(FactState state, FlowStep step, StepChanges changes)
    {
        switch(step)
        {
            case { Kind: FlowStepKind.AssumePresence, Node: Expression operand }:
                return AssumePresence(state, operand, step.Holds);

            case { Kind: FlowStepKind.Assume, Node: Expression condition }:
                return Learn(state, condition, step.Holds);

            case { Kind: FlowStepKind.Match, Node: SwitchArm arm, SelectionTarget: { } matched }:
                return Tested(state, matched, arm, holds: true);

            case { Kind: FlowStepKind.End, Holds: false, RejectedGuard: false, Node: SwitchArm arm, SelectionTarget: { } passed }:
                return Tested(state, passed, arm, holds: false);

            case { Kind: FlowStepKind.Bind, Variable: { } bound } when state.PatternSources.TryGetValue(bound, out var scrutinee):
                return Give(state, bound, scrutinee, matched: true);

            case { Kind: FlowStepKind.Introduce or FlowStepKind.Bind, Variable: { } local }:
                return Give(state, local, null);

            case { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement { Initializer: null } declaration }:
                return RemoveLocals(state, [declaration.Local]);

            case { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement { Local: SlotCapture capture } declaration }:
                return SlotReads.Keep(Give(state, capture, declaration.Initializer), capture);

            case { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement declaration }:
                return Give(state, declaration.Local, declaration.Initializer);

            case { Kind: FlowStepKind.Leave, Node: ForStatement { Initializer: LocalDeclarationStatement initializer } }:
                return RemoveLocals(state, [initializer.Local]);

            case { Kind: FlowStepKind.Leave, Node: Block block }:
                return RemoveLocals(state, block.Statements.OfType<LocalDeclarationStatement>().Select(declaration => declaration.Local));

            case { Kind: FlowStepKind.Run, Node: CompoundAssignmentExpression readingTarget }:
                state = ApplyWrites(state, changes);
                var input = reading.Read(ref state, SourceWrite.Of(readingTarget).Target);
                state = state with { CompoundInputs = state.CompoundInputs.SetItem(readingTarget, input) };
                return RememberCompoundPresence(state, readingTarget);

            case { Kind: FlowStepKind.Evaluate, Node: CompoundAssignmentExpression compound }:
                var update = SourceWrite.Of(compound);
                var presence = CompoundPresence(state, compound);
                var beforeCompound = state;
                if(state.Bindings.Get(compound) is not null)
                {
                    state = state with { Bindings = state.Bindings.Remove([compound]) };
                }

                var longForm = flowGraphs.Compounds.LongForm(compound);
                var old = state.CompoundInputs.GetValueOrDefault(compound) ?? reading.Read(ref state, update.Target);
                var result = reading.Operation(ref state, (BinaryExpression)longForm.Value, old, reading.Evaluated(ref state, update.Operand));
                state = state with { Results = state.Results.SetItem(longForm.Value, result), CompoundInputs = state.CompoundInputs.Remove(compound) };
                var destination = changes.Stores[0].Place.Resolve(ref state, reading);
                state = ApplyWrites(state, changes);
                state = EndStore(Assign(state, SourceWrite.Of(longForm), destination.Holder), destination);
                state = StoreKnownPresence(state, BodyHolders.Named(update.Target), presence, throughAlias: true, beforeCompound);
                return Yielded(state, compound, longForm, old);

            case { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression assignment }:
                var beforeAssignment = state;
                var write = SourceWrite.Of(assignment);
                ResolvedPlace? direct = write.Recovery ? null : changes.Stores[0].Place.Resolve(ref state, reading);
                state = ApplyWrites(Assign(state, write, direct?.Holder), changes);
                foreach(var store in changes.Stores)
                {
                    state = EndStore(state, direct ?? store.Place.Resolve(ref beforeAssignment, reading));
                    state = StorePresence(state, BodyHolders.Named(store.Place.Target), store.Value, before: beforeAssignment);
                }

                return state;

            case { Kind: FlowStepKind.Evaluate, Node: SwapExpression or ReplaceExpression }:
                return Exchanged(state with { Results = state.Results.Remove((Expression)step.Node) }, step.Node, changes.Stores);

            case { Kind: FlowStepKind.Evaluate, Node: MethodReferenceExpression or NamespaceReferenceExpression }:
                return state;

            case { Kind: FlowStepKind.End, Holds: true, Node: SwitchArm arm, SelectionTarget: { } selection } when SlotReads.HasSlots(selection.Type):
                return Select(state, selection, arm.Result);

            case { Kind: FlowStepKind.Run, Node: IsPatternExpression }:
                return Asked(state, step);

            case { Kind: FlowStepKind.Run, Node: NewExpression }:
            case { Kind: FlowStepKind.Evaluate, Node: ObjectInitializerAssignment }:
                return ApplyWrites(state, changes);

            case { Kind: FlowStepKind.Evaluate, Node: Expression expression }:
                state = state with { Results = state.Results.Remove(expression) };
                if(expression is InvocationExpression call)
                {
                    state = AtCall(state, call);
                }

                state = ApplyWrites(state, changes);
                var term = Answer(ref state, step) ?? reading.Read(ref state, expression);
                if(expression is TupleLiteralExpression && term is { Constant.IsZero: true, Variables: [var tuple] } && term.Multipliers[0].IsOne)
                {
                    state = CarrySlots(state, term, expression, tuple, expression.Type);
                }

                var created = SlotReads.Created(state, expression, term, reading);
                state = created with
                {
                    Bindings = expression is SwitchExpression && created.Bindings.Get(expression) is not null ? created.Bindings.Remove([expression]) : created.Bindings,
                    Results = created.Results.SetItem(expression, term),
                };
                return Asked(Kept(RangeProof.AfterEvaluation(state, expression, reading), expression), step);

            default:
                return state;
        }
    }

    private FactState Select(FactState state, SwitchExpression result, Expression selected)
    {
        var term = reading.Evaluated(ref state, selected);
        var value = reading.Fresh(ref state, result.Type, RefinementFindings.Display(result), result.Node);
        state = state with { Bindings = state.Bindings.Set(result, value) };
        reading.AddSymbols(ref state, value, result.Type);
        state = state.SetItem(result, KnowledgeOf(state, selected, result.Type, term));
        return term is { Constant.IsZero: true, Variables: [var source] } && term.Multipliers[0].IsOne
            ? SlotReads.Carry(state, source, value, selected, result.Type) : state;
    }

    private static FactState Yielded(FactState state, CompoundAssignmentExpression compound, AssignmentExpression longForm, Term old)
    {
        var yielded = SourceWrite.Of(compound).Result == WriteResult.Old ? old
            : compound.IncrementForm == IncrementForm.Prefix ? state.Results.GetValueOrDefault(longForm) : null;

        return yielded is null ? state : state with { Results = state.Results.SetItem(compound, yielded) };
    }

    private FactState Give(FactState state, LocalVariable local, Expression? expression, bool matched = false)
    {
        var term = expression is not null ? reading.Read(ref state, expression) : null;
        var known = expression is not null ? KnowledgeOf(state, expression, local.Type, term) : Knowledge.Unknown;
        var trusted = matched || term is null || AssignmentHolds(ref state, local.Type, term);
        var supplied = expression is null && local.Parameter is { } parameter ? state.Bindings.Get(parameter) : null;
        var shared = Controlled(state, local, term) ?? Shared(local.Type, expression, term) ?? Held(local, expression, term);
        var value = supplied ?? shared ?? reading.Fresh(ref state, local.Type, local.Name, local.Parameter?.DeclarationNode!, trusted);
        state = state with { Bindings = state.Bindings.Set(local, value) };
        if(term is not null && expression is not null)
        {
            FactReading.CarryLength(ref state, term, expression.Type, value, local.Type);
        }

        if(term is not null && shared is null)
        {
            state = state with { Bag = state.Bag.Add(new Fact(new Term(value).Subtract(term), Relation.Equal)) };
        }

        state = CarrySlots(state, term, expression, value, local.Type);

        if(trusted)
        {
            reading.AddSymbols(ref state, value, local.Type);
        }

        state = RememberBoolean(state.SetItem(local, known), value, expression);
        return StorePresence(state, local, expression, throughAlias: false);
    }

    private FactState Assign(FactState state, SourceWrite assignment, object? holder)
    {
        if(assignment.Target is ThisExpression)
        {
            return state;
        }

        var term = reading.Read(ref state, assignment.Value);
        var known = KnowledgeOf(state, assignment.Value, assignment.Target.Type, assignment.Coalescing ? null : term);
        if(holder is null)
        {
            return state;
        }

        var trusted = AssignmentHolds(ref state, assignment.Target.Type, term);
        var value = (assignment is { Coalescing: false, Target: LocalReferenceExpression { Local: var stored } } ? Controlled(state, stored, term) : null)
            ?? Shared(assignment.Target.Type, assignment.Value, term)
            ?? reading.Fresh(ref state, assignment.Target.Type, RefinementFindings.Display(assignment.Target), assignment.Site.Node, trusted);
        state = state with { Bindings = state.Bindings.Set(holder, value), StableHolders = state.StableHolders.Remove(holder), Results = state.Results.SetItem(assignment.Site, new Term(value)) };
        state = EndAliases(state, holder);
        FactReading.CarryLength(ref state, term, assignment.Value.Type, value, assignment.Target.Type);
        if(!assignment.Coalescing)
        {
            state = state with { Bag = state.Bag.Add(new Fact(new Term(value).Subtract(term), Relation.Equal)) };
            state = CarrySlots(state, term, assignment.Value, value, assignment.Target.Type);
        }

        if(trusted)
        {
            reading.AddSymbols(ref state, value, assignment.Target.Type);
        }

        return RememberBoolean(state.SetItem(holder, known), value, assignment.Value);
    }

    private FactState CarrySlots(FactState state, Term? term, Expression? expression, Value target, IMistType type)
    {
        if(expression is null || term is not { Constant.IsZero: true, Variables: [var source] } || !term.Multipliers[0].IsOne)
        {
            return state;
        }

        if(expression is TupleLiteralExpression tuple)
        {
            var fields = TupleStorage.PositionalFields(type);
            for(var i = 0; i < fields.Count && i < tuple.Elements.Count; i++)
            {
                var field = fields[i];
                var element = tuple.Elements[i];
                if((SlotReads.HasSlots(field.Type) || (element is TupleLiteralExpression && SlotReads.HasTupleSlots(field.Type)))
                    && state.Results.GetValueOrDefault(element) is { Constant.IsZero: true, Variables: [var held] } read
                    && read.Multipliers[0].IsOne)
                {
                    var snapshot = reading.Fresh(ref state, field.Type, held.DisplayName, held.Node);
                    state = CarrySlots(state, read, element, snapshot, field.Type);
                    state = state with { Bindings = state.Bindings.Set(new MemberHolder(target, field), snapshot) };
                }
            }
        }
        else if(SlotReads.HasSlots(type))
        {
            state = SlotReads.Copy(state, reading, source, target, expression, type);
        }

        return state;
    }

    private FactState RememberBoolean(FactState state, Value value, Expression? expression)
    {
        if(expression is not BinaryExpression { Operator: null or { Modifiers.IsIntrinsic: true } } comparison
            || Comparison(comparison.OperatorKind) is not { } kind || Compared(ref state, comparison, kind) is not { } compared)
        {
            return state;
        }

        var denial = compared.Deniable ? compared.Fact.Denial() : [Alternative.Empty];
        return state with
        {
            Bag = state.Bag.AddAlternatives(Booleans.Initializer(value, compared.Fact, comparison.OperatorKind != BinaryOperatorKind.NotEqual, denial, compared.Witness)),
        };
    }

    // A failed binary-real comparison may involve NaN and proves no order fact. Success excludes NaN;
    // equality needs a separate witness because identical copied terms cancel its own fact.
    private (Fact Fact, bool Deniable, IReadOnlyList<Fact>? Witness)? Compared(ref FactState state, BinaryExpression comparison, ComparisonKind kind)
    {
        var left = comparison.Left.Type;
        var right = comparison.Right.Type;
        if(Countable(left) && Countable(right))
        {
            return (ContractReader.Compare(reading.Evaluated(ref state, comparison.Left), kind, reading.Evaluated(ref state, comparison.Right)), true, null);
        }

        if(RealRequirement.KindOf(left) is { } mine && RealRequirement.KindOf(right) is { } theirs)
        {
            var (first, second) = (reading.Evaluated(ref state, comparison.Left), reading.Evaluated(ref state, comparison.Right));
            var binary = mine != RealKind.Decimal || theirs != RealKind.Decimal;
            var witness = binary && kind == ComparisonKind.Equal
                ? RealFacts.Witness(first, second, flowGraphs.FactValues.Create(mine != RealKind.Decimal ? left : right, RefinementFindings.Display(comparison), comparison.Node)) : null;
            return (RealFacts.Compare(first, kind, second), !binary, witness);
        }

        return kind == ComparisonKind.Equal && IsString(left) && IsString(right)
            ? (ContractReader.Compare(reading.Evaluated(ref state, comparison.Left), kind, reading.Evaluated(ref state, comparison.Right)), false, null)
            : null;
    }

    private FactState Spelled(FactState state, Expression text, Expression literal)
    {
        if(LiteralValue.Of(literal) is not { Value: string } spelled || reading.Evaluated(ref state, text) is not { Constant.IsZero: true, Variables: [var value] } term
            || !term.Multipliers[0].IsOne)
        {
            return state;
        }

        return state with { Details = state.Details.SetItem(value, (state.Details.GetValueOrDefault(value) ?? Knowledge.Unknown) with { Literal = spelled }) };
    }

    private static bool Countable(IMistType type)
    {
        return IntegralTypes.Range(type) is not null || Requirement.Unrefined(type).FullyQualifiedName == WellKnownTypes.Boolean.FullyQualifiedName;
    }

    private static bool IsString(IMistType type)
    {
        return Requirement.Unrefined(type).FullyQualifiedName == WellKnownTypes.String.FullyQualifiedName;
    }

    private bool AssignmentHolds(ref FactState state, IMistType target, Term term)
    {
        if((IntegralTypes.Range(target) is null && Requirement.Unrefined(target).FullyQualifiedName != "Standard.Boolean") || Requirement.OfType(target) is not { } required)
        {
            return true;
        }

        var current = state;
        var denial = ContractReader.Denial(required, term, bound => reading.Symbol(ref current, bound));
        state = current;
        return denial is not null && Chain.Prove(state.Bag, denial, term.Variables.ToHashSet()) is Proven;
    }

    private static Value? Shared(IMistType type, Expression? expression, Term? term)
    {
        var plain = Requirement.Unrefined(type);
        var reference = plain is ClassType or AbstractType or ConstructedType { Definition: ClassType or AbstractType } or IFunctionType;
        if(!reference || IntegralTypes.Range(plain) is not null || RealRequirement.KindOf(plain) is not null
            || plain.FullyQualifiedName is "Standard.String" or "Standard.Boolean" or "Standard.Regex")
        {
            return null;
        }

        return expression is LocalReferenceExpression or FieldReferenceExpression or MemberAccessExpression
            && !SlotReads.ChangesAbstractClosing(expression.Type, type)
            && term is { Constant.IsZero: true, Variables.Length: 1 } && term.Multipliers[0].IsOne
            ? term.Variables[0] : null;
    }

    // A capture that reads a holder IS that holder's value, so two captures of one unchanged variable are one value with no fact to prove it by.
    private static Value? Held(LocalVariable local, Expression? expression, Term? term)
    {
        while(expression is ImplicitConversionExpression conversion)
        {
            expression = conversion.Operand;
        }

        return local is SlotCapture && expression is LocalReferenceExpression or FieldReferenceExpression or PropertyReferenceExpression or MemberAccessExpression or TypeReferenceExpression
            && term is { Constant.IsZero: true, Variables.Length: 1 } && term.Multipliers[0].IsOne
            ? term.Variables[0] : null;
    }

    private Knowledge KnowledgeOf(FactState state, Expression expression, IMistType target, Term? term)
    {
        var copied = Holder(expression) is { } holder && state.TryGetValue(holder, out var held) ? held : Knowledge.Unknown;
        var real = RealKnowledge.Assigned(state, expression, target);
        var literal = expression is RegexLiteralExpression regex ? new LiteralValue(regex.Pattern, WellKnownTypes.Regex.FullyQualifiedName)
            : LiteralValue.Of(expression, local => state.TryGetValue(local, out var known) ? known.Literal : null)?.ConvertedTo(target);
        return copied with
        {
            IsAbsent = term is not null && OptionalUnion.IsOptional(SlotReads.Plain(target)) && SlotReads.IsAbsent(expression, state),
            Literal = literal,
            Real = real,
            Length = Length(state, expression, lifted),
            Slice = Range(state, expression, lifted),
            IndexValue = RangeBound.IsIndex(target) ? RangeKnowledge.Index(state, expression, lifted) : null,
            RefusedSlice = Refused(state, expression, lifted, reading),
            MemberResultSlots = SlotReads.MemberResultSlots(state, expression, target),
            PayloadTag = term is null ? null : PayloadTag(state, expression),
            StampedRefinements = term is { Constant.IsZero: true, Variables: [var value] } && term.Multipliers[0].IsOne
                && ReferenceEquals(Requirement.Unrefined(value.Type), Requirement.Unrefined(target))
                ? state.Details.GetValueOrDefault(value)?.StampedRefinements ?? []
                : [],
        };
    }

    private FactState Learn(FactState state, Expression condition, bool holds)
    {
        if(condition is BinaryExpression { Operator: null or { Modifiers.IsIntrinsic: true } } comparison && Comparison(comparison.OperatorKind) is { } kind)
        {
            var positive = comparison.OperatorKind == BinaryOperatorKind.NotEqual ? !holds : holds;
            if(Compared(ref state, comparison, kind) is { } compared)
            {
                state = state with
                {
                    Bag = positive ? (compared.Witness ?? []).Aggregate(state.Bag.Add(compared.Fact), (bag, witness) => bag.Add(witness)) : compared.Deniable ? state.Bag.AddAlternatives(compared.Fact.Denial()) : state.Bag,
                };
                if(positive && kind == ComparisonKind.Equal && IsString(comparison.Left.Type))
                {
                    state = Spelled(Spelled(state, comparison.Left, comparison.Right), comparison.Right, comparison.Left);
                }
            }

            if(RealRequirement.KindOf(comparison.Left.Type) is not null || RealRequirement.KindOf(comparison.Right.Type) is not null)
            {
                if(comparison.Left is LocalReferenceExpression local)
                {
                    return RealKnowledge.Compared(state, local.Local, comparison.Right, kind, positive);
                }

                return comparison.Right is LocalReferenceExpression mirrored
                    ? RealKnowledge.Compared(state, mirrored.Local, comparison.Left, Mirrored(kind), positive) : state;
            }

            if(IntegralTypes.Range(comparison.Left.Type) is not null && IntegralTypes.Range(comparison.Right.Type) is not null)
            {
                state = RememberLength(state, comparison.Left, comparison.Right, positive ? kind : Flipped(kind));
                state = RememberLength(state, comparison.Right, comparison.Left, Mirrored(positive ? kind : Flipped(kind)));
            }
        }
        else if(condition is IsPatternExpression test)
        {
            state = LearnPattern(state, new Subject(test.Scrutinee), test.Pattern, test.Node, holds);
        }
        else if(condition is LocalReferenceExpression { Type.FullyQualifiedName: "Standard.Boolean" }
            || (condition is MemberAccessExpression tag && ResultTypes.IsTag(tag.Member)))
        {
            var term = reading.Read(ref state, condition);
            state = state with { Bag = state.Bag.Add(new Fact(term.Subtract(new Term(holds ? 1 : 0)), Relation.Equal)) };
        }

        return LearnSide(state, condition, holds);
    }

    private FactState RememberLength(FactState state, Expression subject, Expression bound, ComparisonKind kind)
    {
        if(subject is not LocalReferenceExpression local || bound is not MemberAccessExpression access || !SlotReads.IsLength(access)
            || kind is not (ComparisonKind.LessThan or ComparisonKind.LessThanOrEqual))
        {
            return state;
        }

        var term = reading.Read(ref state, access.Receiver);
        if(term.Variables.Length != 1)
        {
            return state;
        }

        var known = state.TryGetValue(local.Local, out var current) ? current : Knowledge.Unknown;
        return state.SetItem(local.Local, known with { Bounds = known.Bounds.Add(new Bound(term.Variables[0], kind, IntegralTypes.Range(bound.Type))) });
    }

}