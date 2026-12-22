using System.Collections.Immutable;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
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

internal sealed partial class FactFlow(
    BodyHolders holders, LiftedReturns lifted, FieldEffects? effects = null, FlowGraph? graph = null,
    int alternativeCap = Bag.AlternativeCap, IReadOnlyDictionary<object, List<object>>? closureSites = null)
    : IFlowLattice<FactState>
{
    private readonly BodyHolders holders = holders;
    private readonly FieldEffects effects = effects ?? new();
    private readonly FactReading reading = new(lifted);
    private readonly Dictionary<object, List<CompoundAssignmentExpression>> compoundReads = CompoundReads(graph);
    private readonly Dictionary<FlowBlock, LoopChanges> loopChanges = LoopChanges.Of(graph);
    public static readonly FactState Nothing = FactState.Empty;

    public FactState Transfer(FactState state, FlowStep step)
    {
        state = state with { Unseen = holders.Unseen, Bag = state.Bag.WithCap(alternativeCap), WideningEntry = null, WideningHeader = null };
        if(state.Bag.Unreachable)
        {
            return state;
        }

        if(step.Kind == FlowStepKind.Evaluate)
        {
            if(closureSites?.TryGetValue(step.Node, out var closures) == true)
            {
                state = state with { SeenClosures = state.SeenClosures.Union(closures) };
            }

            if(compoundReads.TryGetValue(step.Node, out var compounds))
            {
                foreach(var compound in compounds)
                {
                    if(!state.CompoundInputs.ContainsKey(compound))
                    {
                        var before = reading.Read(ref state, compound.Target);
                        state = state with { CompoundInputs = state.CompoundInputs.SetItem(compound, before) };
                    }
                }
            }
        }

        switch(step)
        {
            case { Kind: FlowStepKind.AssumePresence, Node: Expression operand }:
                return AssumePresence(state, operand, step.Holds);

            case { Kind: FlowStepKind.Assume, Node: Expression condition }:
                return Learn(state, condition, step.Holds);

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
                return RememberCompoundPresence(state, readingTarget);

            case { Kind: FlowStepKind.Evaluate, Node: CompoundAssignmentExpression compound }:
                var presence = CompoundPresence(state, compound);
                var beforeCompound = state;
                if(state.Bindings.Get(compound) is not null)
                {
                    state = state with { Bindings = state.Bindings.Remove([compound]) };
                }

                var longForm = CompoundAssignments.LongForm(compound);
                var old = state.CompoundInputs.GetValueOrDefault(compound) ?? reading.Read(ref state, compound.Target);
                var result = FactReading.Operation(ref state, (BinaryExpression)longForm.Value, old, reading.Evaluated(ref state, compound.Value));
                state = state with { Results = state.Results.SetItem(longForm.Value, result), CompoundInputs = state.CompoundInputs.Remove(compound) };
                if(effects.MayWrite(compound))
                {
                    state = InvalidateFields(state);
                }

                state = EndReached(EndPlaces(Assign(state, longForm), compound.Target), compound.Target);
                state = StoreKnownPresence(state, BodyHolders.Named(compound.Target), presence, throughAlias: true, beforeCompound);
                return Yielded(state, compound, longForm, old);

            case { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression assignment }:
                var beforeAssignment = state;
                state = Assign(state, assignment);
                state = effects.MayWrite(assignment) ? InvalidateFields(state) : state;
                foreach(var (target, value) in Deconstructions.Pairs(assignment))
                {
                    state = EndReached(EndPlaces(state, target), target);
                    state = StorePresence(state, BodyHolders.Named(target), value, before: beforeAssignment);
                }

                return state;

            case { Kind: FlowStepKind.Evaluate, Node: SwapExpression or ReplaceExpression }:
                return Exchanged(state with { Results = state.Results.Remove((Expression)step.Node) }, step.Node);

            case { Kind: FlowStepKind.Evaluate, Node: MethodReferenceExpression or NamespaceReferenceExpression }:
                return state;

            case { Kind: FlowStepKind.End, Holds: true, Node: SwitchArm arm, SelectionTarget: { } selection } when SlotReads.HasSlots(selection.Type):
                return Select(state, selection, arm.Result);

            case { Kind: FlowStepKind.Run, Node: NewExpression creation }:
                return ApplyWrites(state, creation);

            case { Kind: FlowStepKind.Evaluate, Node: ObjectInitializerAssignment { IsTargetFailed: false } entry }:
                return ApplyWrites(state, entry);

            case { Kind: FlowStepKind.Evaluate, Node: Expression expression }:
                state = state with { Results = state.Results.Remove(expression) };
                if(expression is InvocationExpression call)
                {
                    state = AtCall(state, call);
                }

                if(expression is not NewExpression { Initializer.Count: > 0 })
                {
                    state = ApplyWrites(state, expression);
                }

                var term = reading.Read(ref state, expression);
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
                return RangeProof.AfterEvaluation(state, expression, reading);

            default:
                return state;
        }
    }

    private FactState Select(FactState state, SwitchExpression result, Expression selected)
    {
        var term = reading.Evaluated(ref state, selected);
        var value = FactReading.Fresh(ref state, result.Type, RefinementFindings.Display(result), result.Node);
        state = state with { Bindings = state.Bindings.Set(result, value) };
        reading.AddSymbols(ref state, value, result.Type);
        state = state.SetItem(result, KnowledgeOf(state, selected, result.Type, term));
        return term is { Constant.IsZero: true, Variables: [var source] } && term.Multipliers[0].IsOne
            ? SlotReads.Carry(state, source, value, selected, result.Type) : state;
    }

    private static FactState Yielded(FactState state, CompoundAssignmentExpression compound, AssignmentExpression longForm, Term old)
    {
        var yielded = compound.IncrementForm switch
        {
            IncrementForm.Postfix => old,
            IncrementForm.Prefix => state.Results.GetValueOrDefault(longForm),
            _ => null,
        };

        return yielded is null ? state : state with { Results = state.Results.SetItem(compound, yielded) };
    }

    private static Dictionary<object, List<CompoundAssignmentExpression>> CompoundReads(FlowGraph? graph)
    {
        var reads = new Dictionary<object, List<CompoundAssignmentExpression>>(ReferenceEqualityComparer.Instance);
        foreach(var compound in graph?.Blocks.SelectMany(block => block.Steps).Select(step => step.Node).OfType<CompoundAssignmentExpression>() ?? [])
        {
            foreach(var node in BodyWalker.DescendantsAndSelf(compound.Value))
            {
                if(!reads.TryGetValue(node, out var list))
                {
                    list = [];
                    reads.Add(node, list);
                }

                list.Add(compound);
            }
        }

        return reads;
    }

    private FactState Give(FactState state, LocalVariable local, Expression? expression, bool matched = false)
    {
        var term = expression is not null ? reading.Read(ref state, expression) : null;
        var known = expression is not null ? KnowledgeOf(state, expression, local.Type, term) : Knowledge.Unknown;
        var trusted = matched || term is null || AssignmentHolds(ref state, local.Type, term);
        var supplied = expression is null && local.Parameter is { } parameter ? state.Bindings.Get(parameter) : null;
        var shared = Shared(local.Type, expression, term) ?? Held(local, expression, term);
        var value = supplied ?? shared ?? FactReading.Fresh(ref state, local.Type, local.Name, local.Parameter?.DeclarationNode!, trusted);
        state = state with { Bindings = state.Bindings.Set(local, value) };
        if(term is not null && expression is not null)
        {
            FactReading.CarryLength(ref state, term, expression.Type, value, local.Type);
        }

        if(term is not null && shared is null && Exactness.Converts(expression!.Type, local.Type, term, state.Bag))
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

    private FactState Assign(FactState state, AssignmentExpression assignment)
    {
        if(assignment.Target is ThisExpression)
        {
            return InvalidateFields(state, all: true);
        }

        var term = reading.Read(ref state, assignment.Value);
        var known = KnowledgeOf(state, assignment.Value, assignment.Target.Type, assignment.IsCoalescing ? null : term);
        if(reading.Holder(ref state, assignment.Target) is not { } holder)
        {
            return state;
        }

        var trusted = AssignmentHolds(ref state, assignment.Target.Type, term);
        var value = Shared(assignment.Target.Type, assignment.Value, term)
            ?? FactReading.Fresh(ref state, assignment.Target.Type, RefinementFindings.Display(assignment.Target), assignment.Node, trusted);
        state = state with { Bindings = state.Bindings.Set(holder, value), StableHolders = state.StableHolders.Remove(holder), Results = state.Results.SetItem(assignment, new Term(value)) };
        state = EndAliases(state, holder);
        FactReading.CarryLength(ref state, term, assignment.Value.Type, value, assignment.Target.Type);
        if(!assignment.IsCoalescing)
        {
            var exact = Exactness.Converts(assignment.Value.Type, assignment.Target.Type, term, state.Bag);
            state = exact ? state with { Bag = state.Bag.Add(new Fact(new Term(value).Subtract(term), Relation.Equal)) } : state;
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
                    var snapshot = FactReading.Fresh(ref state, field.Type, held.DisplayName, held.Node);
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
                ? RealFacts.Witness(first, second, new Value(mine != RealKind.Decimal ? left : right, RefinementFindings.Display(comparison), comparison.Node)) : null;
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
            StampedRefinements = term is { Constant.IsZero: true, Variables: [var value] } && term.Multipliers[0].IsOne
                && ReferenceEquals(Requirement.Unrefined(value.Type), Requirement.Unrefined(target))
                ? state.Details.GetValueOrDefault(value)?.StampedRefinements ?? []
                : [],
        };
    }

    private FactState InvalidateFields(FactState state, bool all = false, bool byRef = true)
    {
        foreach(var holder in state.Bindings.Order)
        {
            if((holder is Field field && (all || !field.Modifiers.IsReadonly)) || (byRef && holder is LocalVariable { Parameter.Modifier.IsRef: true }))
            {
                state = End(state, holder);
            }
        }

        return state;
    }

    private FactState End(FactState state, object holder)
    {
        var old = state.Bindings.Values[holder];
        var value = FactReading.Fresh(ref state, HolderType(holder) ?? old.Type, old.DisplayName, old.Node);
        state = state with { Bindings = state.Bindings.Set(holder, value) };
        return EndAliases(StorePresence(state, holder, null, throughAlias: false), holder);
    }

    private FactState EndReached(FactState state, Expression target)
    {
        var reach = holders.Reach(target);
        if(ReferenceEquals(reach, WriteReach.Nothing))
        {
            return state;
        }

        return EndCovered(state, reach, reading.Holder(ref state, target));
    }

    private FactState EndCovered(FactState state, WriteReach reach, object? written)
    {
        foreach(var holder in state.Bindings.Order.ToList())
        {
            if(!Equals(holder, written) && reach.Covers(holder))
            {
                state = End(state, holder);
            }
        }

        return state;
    }

    private FactState EndAliases(FactState state, object holder)
    {
        foreach(var alias in holders.AliasesOf(holder))
        {
            if(state.Bindings.Get(alias) is { } old)
            {
                var value = FactReading.Fresh(ref state, HolderType(alias) ?? old.Type, old.DisplayName, old.Node);
                state = state with { Bindings = state.Bindings.Set(alias, value) };
                state = StorePresence(state, alias, null, throughAlias: false);
            }
        }

        return state;
    }

    private static IMistType? HolderType(object holder)
    {
        return holder switch
        {
            Field field => field.Type,
            LocalVariable local => local.Type,
            _ => null,
        };
    }

    private FactState InvalidateArguments(FactState state, object node)
    {
        foreach(var location in WrittenArguments(node))
        {
            if(reading.Holder(ref state, location) is { } holder)
            {
                var value = FactReading.Fresh(ref state, HolderType(holder) ?? location.Type, RefinementFindings.Display(location), location.Node);
                state = state with { Bindings = state.Bindings.Set(holder, value), StableHolders = state.StableHolders.Remove(holder) };
                state = EndAliases(StorePresence(state, holder, null, throughAlias: false), holder);
            }
            else
            {
                state = EndPlaces(state, location);
            }

            state = EndReached(state, location);
        }

        return state;
    }

    private FactState ApplyWrites(FactState state, object node)
    {
        if(effects.MayWrite(node))
        {
            state = InvalidateFields(state, byRef: effects.MayWriteUnhanded(node));
        }

        state = InvalidateArguments(state, node);
        return node is Expression expression ? EndCovered(state, holders.Called(expression), null) : state;
    }

    private static IEnumerable<Expression> WrittenArguments(object node)
    {
        var argumentsAndParameters = node switch
        {
            Expression expression => BodyHolders.Arguments(expression),
            ObjectInitializerAssignment { IsTargetFailed: false, Add: { } add } entry => ([entry.Value], add.ParametersList),
            _ => (null, null),
        };

        var (arguments, parameters) = argumentsAndParameters;
        for(var i = 0; arguments is not null && parameters is not null && i < arguments.Count; i++)
        {
            var slot = ValuePack.SlotOf(parameters, arguments.Count, i);
            if(slot < 0 || slot >= parameters.Count)
            {
                continue;
            }

            var parameter = parameters[slot];
            if(SlotBorrowArguments.IsSlotBorrow(parameter))
            {
                yield return SlotBorrowArguments.Location(arguments[i]);
            }
            else if(parameter.Modifier.Direction is ByRefDirection.Ref or ByRefDirection.Out || LendingConvention.LendsStorage(parameter, arguments[i].Type))
            {
                yield return arguments[i];
            }
        }
    }

    private FactState Exchanged(FactState state, object exchange)
    {
        var before = state;
        foreach(var (written, _) in Exchanges.Stores(exchange))
        {
            if(reading.Holder(ref state, written) is { } holder)
            {
                var value = FactReading.Fresh(ref state, written.Type, RefinementFindings.Display(written), written.Node);
                state = state with { Bindings = state.Bindings.Set(holder, value), StableHolders = state.StableHolders.Remove(holder) };
                state = EndAliases(StorePresence(state, holder, null, throughAlias: false), holder);
            }
            else
            {
                state = EndPlaces(state, written);
            }

            state = EndReached(state, written);
        }

        foreach(var (target, value) in Exchanges.Stores(exchange))
        {
            state = StorePresence(state, BodyHolders.Named(target), value, before: before);
        }

        return state;
    }

    private FactState EndPlaces(FactState state, Expression place)
    {
        if(!BodyHolders.ReturnsRef(place))
        {
            return state;
        }

        foreach(var named in BodyHolders.Places(place))
        {
            if(reading.Holder(ref state, named) is { } holder)
            {
                state = state.Bindings.Get(holder) is not null ? End(state, holder) : EndAliases(state, holder);
            }
        }

        return state;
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
        else if(condition is IsPatternExpression test && IntegralTypes.Range(test.Scrutinee.Type) is not null && Requirement.Of(test.Pattern) is { } required)
        {
            var term = reading.Read(ref state, test.Scrutinee);
            var current = state;
            var denial = ContractReader.Denial(required, term, bound => reading.Symbol(ref current, bound));
            state = current;
            if(denial is not null)
            {
                if(!holds)
                {
                    state = state with { Bag = state.Bag.AddAlternatives(denial) };
                }
                else
                {
                    state = state with { Bag = state.Bag.AddAlternatives(ContractReader.Intervals(required.Values, term)) };
                    foreach(var bound in required.Bounds)
                    {
                        if(reading.Symbol(ref state, bound) is { } symbol)
                        {
                            state = state with { Bag = state.Bag.Add(ContractReader.Compare(term, bound.Kind, symbol)) };
                        }
                    }
                }
            }
        }
        else if(condition is IsPatternExpression realTest && RealRequirement.KindOf(realTest.Scrutinee.Type) is { } realKind
            && RealRequirement.Of(realTest.Pattern, realKind) is { } matched)
        {
            if(RealFacts.Within(holds ? matched : matched.Not(), reading.Read(ref state, realTest.Scrutinee)) is { } within)
            {
                state = state with { Bag = within is [var only] ? only.Facts.Aggregate(state.Bag, (bag, fact) => bag.Add(fact)) : state.Bag.AddAlternatives(within) };
            }
        }
        else if(condition is IsPatternExpression textTest && holds && IsString(textTest.Scrutinee.Type) && Matching.Stated(textTest.Pattern) is { Length: > 0 } patterns
            && reading.Read(ref state, textTest.Scrutinee) is { Constant.IsZero: true, Variables: [var text] } read && read.Multipliers[0].IsOne)
        {
            var witness = FactReading.Fresh(ref state, textTest.Scrutinee.Type, RefinementFindings.Display(textTest.Scrutinee), textTest.Node);
            state = state with
            {
                Bag = state.Bag.Add(new Fact(new Term(witness).Subtract(new Term(text)), Relation.Equal)),
                Details = state.Details.SetItem(witness, Knowledge.Unknown with { Matches = [.. patterns] }),
            };
        }
        else if(condition is LocalReferenceExpression { Type.FullyQualifiedName: "Standard.Boolean" } boolean)
        {
            var term = reading.Read(ref state, boolean);
            state = state with { Bag = state.Bag.Add(new Fact(term.Subtract(new Term(holds ? 1 : 0)), Relation.Equal)) };
        }
        else if(condition is IsPatternExpression patternTest)
        {
            state = SlotReads.LearnPattern(state, reading, patternTest, holds);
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