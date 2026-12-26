using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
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
/// become assigned only on success. A constructor tracks storage no default is known for,
/// including fields read through explicit <c>this</c>, exchanged or lent as a slot.
/// </summary>
internal sealed class DefiniteAssignmentAnalyzer : IProgramAnalyzer
{
    public string Id => "flow-framework";

    public void Analyze(AnalysisContext context)
    {
        foreach(var root in context.Bodies)
        {
            var constructor = root.Member as Constructor;
            var unassigned = constructor is { ChainKind: not ConstructorChainKind.This, DeclaringType: ConcreteType owner }
                && ReferenceEquals(root.Root, constructor.Body)
                ? Unassigned(owner, constructor.Modifiers.IsStatic)
                : [];
            var storage = unassigned.ConvertAll(slot => slot.Member);
            var elements = new StorageElements(unassigned);

            var graph = context.GraphOf(root);
            var functionReads = LocalFunctionReads.Of(graph);
            var captured = functionReads.Values.SelectMany(reads => reads).Select(read => read.Local).ToHashSet<LocalVariable>(ReferenceEqualityComparer.Instance);

            var tracked = BodyWalker.DescendantsAndSelf(root.Root)
                .OfType<LocalDeclarationStatement>()
                .Where(declaration => declaration.Initializer is null)
                .Select(declaration => declaration.Local)
                .Concat(PatternLocals(root.Root))
                .Concat(captured.Count == 0 ? [] : InitializedLocals(root.Root).Where(captured.Contains))
                .Distinct<LocalVariable>(ReferenceEqualityComparer.Instance);

            var slots = new LocalAssignmentSlots(tracked, root.Root);
            var flow = new DefiniteAssignment(context, slots, storage, elements, constructor, functionReads);
            var solution = flow.Judge(graph, DefiniteAssignment.Nothing);

            if(constructor is null || !solution.ReachesExit)
            {
                continue;
            }

            foreach(var (member, type) in unassigned.Where(slot => !solution.AtExit.Contains(slot.Member)))
            {
                context.Report(
                    ProgramAnalysisDiagnostics.FieldNotDefinitelyAssigned, constructor.DeclarationNode!, [],
                    new NameValue(NameOf(member)), new NameValue(constructor.Name), DiagnosticSnapshot.Type(type));
            }

            flow.ReportEarlyReads(solution.AtExit);
        }
    }

    private static IEnumerable<LocalVariable> PatternLocals(object body)
    {
        return BodyWalker.DescendantsAndSelf(body).OfType<Pattern>()
            .Select(pattern => pattern.Binding).OfType<LocalVariable>();
    }

    private static IEnumerable<LocalVariable> InitializedLocals(object body)
    {
        return BodyWalker.DescendantsAndSelf(body).SelectMany(node => node switch
        {
            LocalDeclarationStatement { Initializer: not null } declaration => [declaration.Local],
            TupleDeconstructionStatement deconstruction => deconstruction.Targets,
            _ => (IEnumerable<LocalVariable>)[],
        });
    }

    private static List<(object Member, IMistType Type)> Unassigned(ConcreteType owner, bool isStatic)
    {
        if(isStatic)
        {
            return StorageDefaults.StaticWithoutRefinementValue(owner).Select(slot => (slot.Member, slot.Type)).ToList();
        }

        return InstanceStorage.Of(owner)
            .Where(slot => !StorageDefaults.HasConstructorDefault(slot))
            .Select(slot => (slot.Member, slot.Type))
            .Concat(StorageDefaults.InheritedWithoutDefault(owner))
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

    private sealed class DefiniteAssignment(
        AnalysisContext context,
        LocalAssignmentSlots slots,
        IReadOnlyList<object> storage,
        StorageElements elements,
        Constructor? constructor,
        IReadOnlyDictionary<Method, IReadOnlySet<LocalStoragePath>> functionReads) : IFlowLattice<ImmutableHashSet<object>>
    {
        public static readonly ImmutableHashSet<object> Nothing = ImmutableHashSet.Create<object>(ReferenceEqualityComparer.Instance);

        private EarlyReads? early;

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
            if(early is null)
            {
                return Assigned(state, step);
            }

            var reached = early.Reached(state, step);
            var assigned = Assigned(reached, step);
            return ReferenceEquals(assigned, reached) ? reached : early.Stored(assigned);
        }

        private ImmutableHashSet<object> Assigned(ImmutableHashSet<object> state, FlowStep step)
        {
            return step switch
            {
                { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement { Initializer: null } declaration }
                    => state.Except(slots.Required(new LocalStoragePath(declaration.Local))),
                { Kind: FlowStepKind.Declare or FlowStepKind.Introduce or FlowStepKind.Bind, Variable: { } declared }
                    => state.Union(slots.Written(new LocalStoragePath(declared))),
                { Kind: FlowStepKind.Run, Node: AssignmentExpression { IsCoalescing: true, Target: TupleLiteralExpression tuple } }
                    => elements.Completed(state.Union(Written(tuple))),
                { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression { IsCoalescing: false } assignment }
                    => elements.Completed(state.Union(Written(assignment.Target))),
                { Kind: FlowStepKind.Evaluate, Node: CompoundAssignmentExpression compound }
                    => elements.Completed(state.Union(Written(compound.Target))),
                { Kind: FlowStepKind.Evaluate, Node: SwapExpression or ReplaceExpression }
                    => elements.Completed(state.Union(Exchanges.Written(step.Node).SelectMany(Written))),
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
            if(constructor is not null && elements.Nested.Any())
            {
                early = new EarlyReads(context, elements, constructor, graph, access => (StoragePart(access, out var member), member));
                entry = entry.Union(early.Excused);
            }

            var solution = FlowSolution<ImmutableHashSet<object>>.Solve(graph, this, entry);
            solution.Replay((state, step) => Judge(graph, state, step));
            return solution;
        }

        public void ReportEarlyReads(ImmutableHashSet<object> atExit)
        {
            foreach(var (site, member) in early?.Refused(atExit) ?? [])
            {
                if(context.HasReported(site.Node))
                {
                    continue;
                }

                if(LocalFunctionReads.Entered(site) is { } function)
                {
                    context.Report(ProgramAnalysisDiagnostics.LocalFunctionReadsUnassigned, site.Node, [site], new NameValue(function.Name), new NameValue(NameOf(member)));
                }
                else
                {
                    context.Report(ProgramAnalysisDiagnostics.FieldReadBeforeAssignment, site.Node, [site], new NameValue(NameOf(member)), new NameValue(constructor!.Name));
                }
            }
        }

        private void Judge(FlowGraph graph, ImmutableHashSet<object> state, FlowStep step)
        {
            if(step.IsStorageReceiver)
            {
                return;
            }

            if(constructor is not null && step is
            { Kind: FlowStepKind.Run, Node: NewExpression } or
            { Kind: FlowStepKind.Evaluate, Node: InvocationExpression or NewExpression { Initializer.Count: 0 } })
            {
                JudgeLentFields(state, (Expression)step.Node);
            }

            if(storage.Count > 0 && step is { Kind: FlowStepKind.Run, Node: CompoundAssignmentExpression operation })
            {
                JudgeTupleRead(state, operation.Target);
            }

            if(step.Kind != FlowStepKind.Evaluate)
            {
                return;
            }

            foreach(var exchanged in Exchanges.Written(step.Node))
            {
                JudgeExchanged(state, exchanged);
            }

            if(storage.Count > 0 && step.Node is Expression readAccess)
            {
                JudgeTupleRead(state, readAccess);
            }

            var judged = step.Node is CompoundAssignmentExpression compound ? compound.Target : step.Node;

            switch(judged)
            {
                case Expression expression when LocalStoragePath.Of(expression) is { } path
                    && slots.Tracks(path) && !slots.Required(path).All(state.Contains):
                    context.Report(ProgramAnalysisDiagnostics.LocalReadBeforeAssignment, expression.Node, [expression], new NameValue(path.Name));
                    break;

                case Expression access when storage.Count > 0
                    && (constructor?.Modifiers.IsStatic == true || access is MemberAccessExpression { Receiver: ThisExpression })
                    && DirectStorage(access) is { } member && storage.Contains(member) && !state.Contains(member):
                    context.Report(
                        ProgramAnalysisDiagnostics.FieldReadBeforeAssignment, access.Node, [access],
                        new NameValue(NameOf(member)), new NameValue(constructor!.Name));
                    break;

                case LambdaExpression or AsyncBlockExpression when graph.Nested.TryGetValue(step.Node, out var nested):
                    _ = new DefiniteAssignment(context, slots, [], new StorageElements([]), constructor: null, functionReads).Judge(nested, state);
                    break;

                case LocalFunctionStatement function when graph.Nested.TryGetValue(step.Node, out var nested):
                    var entry = state.Union(slots.All).Except(PatternLocals(function.Body).Concat(InitializedLocals(function.Body))
                        .SelectMany(variable => slots.Required(new LocalStoragePath(variable))));
                    _ = new DefiniteAssignment(context, slots, [], new StorageElements([]), constructor: null, functionReads).Judge(nested, entry);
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

        private void JudgeLentFields(ImmutableHashSet<object> state, Expression call)
        {
            foreach(var site in SlotBorrowArguments.Of(call))
            {
                if(SlotBorrowArguments.Location(site.Argument) is FieldReferenceExpression { Field: var field } lent
                    && storage.Contains(field) && !state.Contains(field))
                {
                    context.Report(
                        ProgramAnalysisDiagnostics.FieldReadBeforeAssignment, lent.Node, [lent],
                        new NameValue(field.Name), new NameValue(constructor!.Name));
                }
            }

            if(LocalFunctionReads.Entered(call) is not { Body: { } body } function)
            {
                return;
            }

            var unassigned = BodyWalker.DescendantsAndSelf(body).SelectMany(SlotBorrowArguments.Of)
                .Select(site => Storage(SlotBorrowArguments.Location(site.Argument))).OfType<Field>()
                .FirstOrDefault(field => storage.Contains(field) && !state.Contains(field));
            if(unassigned is not null)
            {
                context.Report(ProgramAnalysisDiagnostics.LocalFunctionReadsUnassigned, call.Node, [call], new NameValue(function.Name), new NameValue(unassigned.Name));
            }
        }

        private void JudgeTupleRead(ImmutableHashSet<object> state, Expression access)
        {
            var whole = constructor?.Modifiers.IsStatic != true && access is FieldReferenceExpression or PropertyReferenceExpression
                && access.Type is ITupleType tuple && tuple.ElementTypes.Any(type => type is ITupleType);
            if((whole || FlowGraphBuilder.IsNestedTupleElement(access)) && StoragePart(access, out var member) is { } part
                && member is not null && storage.Contains(member) && !elements.Whole(part).All(state.Contains))
            {
                context.Report(ProgramAnalysisDiagnostics.FieldReadBeforeAssignment, access.Node, [access],
                    new NameValue(NameOf(member)), new NameValue(constructor!.Name));
            }
        }

        private void JudgeExchanged(ImmutableHashSet<object> state, Expression exchanged)
        {
            if(LocalStoragePath.Of(exchanged) is { } path && slots.Tracks(path) && !slots.Required(path).All(state.Contains))
            {
                context.Report(ProgramAnalysisDiagnostics.LocalReadBeforeAssignment, exchanged.Node, [exchanged], new NameValue(path.Name));
            }
            else if(Storage(exchanged) is { } field && storage.Contains(field) && !state.Contains(field))
            {
                context.Report(ProgramAnalysisDiagnostics.FieldReadBeforeAssignment, exchanged.Node, [exchanged], new NameValue(field.Name), new NameValue(constructor!.Name));
            }
            else if(storage.Count > 0)
            {
                JudgeTupleRead(state, exchanged);
            }
        }

        private Field? Storage(Expression location)
        {
            return DirectStorage(location) as Field;
        }

        private IEnumerable<object> Written(Expression target)
        {
            if(target is TupleLiteralExpression tuple && context.HasFailure(tuple))
            {
                return Named(tuple);
            }

            if(target is SpreadExpression spread)
            {
                return Written(spread.Operand);
            }

            if(LocalStoragePath.Of(target) is { } path)
            {
                return slots.Written(path);
            }

            if(Operands.Unwrapped(target) is ThisExpression)
            {
                return storage.SelectMany(elements.Stored);
            }

            return StoragePart(target, out _) is { } part ? elements.Stored(part) : [];
        }

        private IEnumerable<object> Named(Expression target)
        {
            return target is TupleLiteralExpression tuple ? tuple.Elements.SelectMany(Named)
                : StorageLocations.NotAssignable(Operands.Unwrapped(target)) is null ? Written(target) : [];
        }

        private object? StoragePart(Expression target, out object? member)
        {
            member = DirectStorage(target);
            if(member is not null)
            {
                return member switch
                {
                    Field { StorageSource: { } pack, StorageElementIndex: int position } => elements.Part(pack, position),
                    Property { StorageSource: { } pack, StorageElementIndex: int position } => elements.Part(pack, position),
                    _ => member,
                };
            }

            return target is MemberAccessExpression { Member: FieldResult { Field: var element }, Receiver: { Type: ITupleType tuple } receiver }
                && StoragePart(receiver, out member) is { } holder && IndexOf(tuple, element) is { } index
                    ? elements.Part(holder, index)
                    : null;
        }

        private static int? IndexOf(ITupleType tuple, Field element)
        {
            return tuple is NamedTupleType { Underlying: TupleType underlying } named
                ? underlying.DeclaredIndex(element, named.ElementNames)
                : (tuple as TupleType)?.DeclaredIndex(element, aliases: null);
        }

        private object? DirectStorage(Expression target)
        {
            return target switch
            {
                FieldReferenceExpression field => field.Field,
                PropertyReferenceExpression property => property.Property,
                MemberAccessExpression { Receiver: ThisExpression } access => Storage(access.Member),
                MemberAccessExpression { Receiver: TypeReferenceExpression reference } access
                    when constructor is { Modifiers.IsStatic: true, DeclaringType: MemberType owner }
                        && NamesCurrentClosing(Ancestry.Unwrap(reference.ReferencedType), owner) => Storage(access.Member),
                _ => null,
            };
        }

        private static bool NamesCurrentClosing(IMistType written, MemberType owner)
        {
            if(written is not ConstructedType closing)
            {
                return ReferenceEquals(written, owner);
            }

            return ReferenceEquals(closing.Definition, owner) && closing.TypeArguments.SequenceEqual(owner.TypeParametersList)
                && (closing.Enclosing is null
                    || (owner.DeclaringType is MemberType enclosing && NamesCurrentClosing(closing.Enclosing, enclosing)));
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