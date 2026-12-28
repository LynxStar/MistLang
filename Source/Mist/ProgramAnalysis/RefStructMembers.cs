using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The members a ref struct inherits from an ordinary struct and cannot run, because their bodies use <c>this</c> as an
/// abstract, to which a ref struct does not convert (ref-structs Requirement 3.11). Deriving stays legal (3.12), so each
/// use of such a member is refused and the emitter writes its copy without the body. Both ask here: a use this misses
/// would reach the missing body when the program runs. <c>unknown</c> takes a copy of the base struct, which is no such use.
/// </summary>
internal static class RefStructMembers
{
    internal readonly record struct Use(object Member, PropertyAccessor? Accessor, object Node, Expression? Receiver, IMistType? On)
    {
        public SyntaxNode At => Node switch
        {
            ObjectInitializerAssignment entry => entry.Node,
            PropertySubpattern tested => tested.Node,
            Pattern pattern => pattern.Node,
            ForEachStatement loop => loop.Collection.Node,
            _ => ((Expression)Node).Node,
        };

        public bool IsOnSelf => Receiver is null ? On is null : IsSelf(Receiver);

        private static bool IsSelf(Expression value)
        {
            return value is ThisExpression || (value is SwitchExpression choice && choice.Arms.All(arm => IsSelf(arm.Result)));
        }
    }

    public static RefStructDefaults.Use? Boxed(CloneDerivation clones, IMistType receiver, object member, PropertyAccessor? accessor = null)
    {
        return Boxed(clones, receiver, member, accessor, new HashSet<object>(ReferenceEqualityComparer.Instance));
    }

    private static RefStructDefaults.Use? Boxed(CloneDerivation clones, IMistType receiver, object member, PropertyAccessor? accessor, HashSet<object> visited)
    {
        member = (member as Method)?.SourceDeclaration ?? member;
        if(Inherited(receiver, member) is not { } closing || !visited.Add(accessor ?? member))
        {
            return null;
        }

        if(accessor?.ExpressionBody is ThisExpression self && member is Property { Type: var type } && IsBoxed(self, type))
        {
            return new RefStructDefaults.Use(self, closing.Apply(type, interner: null));
        }

        var body = accessor is null ? (member as Method)?.Body : (object?)accessor.Body ?? accessor.ExpressionBody;
        var nodes = body is null ? [] : BodyWalker.DescendantsAndSelf(body).ToList();
        var interner = new TypeInterner();

        return nodes.Select(node => Taken(node, interner)).FirstOrDefault(taken => taken is not null) is { } boxed
            ? boxed with { Target = closing.Apply(boxed.Target, interner: null) }
            : (member is Constructor constructor ? Chained(clones, receiver, constructor, visited) : null)
            ?? Uses(nodes).Where(use => use.IsOnSelf).Select(use => Boxed(clones, receiver, use.Member, use.Accessor, visited) ?? Defaulted(clones, receiver, use, visited))
                .FirstOrDefault(found => found is not null)
            ?? Answering(clones, receiver, nodes, visited);
    }

    public static RefStructDefaults.Use? Chained(CloneDerivation clones, IMistType receiver, object constructor)
    {
        return Chained(clones, receiver, constructor, new HashSet<object>(ReferenceEqualityComparer.Instance));
    }

    private static RefStructDefaults.Use? Chained(CloneDerivation clones, IMistType receiver, object constructor, HashSet<object> visited)
    {
        var chained = PurityJudge.ChainedOf(constructor);
        while(chained is ConcreteType)
        {
            chained = PurityJudge.ChainedOf(chained);
        }

        return chained is null ? null : Boxed(clones, receiver, chained, null, visited);
    }

    public static RefStructDefaults.Use? Answered(CloneDerivation clones, IMistType receiver, Use use)
    {
        return Answers(clones, receiver, use).Select(answer => Boxed(clones, receiver, answer.Member, answer.Accessor)).FirstOrDefault(found => found is not null);
    }

    public static RefStructDefaults.Use? Answering(CloneDerivation clones, IMistType receiver, IReadOnlyList<object> nodes, HashSet<object> visited)
    {
        return !HasBase(receiver) ? null : Uses(nodes).Where(use => use.IsOnSelf).SelectMany(use => Answers(clones, receiver, use))
            .Select(answer => Boxed(clones, receiver, answer.Member, answer.Accessor, visited)).FirstOrDefault(found => found is not null);
    }

    public static bool HasBase(IMistType type)
    {
        return RefStructs.Is(type) && ConformanceAnalyzer.ReceiverChain(type).Any(link => link.Type is StructType { IsRef: false });
    }

    private static RefStructDefaults.Use? Defaulted(CloneDerivation clones, IMistType receiver, Use use, HashSet<object> visited)
    {
        return use.Node is InvocationExpression call && QualifiedAnswers.SlotOwner(use.Member) is { } owner
            ? QualifiedAnswers.Reached(receiver).Where(each => ReferenceEquals(each.Abstract, owner))
                .Select(each => RefStructDefaults.Called(clones, receiver, each.Closing, call, visited)).FirstOrDefault(found => found is not null)
            : null;
    }

    public static IEnumerable<Use> Uses(IReadOnlyList<object> nodes)
    {
        var receivers = new UseReceivers(nodes);
        var stored = nodes.OfType<AssignmentExpression>().Where(assignment => !assignment.IsCoalescing)
            .SelectMany(Deconstructions.Pairs).Select(pair => pair.Target).ToHashSet(ReferenceEqualityComparer.Instance);

        var matched = new Dictionary<object, Expression>(ReferenceEqualityComparer.Instance);
        foreach(var (tested, value) in nodes.SelectMany(Matches))
        {
            matched[tested] = value;
        }

        var named = Named(nodes);

        return nodes.SelectMany(node => At(node, stored, receivers, matched.GetValueOrDefault(node)))
            .Select(use => Self(use.Receiver, named) is { } self ? use with { Receiver = self } : use);
    }

    /// <summary>
    /// The locals a pattern binds to <c>this</c> in a default. The default's own abstract is the only type such a local
    /// can have, so it stays the ref struct itself, where one bound in an inherited body holds a copy of the base struct.
    /// </summary>
    public static Dictionary<LocalVariable, ThisExpression> Named(IReadOnlyList<object> nodes)
    {
        var named = new Dictionary<LocalVariable, ThisExpression>(ReferenceEqualityComparer.Instance);
        var bound = Bound(nodes).ToList();
        int known;
        do
        {
            known = named.Count;
            foreach(var (local, value) in bound)
            {
                if(Self(value, named) is { } self && IsAbstract(self.Type))
                {
                    named[local] = self;
                }
            }
        }
        while(named.Count > known);

        return named;
    }

    public static IEnumerable<(LocalVariable Local, Expression Value)> Bound(IEnumerable<object> nodes)
    {
        return nodes.SelectMany(Matches).Where(match => match.Node is LocalVariable).Select(match => ((LocalVariable)match.Node, match.Value));
    }

    public static ThisExpression? Self(object? value, Dictionary<LocalVariable, ThisExpression> named)
    {
        return value switch
        {
            ThisExpression self => self,
            LocalReferenceExpression { Local: var local } => named.GetValueOrDefault(local),
            SwitchExpression choice when choice.Arms.Select(arm => arm.Result is ThisExpression ? null : Self(arm.Result, named)).ToList() is var chosen && !chosen.Contains(null) => chosen.FirstOrDefault(),
            _ => null,
        };
    }

    private static IEnumerable<Use> At(object node, HashSet<object?> stored, UseReceivers receivers, Expression? matched)
    {
        return node switch
        {
            InvocationExpression { Method: { } method } call => [new Use(method, null, call, Operands.ReceiverOf(call), null)],
            AssignmentExpression assignment => Deconstructions.Pairs(assignment).SelectMany(pair => Accessed(pair.Target, isWritten: true)),
            CompoundAssignmentExpression compound => Accessed(compound.Target, isWritten: true),
            SwapExpression or ReplaceExpression => Exchanges.Written(node).SelectMany(target => Accessed(target, isWritten: true)),
            MemberAccessExpression or PropertyReferenceExpression => stored.Contains(node) ? [] : Accessed((Expression)node, isWritten: false),
            IndexExpression index => [.. stored.Contains(node) ? [] : Accessed(index, isWritten: false), .. Reads(index, new IndexCalls(index).Potential(), index.Receiver, null)],
            ObjectInitializerAssignment { Add: { } add } entry => [new Use(add, null, entry, null, receivers.Of(entry))],
            ObjectInitializerAssignment entry when AccessorSlot.Initialized(entry) is { Setter: { } setter } property => [new Use(property, setter, entry, null, receivers.Of(entry))],
            PropertySubpattern tested when PatternCalls.GetterOf(tested) is { Getter: { } getter } property => [new Use(property, getter, tested, matched, receivers.Of(tested))],
            ListPattern list => Reads(list, PatternCalls.Of(list), matched, list.NarrowedType),
            ForEachStatement loop => Looped(loop),
            _ => [],
        };
    }

    private static IEnumerable<(object Node, Expression Value)> Matches(object node)
    {
        return node switch
        {
            IsPatternExpression test => Matched(test.Pattern, test.Scrutinee),
            SwitchExpression choice => choice.Arms.SelectMany(arm => Matched(arm.Pattern, choice.Scrutinee)),
            _ => [],
        };
    }

    private static IEnumerable<(object Node, Expression Value)> Matched(Pattern pattern, Expression value)
    {
        return pattern switch
        {
            CatchAllPattern { Binding: { } bound } => [(bound, value)],
            PropertyPattern members => [.. members.Subpatterns.Select(tested => ((object)tested, value)), .. members.Binding is { } bound ? [(bound, value)] : (IEnumerable<(object, Expression)>)[]],
            ListPattern list => [(list, value)],
            NegatedPattern negated => Matched(negated.Operand, value),
            ConjunctionPattern conjunction => conjunction.Operands.SelectMany(operand => Matched(operand, value)),
            DisjunctionPattern disjunction => disjunction.Operands.SelectMany(operand => Matched(operand, value)),
            TuplePattern tuple when value is TupleLiteralExpression { Elements: var elements } => tuple.Elements.Zip(elements).SelectMany(pair => Matched(pair.First, pair.Second)),
            _ => [],
        };
    }

    private static IEnumerable<Use> Accessed(Expression target, bool isWritten)
    {
        var slot = AccessorSlot.Of(target);
        return target is not ExtensionPropertyAccessExpression && slot.Owner is { } member
            && (isWritten ? slot.Setter ?? slot.Getter : slot.Getter) is { } accessor ? [new Use(member, accessor, target, slot.Receiver, null)] : [];
    }

    private static IEnumerable<Use> Reads(object node, IEnumerable<object> members, Expression? receiver, IMistType? on)
    {
        return members.Select(member => new Use(member, AccessorSlot.Read(member), node, receiver, on));
    }

    private static IEnumerable<Use> Looped(ForEachStatement loop)
    {
        var calls = new IterationCalls(loop);
        if(calls.Open is not { } opened)
        {
            yield break;
        }

        yield return new Use(opened, null, loop, loop.Collection, null);
        foreach(var use in Reads(loop, calls.OnEnumerator(), null, opened.ReturnType))
        {
            yield return use;
        }
    }

    private static IEnumerable<(object Member, PropertyAccessor? Accessor)> Answers(CloneDerivation clones, IMistType receiver, Use use)
    {
        var fillers = ConformanceAnalyzer.Fillers(receiver).ToList();
        foreach(var (closing, contract, substitution, _) in QualifiedAnswers.Reached(receiver))
        {
            var answer = use.Member switch
            {
                Method slot when ReferenceEquals(QualifiedAnswers.SlotOwner(slot), contract) => Answered(clones, receiver, closing, slot)
                    ?? ConformanceAnswers.Method(clones, slot, substitution, fillers, mappings: null, interner: null, receiver)?.Member,
                Property slot when ReferenceEquals(slot.DeclaringType, contract) => Answered(clones, receiver, closing, slot)
                    ?? ConformanceAnswers.Property(clones, slot, substitution, fillers, mappings: null, interner: null)?.Member,
                Indexer slot when ReferenceEquals(slot.DeclaringType, contract) => ConformanceAnswers.Indexer(slot, substitution, fillers, interner: null),
                _ => null,
            };

            switch(answer)
            {
                case Method method:
                    yield return (method, null);
                    break;

                case Property property when Same(use, property.Getter, property.Setter) is { } accessor:
                    yield return (property, accessor);
                    break;

                case Indexer indexer when Same(use, indexer.Getter, indexer.Setter) is { } accessor:
                    yield return (indexer, accessor);
                    break;
            }
        }
    }

    private static object? Answered(CloneDerivation clones, IMistType receiver, IMistType closing, object slot)
    {
        return QualifiedAnswers.At(clones, receiver, closing, slot) is { } found && (found.Qualified || found.Mapping is not null) ? found.Member : null;
    }

    private static PropertyAccessor? Same(Use use, PropertyAccessor? getter, PropertyAccessor? setter)
    {
        return ReferenceEquals(use.Accessor, (use.Member as Property)?.Setter ?? (use.Member as Indexer)?.Setter) ? setter : getter;
    }

    private static TypeSubstitution? Inherited(IMistType receiver, object member)
    {
        var declaring = member switch
        {
            Method { Modifiers.IsStatic: false } method => method.DeclaringType,
            Property { Modifiers.IsStatic: false } property => property.DeclaringType,
            Indexer { Modifiers.IsStatic: false } indexer => indexer.DeclaringType,
            _ => null,
        };

        return declaring is StructType { IsRef: false } && RefStructs.Is(receiver)
            ? ConformanceAnalyzer.ReceiverChain(receiver).FirstOrDefault(link => ReferenceEquals(link.Type, declaring)).Substitution
            : null;
    }

    private static RefStructDefaults.Use? Taken(object node, TypeInterner interner)
    {
        if(node is FunctionReferenceExpression { Receiver: null or ThisExpression } group && RefStructPositions.HoldsReceiver(group))
        {
            return new RefStructDefaults.Use(group, group.Type);
        }

        var (value, target) = node switch
        {
            CastExpression { Operator: null } cast => (cast.Operand, cast.TargetType),
            AsExpression converted => (converted.Operand, converted.TargetType),
            ImplicitConversionExpression { Operator: null } converted => (converted.Operand, converted.TargetType),
            IsPatternExpression { Pattern: not TypeTestPattern { Binding: null, Refinement: null } } test => (test.Scrutinee, Tested(test.Scrutinee, [test.Pattern])),
            SwitchExpression choice => (choice.Scrutinee, Tested(choice.Scrutinee, choice.Arms.Select(arm => arm.Pattern))),
            InvocationExpression call => (Operands.ReceiverOf(call), RefStructPositions.Extended(call.Method)),
            ExtensionPropertyAccessExpression access => (access.Receiver, RefStructPositions.Extended(access)),
            _ => default((Expression?, IMistType?)),
        };

        if(target is not null && IsBoxed(value, target))
        {
            return new RefStructDefaults.Use(value!, target);
        }

        return ValueTargets.Of(node, interner)
            .SelectMany(taken => taken is { Value: TupleLiteralExpression tuple, To: ITupleType slots } ? tuple.Elements.Zip(slots.ElementTypes) : [(taken.Value!, taken.To)])
            .Where(taken => IsBoxed(taken.First, taken.Second)).Select(taken => new RefStructDefaults.Use(taken.First, taken.Second)).FirstOrDefault();
    }

    private static IMistType? Tested(Expression scrutinee, IEnumerable<Pattern> patterns)
    {
        return patterns.SelectMany(TypeTests).Select(test => test.NarrowedType).FirstOrDefault(type => IsBoxed(scrutinee, type));
    }

    private static IEnumerable<TypeTestPattern> TypeTests(Pattern pattern)
    {
        return pattern switch
        {
            TypeTestPattern test => [test],
            PropertyPattern { TypeTest: { } test } => [test],
            NegatedPattern negated => TypeTests(negated.Operand),
            ConjunctionPattern conjunction => conjunction.Operands.SelectMany(TypeTests),
            DisjunctionPattern disjunction => disjunction.Operands.SelectMany(TypeTests),
            _ => [],
        };
    }

    private static bool IsBoxed(Expression? value, IMistType target)
    {
        var taken = Requirement.Unrefined(OptionalUnion.InnerType(target) ?? target);

        return value is ThisExpression self && (taken is IUnionType union
            ? union.Constituents.Any(IsAbstract) && !union.Constituents.Any(each => each is UnknownType
                || ConformanceAnalyzer.ReceiverChain(self.Type).Any(link => ReferenceEquals(link.Type, PurityJudge.DefinitionOf(each))))
            : IsAbstract(taken));
    }

    private static bool IsAbstract(IMistType type)
    {
        return PurityJudge.DefinitionOf(type) is AbstractType;
    }
}