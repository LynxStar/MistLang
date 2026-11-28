using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// A read settles only the slots it needs to avoid repeated complaints on that path. Pattern bindings
/// become assigned only on success. Constructor fields exclude type parameters, whose defaults depend
/// on the closing, and are read-checked only through explicit <c>this</c>: bare reads, calls on
/// <c>this</c> and handing <c>this</c> away stay admitted. The stricter policy is MIST-120 in Carbonek.
/// </summary>
internal sealed class DefiniteAssignmentAnalyzer : IProgramAnalyzer
{
    public string Id => "flow-framework";

    public void Analyze(AnalysisContext context)
    {
        foreach(var root in context.Bodies)
        {
            var constructor = root.Member as Constructor;
            var storage = constructor is { Modifiers.IsStatic: false, ChainKind: not ConstructorChainKind.This, DeclaringType: ConcreteType owner }
                && ReferenceEquals(root.Root, constructor.Body)
                ? Unassigned(owner)
                : [];

            var tracked = BodyWalker.DescendantsAndSelf(root.Root)
                .OfType<LocalDeclarationStatement>()
                .Where(declaration => declaration.Initializer is null)
                .Select(declaration => declaration.Local)
                .Concat(PatternLocals(root.Root))
                .Distinct<LocalVariable>(ReferenceEqualityComparer.Instance);

            var graph = context.GraphOf(root);
            var slots = new LocalAssignmentSlots(tracked, root.Root);
            var flow = new DefiniteAssignment(context, slots, storage, constructor, LocalFunctionReads.Of(graph));
            var solution = flow.Judge(graph, DefiniteAssignment.Nothing);

            if(constructor is null || !solution.ReachesExit)
            {
                continue;
            }

            foreach(var member in storage.Where(member => !solution.AtExit.Contains(member)))
            {
                context.Report(
                    ProgramAnalysisDiagnostics.FieldNotDefinitelyAssigned, constructor.DeclarationNode!, [],
                    new NameValue(NameOf(member)), new NameValue(constructor.Name), DiagnosticSnapshot.Type(TypeOf(member)));
            }
        }
    }

    private static IEnumerable<LocalVariable> PatternLocals(object body)
    {
        return BodyWalker.DescendantsAndSelf(body).OfType<Pattern>()
            .Select(pattern => pattern.Binding).OfType<LocalVariable>();
    }

    private static List<object> Unassigned(ConcreteType owner)
    {
        return InstanceStorage.Of(owner)
            .Where(slot => !Defaultability.IsUndecided(slot.Type) && !StorageDefaults.HasConstructorDefault(slot))
            .Select(slot => slot.Member)
            .ToList();
    }

    private static string NameOf(object member)
    {
        return member switch
        {
            Field field => field.Name,
            Property property => property.Name,
            LocalVariable local => local.Name,
            _ => throw new InvalidOperationException($"ICE: {member.GetType().Name} is not storage definite assignment tracks."),
        };
    }

    private static IMistType TypeOf(object member)
    {
        return member switch
        {
            Field field => field.Type,
            Property property => property.Type,
            _ => throw new InvalidOperationException($"ICE: {member.GetType().Name} is not storage definite assignment tracks."),
        };
    }

    private sealed class DefiniteAssignment(
        AnalysisContext context,
        LocalAssignmentSlots slots,
        IReadOnlyList<object> storage,
        Constructor? constructor,
        IReadOnlyDictionary<Method, IReadOnlySet<LocalStoragePath>> functionReads) : IFlowLattice<ImmutableHashSet<object>>
    {
        public static readonly ImmutableHashSet<object> Nothing = ImmutableHashSet.Create<object>(ReferenceEqualityComparer.Instance);

        private ThisTiers? tiers;

        public ImmutableHashSet<object> Join(ImmutableHashSet<object> left, ImmutableHashSet<object> right)
        {
            return left.Intersect(right);
        }

        public bool Same(ImmutableHashSet<object> left, ImmutableHashSet<object> right)
        {
            return left.SetEquals(right);
        }

        public ImmutableHashSet<object> Transfer(ImmutableHashSet<object> state, FlowStep step)
        {
            return step switch
            {
                { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement { Initializer: null } declaration }
                    => state.Except(slots.Required(new LocalStoragePath(declaration.Local))),
                { Kind: FlowStepKind.Declare or FlowStepKind.Introduce or FlowStepKind.Bind, Variable: { } declared }
                    => state.Union(slots.Written(new LocalStoragePath(declared))),
                { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression { IsCoalescing: false } assignment }
                    => state.Union(Written(assignment.Target)),
                { Kind: FlowStepKind.Evaluate, Node: CompoundAssignmentExpression compound }
                    => state.Union(Written(compound.Target)),
                { Kind: FlowStepKind.Evaluate, Node: SwapExpression or ReplaceExpression }
                    => state.Union(Exchanges.Written(step.Node).SelectMany(Written)),
                { Kind: FlowStepKind.Evaluate, IsStorageReceiver: false, Node: Expression expression }
                    when LocalStoragePath.Of(expression) is { } read && slots.Tracks(read)
                    => state.Union(slots.Required(read)),
                { Kind: FlowStepKind.Evaluate } when Entered(step.Node) is { } reads
                    => state.Union(reads.SelectMany(slots.Required)),
                _ => state,
            };
        }

        private IReadOnlySet<LocalStoragePath>? Entered(object node)
        {
            return LocalFunctionReads.Entered(node) is { } function && functionReads.TryGetValue(function, out var reads)
                ? reads
                : null;
        }

        public FlowSolution<ImmutableHashSet<object>> Judge(FlowGraph graph, ImmutableHashSet<object> entry)
        {
            var solution = FlowSolution<ImmutableHashSet<object>>.Solve(graph, this, entry);
            solution.Replay((state, step) => Judge(graph, state, step));
            return solution;
        }

        private void Judge(FlowGraph graph, ImmutableHashSet<object> state, FlowStep step)
        {
            if(step.Kind != FlowStepKind.Evaluate || step.IsStorageReceiver)
            {
                return;
            }

            if(constructor is not null && step.Node is InvocationExpression or NewExpression)
            {
                JudgeLentFields(state, (Expression)step.Node);
                JudgeConstruction(state, (Expression)step.Node);
            }

            if(constructor is not null)
            {
                foreach(var exchanged in Exchanges.Written(step.Node).OfType<FieldReferenceExpression>())
                {
                    if(Storage(exchanged) is { } field && storage.Contains(field) && !state.Contains(field))
                    {
                        context.Report(ProgramAnalysisDiagnostics.FieldReadBeforeAssignment, exchanged.Node, [exchanged], new NameValue(field.Name), new NameValue(constructor.Name));
                    }
                }
            }

            var judged = step.Node is CompoundAssignmentExpression compound ? compound.Target : step.Node;

            switch(judged)
            {
                case Expression expression when LocalStoragePath.Of(expression) is { } path
                    && slots.Tracks(path) && !slots.Required(path).All(state.Contains):
                    context.Report(ProgramAnalysisDiagnostics.LocalReadBeforeAssignment, expression.Node, [expression], new NameValue(path.Name));
                    break;

                case MemberAccessExpression { Receiver: ThisExpression } access
                    when Storage(access.Member) is { } member && storage.Contains(member) && !state.Contains(member):
                    context.Report(
                        ProgramAnalysisDiagnostics.FieldReadBeforeAssignment, access.Node, [access],
                        new NameValue(NameOf(member)), new NameValue(constructor!.Name));
                    break;

                case LambdaExpression or AsyncBlockExpression when graph.Nested.TryGetValue(step.Node, out var nested):
                    _ = new DefiniteAssignment(context, slots, [], constructor: null, functionReads).Judge(nested, state);
                    break;

                case LocalFunctionStatement function when graph.Nested.TryGetValue(step.Node, out var nested):
                    var entry = state.Union(slots.All).Except(PatternLocals(function.Body)
                        .SelectMany(variable => slots.Required(new LocalStoragePath(variable))));
                    _ = new DefiniteAssignment(context, slots, [], constructor: null, functionReads).Judge(nested, entry);
                    break;

                case InvocationExpression or FunctionReferenceExpression
                    when LocalFunctionReads.Entered(step.Node) is { } function && functionReads.TryGetValue(function, out var reads):
                    foreach(var read in reads.Where(read => slots.Tracks(read) && !slots.Required(read).All(state.Contains))
                        .GroupBy(read => read.Local).Select(group => group.First()))
                    {
                        context.Report(
                            ProgramAnalysisDiagnostics.LocalFunctionReadsUnassigned, ((Expression)step.Node).Node,
                            [(Expression)step.Node], new NameValue(function.Name), new NameValue(read.Name));
                    }

                    break;
            }
        }

        /// <summary>
        /// A slot borrow hands the callee the field's current value to read (ownership-v3 Requirement 7.3), so a bare field
        /// lent that way is read-checked as <c>this.f</c> is, and a local function's lends are judged at each call of it.
        /// </summary>
        private void JudgeLentFields(ImmutableHashSet<object> state, Expression call)
        {
            foreach(var site in SlotBorrowArguments.Of(call, context.Model.Clones))
            {
                if(SlotBorrowArguments.Location(site.Argument) is FieldReferenceExpression { Field: var field } lent && storage.Contains(field) && !state.Contains(field))
                {
                    context.Report(ProgramAnalysisDiagnostics.FieldReadBeforeAssignment, lent.Node, [lent], new NameValue(field.Name), new NameValue(constructor!.Name));
                }
            }

            if(LocalFunctionReads.Entered(call) is not { Body: { } body } function)
            {
                return;
            }

            var lends = BodyWalker.DescendantsAndSelf(body).SelectMany(node => SlotBorrowArguments.Of(node, context.Model.Clones))
                .Select(site => Storage(SlotBorrowArguments.Location(site.Argument))).OfType<Field>().Distinct();

            foreach(var field in lends.Where(field => storage.Contains(field) && !state.Contains(field)))
            {
                context.Report(ProgramAnalysisDiagnostics.LocalFunctionReadsUnassigned, call.Node, [call], new NameValue(function.Name), new NameValue(field.Name));
                return;
            }
        }

        /// <summary>
        /// A store ends the value its location held (ownership-v3 Requirement 19.1), and an unassigned struct field holds only
        /// its type's default, so before the constructor's own first store no code that may store into it runs: a member of
        /// <c>this</c> whose field uses write it, or any code <c>this</c> is handed to.
        /// </summary>
        private void JudgeConstruction(ImmutableHashSet<object> state, Expression call)
        {
            var pending = storage.OfType<Field>().Where(field => !state.Contains(field) && ThisTiers.IsValue(field.Type) && EndedValues.EndsOnAssignment(field.Type)).ToList();
            if(pending.Count == 0)
            {
                return;
            }

            if(call is InvocationExpression { Method: { Modifiers.IsStatic: false, Body: not null } callee } invocation && ThisTiers.ReceiverOf(invocation) is null or ThisExpression)
            {
                var uses = (tiers ??= new ThisTiers()).FieldUses(callee);
                foreach(var field in pending.Where(field => uses.TryGetValue(field, out var use) && use.HasFlag(FieldUse.Writes)))
                {
                    context.Report(ProgramAnalysisDiagnostics.FieldReadBeforeAssignment, call.Node, [call], new NameValue(field.Name), new NameValue(constructor!.Name));
                }
            }

            var arguments = call switch
            {
                InvocationExpression called => called.Arguments,
                NewExpression creation => creation.Arguments,
                _ => [],
            };

            foreach(var handed in arguments.Where(argument => OwnershipAnalyzer.Unwrapped(argument) is ThisExpression))
            {
                context.Report(ProgramAnalysisDiagnostics.FieldReadBeforeAssignment, handed.Node, [handed], new NameValue(pending[0].Name), new NameValue(constructor!.Name));
            }
        }

        private static Field? Storage(Expression location)
        {
            return location switch
            {
                FieldReferenceExpression { Field: var field } => field,
                MemberAccessExpression { Receiver: ThisExpression, Member: FieldResult { Field: var field } } => field,
                _ => null,
            };
        }

        private IEnumerable<object> Written(Expression target)
        {
            if(target is SpreadExpression spread)
            {
                return Written(spread.Operand);
            }

            if(LocalStoragePath.Of(target) is { } path)
            {
                return slots.Written(path);
            }

            if(OwnershipAnalyzer.Unwrapped(target) is ThisExpression)
            {
                return storage;
            }

            var member = target switch
            {
                FieldReferenceExpression field => field.Field,
                PropertyReferenceExpression property => property.Property,
                MemberAccessExpression { Receiver: ThisExpression } access => Storage(access.Member),
                _ => null,
            };

            return member is null ? [] : [member];
        }

        private static object? Storage(LookupResult? member)
        {
            return member switch
            {
                FieldResult field => field.Field,
                PropertyResult property => property.Property,
                _ => null,
            };
        }
    }
}