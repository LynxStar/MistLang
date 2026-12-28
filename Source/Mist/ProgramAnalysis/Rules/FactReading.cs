using Mist.ProgramAnalysis.Content;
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
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class FactReading(LiftedReturns lifted, FactValues values)
{
    private readonly HashSet<Value> learningSlotFacts = [];

    public FactReading(FlowGraphs graphs) : this(new LiftedReturns(graphs), graphs.FactValues)
    {
    }

    public Term Read(ref FactState state, Expression expression)
    {
        var term = ReadTerm(ref state, expression);
        if(expression is MemberAccessExpression access && SlotReads.Parameter(access) is { } slot
            && SlotReads.Argument(access, slot) is (CapturedValue or RefinementArgument) and var argument && SlotReads.IsStamped(slot))
        {
            state = SlotReads.LearnStamped(state, term, argument, slot);
        }

        return term;
    }

    private Term ReadTerm(ref FactState state, Expression expression)
    {
        if(state.Results.TryGetValue(expression, out var result) && expression is not LocalReferenceExpression and not FieldReferenceExpression and not MemberAccessExpression)
        {
            return result;
        }

        if(expression is SwitchExpression && state.Bindings.Get(expression) is { } selected)
        {
            return new Term(selected);
        }

        if(expression is CloneExpression clone)
        {
            return Read(ref state, clone.Source);
        }

        if(expression is ImplicitConversionExpression { Operator: null, AmbiguousOperators.Count: 0 } identity
            && Requirement.Unrefined(identity.Type) is StructType structure
            && ReferenceEquals(structure, Requirement.Unrefined(identity.Operand.Type)))
        {
            var prepared = state;
            var operand = Evaluated(ref prepared, identity.Operand);
            if(operand is { Constant.IsZero: true, Variables: [var held] } && operand.Multipliers[0].IsOne
                && prepared.Details.GetValueOrDefault(held)?.StampedRefinements.IsEmpty == false)
            {
                state = prepared;
                return operand;
            }
        }

        if(expression is ImplicitConversionExpression { Operator: null } conversion && IntegralTypes.Range(conversion.Type) is { } range)
        {
            var operand = Evaluated(ref state, conversion.Operand);
            var temporary = values.Create(conversion.Type, "conversion", conversion.Node);
            var bag = AddRange(state.Bag, temporary, range);
            if(Chain.Prove(bag, BoundsDenial(operand, range), operand.Variables.ToHashSet()) is Proven)
            {
                return operand;
            }
        }

        if(expression is UnaryExpression { OperatorKind: UnaryOperatorKind.Negate, Operator: null or { Modifiers.IsIntrinsic: true } } unary)
        {
            var term = Evaluated(ref state, unary.Operand).Scale(-1);
            if(Exactness.Holds(unary, term, state.Bag))
            {
                return term;
            }
        }
        else if(expression is BinaryExpression { Operator: null or { Modifiers.IsIntrinsic: true } } binary
            && (IntegralTypes.Range(binary.Type) is not null || RealRequirement.KindOf(binary.Type) is not null))
        {
            return Operation(ref state, binary, Evaluated(ref state, binary.Left), Evaluated(ref state, binary.Right));
        }
        else if(expression is UnaryExpression { OperatorKind: UnaryOperatorKind.LogicalNot, Operator: null or { Modifiers.IsIntrinsic: true } } negation
            && Requirement.Unrefined(negation.Type).FullyQualifiedName == WellKnownTypes.Boolean.FullyQualifiedName)
        {
            return new Term(1).Subtract(Evaluated(ref state, negation.Operand));
        }
        else if(Terms.Read(expression, _ => null) is { } constant)
        {
            return constant;
        }

        if(expression is MemberAccessExpression read && SlotReads.Parameter(read) is { } slot && SlotReads.Argument(read, slot) is { } argument
            && (SlotReads.StandsForOneValue(argument) || slot.DeclaringType is not (ClassType or StructType or AbstractType))
            && argument is not (UnknownType or UnknownValueType) && SlotReads.Value(ref state, this, argument, null, slot) is { } closed)
        {
            var receiver = Read(ref state, read.Receiver);
            if(receiver is { Constant.IsZero: true, Variables: [var owner] } && closed is { Constant.IsZero: true, Variables: [var held] } && closed.Multipliers[0].IsOne
                && slot.DeclaringType is ClassType or StructType)
            {
                state = state with { Bindings = state.Bindings.Set(new MemberHolder(owner, slot), held) };
            }

            return closed;
        }

        if(Holder(ref state, expression) is { } holder)
        {
            return Held(ref state, expression, holder);
        }

        if(expression is MemberAccessExpression && state.Results.TryGetValue(expression, out var evaluated))
        {
            return evaluated;
        }

        var fresh = Fresh(ref state, expression.Type, RefinementFindings.Display(expression), expression.Node, Declares(expression));
        if(fresh.IsReal && expression is LiteralExpression literal && RealNumbers.Of(literal.Value) is { } exact)
        {
            state = state with { Bag = state.Bag.Add(new Fact(new Term(fresh).Scale(exact.Denominator).Subtract(new Term(exact.Numerator)), Relation.Equal)) };
        }

        else if(expression is LiteralExpression && LiteralValue.Of(expression) is { Value: string } text)
        {
            state = state with { Details = state.Details.SetItem(fresh, Knowledge.Unknown with { Literal = text }) };
        }

        if(lifted.Produced(expression) is { } produced)
        {
            state = state with { Bag = AddValues(state.Bag, fresh, produced) };
        }

        var instance = expression is InvocationExpression call ? (call.Receiver as MemberAccessExpression)?.Receiver : null;
        AddSymbols(ref state, fresh, expression.Type, instance);
        if(Lengths.RunTimeSize(expression) is { } size)
        {
            Measure(ref state, fresh, expression.Type, size, Evaluated(ref state, size));
        }

        return new Term(fresh);
    }

    public Term Own(ref FactState state, MemberAccessExpression read)
    {
        var slot = SlotReads.Parameter(read)!;
        var pinned = SlotReads.Argument(read, slot) is not { } closed || !SlotReads.StandsForOneValue(closed);

        return pinned && state.Results.TryGetValue(read.Receiver, out var evaluated) && evaluated is { Constant.IsZero: true, Variables: [var owner] } && evaluated.Multipliers[0].IsOne
            ? HoldSlot(ref state, owner, read, slot)
            : Read(ref state, read);
    }

    public Term HoldSlot(ref FactState state, Value owner, MemberAccessExpression read, TypeParameter slot)
    {
        return Held(ref state, read, new MemberHolder(owner, SlotReads.Member(read) ?? slot));
    }

    public Term FieldOf(ref FactState state, MemberAccessExpression access, Term receiver)
    {
        return receiver is { Constant.IsZero: true, Variables: [var owner] } && receiver.Multipliers[0].IsOne
            && SourcePlace.Of(access).CanonicalField is { } field
            ? Held(ref state, access, new MemberHolder(owner, field))
            : Evaluated(ref state, access);
    }

    private static object? ControlledMember(FactState state, MemberAccessExpression access, Value owner)
    {
        if(access is { IsConditional: true } or { IsFailed: true })
        {
            return null;
        }

        return state.Controlled.Contains(owner) || (access is
        {
            Receiver: LocalReferenceExpression { Local: var local },
            Member: FieldResult { Field: { Modifiers.IsRef: false } field },
        } && state.Holders.OwnsStruct(local) && !state.Unseen.Contains(field))
            ? ObjectMembers.OwnState(access.Member) : null;
    }

    private Term Held(ref FactState state, Expression expression, object holder)
    {
        var stable = !state.Unseen.Contains(holder) && expression switch
        {
            MemberAccessExpression held when holder is MemberHolder { Receiver: var owner } && ControlledMember(state, held, owner) is not null => true,
            MemberAccessExpression access => (access.Receiver is ThisExpression && access.Member is FieldResult)
                || SlotReads.Member(access) is not null || StableTupleSlot(state, access) is not null
                || ResultTypes.IsTag(access.Member) || (access.Member is { } member && StableMembers.IsStable(member)),
            PropertyReferenceExpression property => StableMembers.IsStable(new PropertyResult(property.Property, property.Property.DeclaringType!, [])),
            _ => true,
        };
        if(stable && state.Bindings.Get(holder) is { } existing)
        {
            if(state.Details.GetValueOrDefault(existing)?.NeedsSlotFactsOnRead == true
                && expression is MemberAccessExpression slot && SlotReads.Contract(slot) is { } slotContract
                && learningSlotFacts.Add(existing))
            {
                try
                {
                    LearnTypeFacts(ref state, existing, slotContract, declared: true);
                    LearnReadFacts(ref state, existing, slot, slotContract);
                }
                finally
                {
                    _ = learningSlotFacts.Remove(existing);
                }
            }

            return new Term(existing);
        }

        if(!stable && state.Results.TryGetValue(expression, out var evaluated))
        {
            return evaluated;
        }

        var parameter = (expression as LocalReferenceExpression)?.Local.Parameter;
        if(stable && parameter is { Modifier: { IsReadonly: true, IsRef: false, Direction: ByRefDirection.None } }
            && state.Bindings.Get(parameter) is { } readonlyValue)
        {
            state = state with { Bindings = state.Bindings.Set(holder, readonlyValue) };
            return new Term(readonlyValue);
        }

        var contract = SlotReads.Contract(expression) ?? expression.Type;
        var value = stable && parameter is not null && state.Bindings.Get(parameter) is { } supplied
            ? supplied : Fresh(ref state, contract, RefinementFindings.Display(expression), expression.Node);
        if(parameter is not null && stable)
        {
            state = state with { Bindings = state.Bindings.Set(parameter, value) };
        }

        if(stable)
        {
            state = state with { Bindings = state.Bindings.Set(holder, value) };
        }

        LearnReadFacts(ref state, value, expression, contract);
        if(stable && holder is TypeParameter { IsDependent: true } dependent)
        {
            Relate(ref state, dependent);
        }

        return new Term(value);
    }

    private void LearnReadFacts(ref FactState state, Value value, Expression expression, IMistType contract)
    {
        if(expression is MemberAccessExpression access2 && SlotReads.IsLength(access2))
        {
            state = state with { Bag = AddValues(state.Bag, value, FactFlow.Length(state, access2.Receiver, lifted) ?? Admitted.AtLeast(0)) };
        }

        if(lifted.Produced(expression) is { } heldLift)
        {
            state = state with { Bag = AddValues(state.Bag, value, heldLift) };
        }

        if(expression is MemberAccessExpression slotRead && SlotReads.Parameter(slotRead) is { } held && SlotReads.Argument(slotRead, held) is { } closing
            && SlotReads.Refinement(state, closing) is { } refinement)
        {
            state = state with { Bag = AddValues(state.Bag, value, refinement) };
        }

        AddSymbols(ref state, value, contract, (expression as MemberAccessExpression)?.Receiver);
    }

    private static Field? StableTupleSlot(FactState state, MemberAccessExpression access)
    {
        return TupleStorage.Projection(access) is { } field && !state.Unseen.Contains(field)
            && (SlotReads.HasSlots(access.Type) || IntegralTypes.Range(access.Type) is not null || Requirement.Unrefined(access.Type) is ITupleType)
            && StableTupleReceiver(state, access.Receiver) ? field : null;
    }

    private static bool StableTupleReceiver(FactState state, Expression expression)
    {
        return expression switch
        {
            TupleLiteralExpression => true,
            MemberAccessExpression nested => TupleStorage.Projection(nested) is { } field && !state.Unseen.Contains(field)
                && StableTupleReceiver(state, nested.Receiver),
            _ => TupleStorage.ByValueLocal(expression) is { } local && !state.Unseen.Contains(local),
        };
    }

    // Every closing of the declaration proves all its wheres together, so a where on a sibling that names this
    // slot holds wherever the slot is read (flow-sensitive-refinement-inference Requirement 1.1).
    private void Relate(ref FactState state, TypeParameter dependent)
    {
        var siblings = ((IHasTypeParameters?)dependent.DeclaringMethod ?? dependent.DeclaringType as IHasTypeParameters)?.TypeParametersList ?? [];
        foreach(var sibling in siblings)
        {
            if(!ReferenceEquals(sibling, dependent) && state.Bindings.Get(sibling) is null
                && ClosingRelations.Of(sibling) is { } relation && relation.Bounds.Any(bound => ClosingRelations.Named(bound).Contains(dependent)))
            {
                _ = Symbol(ref state, new SymbolicBound(sibling.Name, ComparisonKind.Equal) { Named = sibling });
            }
        }
    }

    public static void CarryLength(ref FactState state, Term source, IMistType sourceType, Value target, IMistType targetType)
    {
        if(source is { Constant.IsZero: true, Variables: [var from] } && source.Multipliers[0].IsOne
            && state.Bindings.Get(new MemberHolder(from, LengthMember(sourceType))) is { } length)
        {
            state = state with { Bindings = state.Bindings.Set(new MemberHolder(target, LengthMember(targetType)), length) };
        }
    }

    private void Measure(ref FactState state, Value sequence, IMistType type, Expression measured, Term size)
    {
        var length = size is { Constant.IsZero: true, Variables: [var named] } && size.Multipliers[0].IsOne
            ? named
            : Fresh(ref state, measured.Type, RefinementFindings.Display(measured), measured.Node);
        state = state with
        {
            Bindings = state.Bindings.Set(new MemberHolder(sequence, LengthMember(type)), length),
            Bag = state.Bag.Add(new Fact(new Term(length).Subtract(size), Relation.Equal)).Add(new Fact(new Term(length).Scale(-1)))
                .Add(new Fact(new Term(length).Subtract(new Term(int.MaxValue)))),
        };
    }

    public Term Evaluated(ref FactState state, Expression expression)
    {
        return state.Results.TryGetValue(expression, out var term) ? term : Read(ref state, expression);
    }

    public Term Operation(ref FactState state, BinaryExpression operation, Term left, Term right)
    {
        if(BitwiseOperators.IsBinary(operation.OperatorKind))
        {
            return Bitwise(ref state, operation, left, right);
        }

        if(operation.OperatorKind == BinaryOperatorKind.Divide && right is { Variables.Length: 0, Constant.IsZero: false } && Exactness.Holds(operation, left, state.Bag))
        {
            var quotient = Fresh(ref state, operation.Type, RefinementFindings.Display(operation), operation.Node, Declares(operation));
            state = state with { Bag = state.Bag.Add(new Fact(new Term(quotient).Scale(right.Constant).Subtract(left), Relation.Equal)) };
            return new Term(quotient);
        }

        var term = operation.OperatorKind switch
        {
            BinaryOperatorKind.Add => left.Add(right),
            BinaryOperatorKind.Subtract => left.Subtract(right),
            BinaryOperatorKind.Multiply when left.Variables.Length == 0 => right.Scale(left.Constant),
            BinaryOperatorKind.Multiply when right.Variables.Length == 0 => left.Scale(right.Constant),
            _ => null,
        };
        if(term is not null && Exactness.Holds(operation, term, state.Bag))
        {
            return term;
        }

        var value = Fresh(ref state, operation.Type, RefinementFindings.Display(operation), operation.Node, Declares(operation));
        return new Term(value);
    }

    private static bool Declares(Expression expression)
    {
        return RealRequirement.KindOf(expression.Type) is null || Requirement.TrustsResultType(expression);
    }

    public object? Holder(ref FactState state, Expression expression)
    {
        if(expression is MemberAccessExpression { Receiver: not ThisExpression } access)
        {
            var receiver = Read(ref state, access.Receiver);
            if(receiver is { Constant.IsZero: true, Variables: [var owner] }
                && (SlotReads.Member(access) ?? StableTupleSlot(state, access) ?? ControlledMember(state, access, owner)) is { } member)
            {
                return new MemberHolder(owner, member);
            }
        }

        return SourcePlace.Of(expression) switch
        {
            { Property: { } property, Receiver: null } => property,
            { Site: TypeReferenceExpression, Declaration: TypeParameter { IsDependent: true } dependent } => dependent,
            _ => Terms.Holder(expression, state.Bindings),
        };
    }

    public static MemberAccessExpression Rebased(MemberAccessExpression member, Expression receiver)
    {
        var found = Requirement.Unrefined(receiver.Type) is ConstructedType { Definition: ConcreteType { TypeParametersList: [_, { IsDependent: true } length, ..] } }
            && member.Member is TypeResult ? new TypeResult(length) : member.Member;
        return new MemberAccessExpression(member.Node, receiver, member.MemberName, member.Type, member: found);
    }

    public static object LengthMember(IMistType type)
    {
        return Requirement.Unrefined(type) is ConstructedType { Definition: ConcreteType { TypeParametersList.Count: > 1 } definition }
            ? definition.TypeParametersList[1] : "Length";
    }

    public Value Fresh(ref FactState state, IMistType type, string name, SyntaxNode node, bool declared = true)
    {
        var value = values.Create(type, name, node);
        LearnTypeFacts(ref state, value, type, declared);
        return value;
    }

    private static void LearnTypeFacts(ref FactState state, Value value, IMistType type, bool declared)
    {
        var bag = state.Bag;
        if(IntegralTypes.Range(type) is { } range)
        {
            bag = AddRange(bag, value, range);
        }

        if(declared && Requirement.ValuesOf(type) is { } admitted)
        {
            bag = AddValues(bag, value, admitted);
        }

        if(declared && value.IsReal && (type is LiftedType || Requirement.Refined(type) is not null) && RealRequirement.Literal(type) is { } real
            && RealFacts.Within(real, new Term(value)) is [var within])
        {
            bag = within.Facts.Aggregate(bag, (facts, fact) => facts.Add(fact));
        }

        state = state with { Bag = bag };
    }

    public Term? Symbol(ref FactState state, SymbolicBound bound, Expression? instance = null)
    {
        if(bound.Operand is MemberAccessExpression measured)
        {
            return Read(ref state, measured);
        }

        if(bound.Operand is not null)
        {
            var current = state;
            var operand = ContractReader.Limit(bound, symbol => Symbol(ref current, symbol, instance));
            state = current;
            return operand;
        }

        if(bound.Named is LocalVariable local)
        {
            return Read(ref state, new LocalReferenceExpression(local is SlotCapture capture ? capture.Initializer.Node : local.Parameter?.DeclarationNode!, local));
        }

        if(bound.Named is Parameter parameter)
        {
            if(state.Bindings.Values.Keys.OfType<LocalVariable>().FirstOrDefault(local => ReferenceEquals(local.Parameter, parameter)) is { } found)
            {
                return Read(ref state, new LocalReferenceExpression(found.Parameter?.DeclarationNode!, found));
            }

            if(state.Bindings.Get(parameter) is not { } supplied)
            {
                supplied = Fresh(ref state, parameter.Type, parameter.Name, parameter.DeclarationNode!);
                state = state with { Bindings = state.Bindings.Set(parameter, supplied) };
                AddSymbols(ref state, supplied, parameter.Type);
            }

            return new Term(supplied);
        }

        if(bound is { Member: Field or Property, Receiver: { } receiver })
        {
            return Read(ref state, Through(new LocalReferenceExpression(receiver.Parameter?.DeclarationNode!, receiver), bound.Member));
        }

        if(bound.Member is Field field)
        {
            return Read(ref state, instance is null || field.Modifiers.IsStatic ? new FieldReferenceExpression(field.DeclarationNode!, field) : Through(instance, field));
        }

        if(bound.Member is Property property)
        {
            return Read(ref state, instance is null || property.Modifiers.IsStatic ? new PropertyReferenceExpression(property.DeclarationNode!, property) : Through(instance, property));
        }

        if(bound.Named is TypeParameter { IsDependent: true } dependent && dependent.Domain is { } domain)
        {
            if(state.Bindings.Get(dependent) is not { } value)
            {
                value = Fresh(ref state, domain, dependent.Name, null!);
                state = state with { Bindings = state.Bindings.Set(dependent, value) };
                if(Requirement.Of(dependent.Refinement) is { } predicate)
                {
                    state = state with { Bag = AddValues(state.Bag, value, predicate.Values) };
                    foreach(var constraint in predicate.Bounds)
                    {
                        if(Symbol(ref state, constraint) is { } term)
                        {
                            state = state with { Bag = state.Bag.Add(ContractReader.Compare(new Term(value), constraint.Kind, term)) };
                        }
                    }
                }

                Relate(ref state, dependent);
            }

            return new Term(value);
        }

        return null;
    }

    public static MemberAccessExpression Through(Expression receiver, object member)
    {
        return member switch
        {
            Field field => new MemberAccessExpression(receiver.Node, receiver, field.Name, field.Type,
                member: new FieldResult(field, field.DeclaringType ?? receiver.Type, [])),
            Property property => new MemberAccessExpression(receiver.Node, receiver, property.Name, property.Type,
                member: new PropertyResult(property, property.DeclaringType ?? receiver.Type, [])),
            _ => throw new ArgumentException($"A member bound names a field or a property, not {member.GetType().Name}.", nameof(member)),
        };
    }

    public void AddSymbols(ref FactState state, Value value, IMistType type, Expression? instance = null)
    {
        if((RealRequirement.KindOf(type) is null ? Requirement.OfType(type) : Requirement.OfReal(type)) is not { } required)
        {
            return;
        }

        foreach(var bound in required.Bounds)
        {
            if(Symbol(ref state, bound, instance) is not { } term)
            {
                continue;
            }

            if(RealRequirement.KindOf(type) is not { } kind)
            {
                state = state with { Bag = state.Bag.Add(ContractReader.Compare(new Term(value), bound.Kind, term)) };
            }
            else if(bound.Operand is null && RealFacts.Bound(kind, new Term(value), bound.Kind, term) is { } fact)
            {
                state = state with { Bag = state.Bag.Add(fact) };
            }
        }
    }

    public static Bag AddValues(Bag bag, Value value, Admitted values)
    {
        return values.IsEverything || value.IsReal ? bag : bag.Add(Fact.In(value, IntegralSet.Of(values)));
    }

    private static Bag AddRange(Bag bag, Value value, IntegralInterval range)
    {
        return bag.Add(Fact.In(value, new IntegralSet([range])));
    }

    private static IReadOnlyList<Alternative> BoundsDenial(Term term, IntegralInterval range)
    {
        var result = new List<Alternative>();
        if(range.Low is { } low)
        {
            result.Add(new Alternative([new Fact(term.Add(new Term(1 - low)))]));
        }

        if(range.High is { } high)
        {
            result.Add(new Alternative([new Fact(term.Scale(-1).Add(new Term(high + 1)))]));
        }

        return result;
    }
}