using System.Collections.Immutable;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

internal enum ReceiverKind
{
    None,
    Self,
    Explicit,
    Callable,
    Fresh,
    Enumerator,
    Projection,
}

internal readonly record struct RunReceiver(ReceiverKind Kind, object? Source = null);

internal enum RunKind
{
    Call,
    Indirect,
    Caught,
    Construct,
    Delegate,
    Get,
    Set,
    Operator,
    Conversion,
    Clone,
    Callback,
    Advance,
    Current,
    Dispose,
    Drop,
    Deferred,
    Wait,
}

internal sealed record MemberRun(object Site, RunKind Kind, object? Member, RunReceiver Receiver, ImmutableArray<BoundInput> Inputs)
{
    public ImmutableArray<InputAction> Order { get; init; } = [];

    public Method? Implementation { get; init; }

    public IReadOnlyList<IMistType> Context { get; init; } = [];

    public IReadOnlyList<IMistType> TypeArguments { get; init; } = [];

    public TypeSubstitution Closing { get; init; } = TypeSubstitution.Empty;

    public bool Conditional { get; init; }

    public IEnumerable<BoundInput> For(Parameter formal)
    {
        var declaration = (Member as Method)?.SourceDeclaration;
        return Inputs.Where(input => ReferenceEquals(input.Formal, formal)
            || (input.Ordinal >= 0 && ReferenceEquals(declaration?.ParametersList.ElementAtOrDefault(input.Ordinal), formal)));
    }
}

internal sealed record StepContent(ImmutableArray<MemberRun> Runs)
{
    public ImmutableArray<OperandAction> Operands { get; init; } = [];

    public ImmutableArray<ConstructionAction> Construction { get; init; } = [];

    public ImmutableArray<RoundAction> Round { get; init; } = [];

    public BranchEdges? Branch { get; init; }

    public FlowActivation? Activation { get; init; }

    public GuardedValue? Choice { get; init; }

    public object? ProjectionPath { get; init; }

    public FlowPlace? Place { get; init; }

    public ImmutableArray<FlowWrite> Writes { get; init; } = [];

    public ImmutableArray<WriteAction> Order { get; init; } = [];

    public PatternReads? Pattern { get; init; }

    public Expression? Source { get; init; }

    public IMistType? ContextKey { get; init; }
}

internal sealed partial class FlowContent
{
    private readonly Dictionary<object, Dictionary<(FlowStepKind, LocalVariable?), StepContent>> answers = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, FlowStep> sites = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, object> owners = new(ReferenceEqualityComparer.Instance);
    private readonly TypeSubstitution closing;
    private readonly CloneDerivation clones;

    public FlowContent(TypeSubstitution closing)
    {
        this.closing = closing;
        clones = FlowGraphs.Shared.Clones;
    }

    public FlowContent(FlowGraph graph, TypeSubstitution? closing = null) : this(closing ?? TypeSubstitution.Empty)
    {
        Index(graph);
    }

    private void Index(FlowGraph graph)
    {
        IndexControl(graph);
        foreach(var step in graph.Blocks.SelectMany(block => block.Steps))
        {
            IndexTake(step);
            if(step.Kind is FlowStepKind.Run or FlowStepKind.Evaluate or FlowStepKind.Declare)
            {
                if(step.Kind == FlowStepKind.Run || !sites.ContainsKey(step.Node))
                {
                    sites[step.Node] = step;
                }
            }

            switch(step)
            {
                case { Kind: FlowStepKind.Bind, Node: Pattern pattern }:
                    bindings[pattern] = step;
                    break;
                case { Kind: FlowStepKind.Run, Node: IsPatternExpression test }:
                    Project(test.Pattern, test.Scrutinee);
                    break;
                case { Kind: FlowStepKind.Evaluate, Node: SwitchExpression selection }:
                    foreach(var arm in selection.Arms)
                    {
                        Project(arm.Pattern, selection.Scrutinee);
                    }

                    break;
                case { Kind: FlowStepKind.Run, Node: NewExpression creation }:
                    foreach(var entry in creation.Initializer)
                    {
                        owners[entry] = creation;
                    }

                    break;
            }
        }

        foreach(var (owner, nested) in graph.Nested)
        {
            nestedBodies[owner] = nested;
            Index(nested);
        }
    }

    public StepContent Of(object node)
    {
        if(sites.TryGetValue(node, out var step))
        {
            return step.Content(this);
        }

        if(node is IfStatement or ForStatement or WhileStatement)
        {
            return At(new FlowStep(FlowStepKind.End, node));
        }

        if(node is LocalDeclarationStatement declaration)
        {
            return new FlowStep(FlowStepKind.Declare, declaration, declaration.Local).Content(this);
        }

        var kind = node is NewExpression { Initializer.Count: > 0 } or IsPatternExpression or SwitchArm or Pattern
            or PropertySubpattern or ListPatternElement or Constructor or ForEachStatement or WithBlockStatement
            ? FlowStepKind.Run : FlowStepKind.Evaluate;
        return new FlowStep(kind, node).Content(this);
    }

    public StepContent At(FlowStep step)
    {
        if(!answers.TryGetValue(step.Node, out var content))
        {
            content = [];
            answers.Add(step.Node, content);
        }

        var key = (step.Kind, step.Variable);
        if(!content.TryGetValue(key, out var answer))
        {
            answer = Describe(step);
            content.Add(key, answer);
        }

        return answer;
    }

    private IMistType Close(IMistType type)
    {
        return closing.Apply(type, interner: null);
    }

    private StepContent Describe(FlowStep step)
    {
        var node = step.Node;
        if(node is ListPattern list && step.Kind == FlowStepKind.Run && !subjects.ContainsKey(list))
        {
            Project(list, list);
        }

        var runs = step.Kind switch
        {
            FlowStepKind.Run => Run(node),
            FlowStepKind.Evaluate => Evaluate(node),
            FlowStepKind.Introduce when node is TupleDeconstructionStatement tuple =>
                tuple.Targets.Index().Where(pair => pair.Item == step.Variable)
                    .SelectMany(pair => Conversion(tuple.ElementConversions[pair.Index])),
            FlowStepKind.Introduce when node is ForEachStatement loop => Current(loop),
            FlowStepKind.End when node is ForEachStatement loop => Disposal(loop),
            _ => [],
        };
        var result = WithStorage(step, new StepContent([.. runs.Select(run => run with
        {
            Inputs = [.. run.Inputs.Select(Located)],
            Order = [.. Schedule(run)],
        })]));
        if(step is { Kind: FlowStepKind.Evaluate, Node: DefaultExpression } or { Kind: FlowStepKind.Run, Node: Constructor }
            || (node is NewExpression && result.Runs is [{ Kind: RunKind.Construct }]))
        {
            result = result with { Construction = [.. Constructing(node)] };
        }

        if(step.Kind == FlowStepKind.Evaluate && node is FunctionReferenceExpression or LambdaExpression or LocalFunctionStatement or AsyncExpression or AsyncBlockExpression)
        {
            result = result with { Activation = Activation(node, result) };
        }

        if(step is { Kind: FlowStepKind.Evaluate, Node: Expression expression })
        {
            result = result with { Operands = [.. Operands(expression, result)], Choice = Choice(expression) };
        }

        return step.Kind switch
        {
            FlowStepKind.End when node is IfStatement branch => result with { Branch = new(branch.Condition, branch.ThenBranch, branch.ElseBranch) },
            FlowStepKind.End when node is WhileStatement or ForStatement => result with { Round = Round((Statement)node, result) },
            FlowStepKind.Run when node is ForEachStatement each => result with { Round = Round(each, result) },
            FlowStepKind.Run when node is WithBlockStatement scope => result with { Source = scope.Value, ContextKey = Close(scope.KeyType) },
            FlowStepKind.Run when node is IsPatternExpression or SwitchArm or Pattern or PropertySubpattern or ListPatternElement
                => result with { Pattern = Reads(node) },
            FlowStepKind.Evaluate when node is SwitchExpression => result with { Pattern = Reads(node) },
            FlowStepKind.Evaluate when node is SpreadSourceReadExpression read => result with { Source = read.Source },
            FlowStepKind.Evaluate when node is SpreadSourceExpression source => result with { Source = source.Operand },
            FlowStepKind.Evaluate when node is SpreadExpression spread => result with { Source = spread.Operand },
            _ => result,
        };
    }

    private IEnumerable<MemberRun> Run(object node)
    {
        return node switch
        {
            NewExpression creation => [Construction(creation)],
            Constructor chain when PurityJudge.ChainedOf(chain) is { } target => [new MemberRun(chain, RunKind.Delegate, target, new(ReceiverKind.Self),
                    Bind(chain.ChainedConstructor?.ParametersList ?? [], chain.ChainArgumentsList, chain.ChainParameterTypes, chain.ChainWrittenRef))
                {
                    Context = ContextBinding.TypesOf(target as Method, Close),
                }],
            CompoundAssignmentExpression compound => Access(compound.Target),
            ForEachStatement loop => Enumeration(loop),
            PropertySubpattern sub when PatternCalls.GetterOf(sub) is { } property => [Getter(sub, property, Projection(sub))],
            ListPattern list when PatternCalls.CountOf(list) is { } count => [Getter(list, count, Projection(list))],
            ListPatternElement element when owners.GetValueOrDefault(element) is ListPattern parent => Element(parent, element),
            _ => [],
        };
    }

    private IEnumerable<MemberRun> Evaluate(object node)
    {
        return node switch
        {
            InvocationExpression call => Invocation(call),
            NewExpression { Initializer.Count: 0 } creation => [Construction(creation)],
            FunctionReferenceExpression reference => [new MemberRun(reference, RunKind.Deferred, reference.Method,
                    Receiver(reference.Method, reference.Receiver), Generated(reference, reference.Method.ParametersList, InputRole.Forwarded, reference.ClosedParameterTypes))
                {
                    TypeArguments = reference.TypeArguments,
                    Closing = TypeSubstitution.ForPath(reference.Receiver is { } source ? Close(source.Type) as ConstructedType : null, reference.ReceiverPath, interner)
                        .Extend(reference.Method.BlockClosing).Extend(TypeSubstitution.ForMethod(reference.Method, reference.TypeArguments))
                        .CloseArguments(closing, interner),
                    Context = [.. reference.ContextTypes.Select(Close)],
                }],
            ObjectInitializerAssignment entry when !entry.IsTargetFailed => Initializer(entry),
            DefaultExpression fallback => Default(fallback),
            BinaryExpression { Operator: { Modifiers.IsIntrinsic: false } op } binary => [Operator(binary, op, [binary.Left, binary.Right], binary.ParameterTypes, binary.OperatorClosing)],
            UnaryExpression { Operator: { Modifiers.IsIntrinsic: false } op } unary => [Operator(unary, op, [unary.Operand], unary.ParameterTypes, unary.OperatorClosing)],
            CastExpression { Operator: { Modifiers.IsIntrinsic: false } op } cast => [Operator(cast, op, [cast.Operand], cast.ParameterType is { } slot ? [slot] : null, cast.OperatorClosing)
                    with { Conditional = cast.IsConditional }],
            ImplicitConversionExpression conversion => Conversion(conversion),
            AssignmentExpression assignment => Access(assignment.Target, assignment.Value, assignment.IsCoalescing),
            CompoundAssignmentExpression compound => Compound(compound),
            ReplaceExpression replace => ExchangeAccess(replace.Slot).Concat(ExchangeAccess(replace.Slot, replace.Value)),
            SwapExpression swap => ExchangeAccess(swap.Left).Concat(ExchangeAccess(swap.Right))
                    .Concat(ExchangeAccess(swap.Left, swap.Right)).Concat(ExchangeAccess(swap.Right, swap.Left)),
            CloneExpression clone => Copies(clone),
            BinaryExpression or InterpolatedStringExpression or InterpolatedStringHole => Callbacks(node),
            MemberAccessExpression or PropertyReferenceExpression or ExtensionPropertyAccessExpression or IndexExpression => Access((Expression)node),
            _ => [],
        };
    }

    private IEnumerable<MemberRun> Invocation(InvocationExpression call)
    {
        if(TaskResult.Dropped(call) is { } task)
        {
            yield return new MemberRun(call, RunKind.Wait, null, new(ReceiverKind.Explicit, task), []);
            yield break;
        }

        var access = call.Receiver as MemberAccessExpression;
        var types = access?.TypeArguments ?? (call.Receiver as MethodReferenceExpression)?.TypeArguments ?? [];
        if(call.CatchAdapter is not null && call.Arguments is [var operation, ..] && Close(operation.Type) is FunctionType caught)
        {
            yield return new MemberRun(call, RunKind.Caught, null, new(ReceiverKind.Callable, operation),
                Bind([], [.. call.Arguments.Skip(1)], caught.ParameterTypes))
            { TypeArguments = types };
            yield break;
        }

        var method = call.Method;
        var receiver = method is null ? new RunReceiver(ReceiverKind.Callable, call.Receiver) : Receiver(method, access?.Receiver);
        var signature = method is null ? Close(call.Receiver.Type) as FunctionType : null;
        var parameters = call.Parameters ?? [];
        var targets = signature?.ParameterTypes ?? call.ParameterTypes;
        var owner = access is null ? null : Close(access.Receiver.Type);
        var substitution = TypeSubstitution.ForPath(owner as ConstructedType, call.ReceiverPath, interner: null);
        if(method is not null)
        {
            substitution = substitution.Extend(method.BlockClosing).Extend(TypeSubstitution.ForMethod(method, types));
        }

        yield return new MemberRun(call, method is null ? RunKind.Indirect : RunKind.Call, method, receiver,
            Bind(parameters, call.Arguments, targets, call.WrittenRef, call.EmptySpreads))
        {
            Context = [.. call.ContextTypes.Select(Close)],
            Closing = substitution.CloseArguments(closing, interner),
            Implementation = method is { DeclaringType: AbstractType } && owner is not null && PurityJudge.DefinitionOf(owner) is ConcreteType concrete
                ? SlotFillers.Answers(concrete, SlotFillers.IsDispatched).FirstOrDefault(pair => pair.Slot == (method.SourceDeclaration ?? method)).Filler
                    ?? (method.Body is null ? null : method)
                : method,
            Conditional = access?.IsConditional == true,
            TypeArguments = types,
        };

        foreach(var callback in ElementComparisons.Of(call, out _) ?? [])
        {
            yield return Callback(call, callback, receiver.Source ?? call);
        }
    }

    private IEnumerable<MemberRun> Default(DefaultExpression fallback)
    {
        var type = Close(fallback.Type);
        if(PurityJudge.DefinitionOf(type) is ConcreteType { DefaultBlock: { } block })
        {
            yield return new MemberRun(fallback, RunKind.Construct, block, new(ReceiverKind.Fresh, fallback), [])
            {
                Closing = TypeSubstitution.ForReceiver(type as ConstructedType),
            };
        }
        else if(type is TypeParameter && PurityJudge.DefaultsTypeParameter(fallback))
        {
            yield return new MemberRun(fallback, RunKind.Construct, type, new(ReceiverKind.Fresh, fallback), []);
        }
    }

    private MemberRun Construction(NewExpression creation)
    {
        var type = Close(creation.Type);
        var substitution = TypeSubstitution.ForReceiver(type as ConstructedType);
        var selected = PurityJudge.ConstructorOf(creation);
        if(PurityJudge.DefinitionOf(creation.Type) is TypeParameter
            && PurityJudge.DefinitionOf(type) is ConcreteType concrete
            && (creation.ParameterTypes is not null || creation.Arguments.Count == 0))
        {
            selected = ConstructorConstraintSelection.Find(concrete, substitution, [.. (creation.ParameterTypes ?? []).Select(Close)], interner)
                ?? (creation.Arguments.Count == 0 ? concrete : selected);
        }

        var constructor = selected as Constructor;
        return new MemberRun(creation, RunKind.Construct, selected, new(ReceiverKind.Fresh, creation),
            Bind(constructor?.ParametersList ?? [], creation.Arguments, creation.ParameterTypes, creation.WrittenRef, creation.EmptySpreads))
        {
            Context = [.. creation.ContextTypes.Select(Close)],
            Closing = substitution,
        };
    }

    private static RunReceiver Receiver(Method method, Expression? receiver)
    {
        if(method.Modifiers.IsStatic && method.ReceiverBlock is null)
        {
            return default;
        }

        return receiver is null ? new(ReceiverKind.Self) : new(ReceiverKind.Explicit, receiver);
    }

    private MemberRun Operator(object site, Method method, IReadOnlyList<Expression> inputs, IReadOnlyList<IMistType>? targets, TypeSubstitution substitution)
    {
        return new MemberRun(site, method is CastOperator ? RunKind.Conversion : RunKind.Operator, method, default,
            Bind(method.ParametersList, inputs, targets))
        { Closing = substitution };
    }

    private IEnumerable<MemberRun> Conversion(ImplicitConversionExpression? conversion)
    {
        return conversion is { Operator: { Modifiers.IsIntrinsic: false } op }
            ? [Operator(conversion, op, [conversion.Operand], conversion.ParameterType is { } slot ? [slot] : null, conversion.OperatorClosing)]
            : [];
    }

    private IEnumerable<MemberRun> Compound(CompoundAssignmentExpression compound)
    {
        if(compound.Operator is { Modifiers.IsIntrinsic: false } op)
        {
            yield return Operator(compound, op, op.ParametersList.Count == 1 ? [compound.TargetRead] : [compound.TargetRead, compound.Value],
                compound.ParameterTypes, compound.OperatorClosing);
        }

        foreach(var run in Callbacks(compound).Concat(Access(compound.Target, compound, true)))
        {
            yield return run;
        }
    }
}