using System.Collections.Immutable;
using Mist.ProgramModel;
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
        return Inputs.Where(input => ReferenceEquals(input.Formal, formal));
    }
}

internal sealed record StepContent(ImmutableArray<MemberRun> Runs)
{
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

    public FlowContent(TypeSubstitution closing)
    {
        this.closing = closing;
    }

    public FlowContent(FlowGraph graph, TypeSubstitution? closing = null) : this(closing ?? TypeSubstitution.Empty)
    {
        Index(graph);
    }

    private void Index(FlowGraph graph)
    {
        foreach(var step in graph.Blocks.SelectMany(block => block.Steps))
        {
            if(step.Kind is FlowStepKind.Run or FlowStepKind.Evaluate)
            {
                _ = sites.TryAdd(step.Node, step);
            }

            switch(step)
            {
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

        foreach(var nested in graph.Nested.Values)
        {
            Index(nested);
        }
    }

    public StepContent Of(object node)
    {
        if(sites.TryGetValue(node, out var step))
        {
            return step.Content(this);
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
        var result = new StepContent([.. runs.Select(run => run with { Order = [.. Schedule(run)] })]);
        return step.Kind switch
        {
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
        switch(node)
        {
            case NewExpression creation:
                return [Construction(creation)];
            case Constructor chain when PurityJudge.ChainedOf(chain) is { } target:
                return [new MemberRun(chain, RunKind.Delegate, target, new(ReceiverKind.Self),
                    Bind(chain.ChainedConstructor?.ParametersList ?? [], chain.ChainArgumentsList, chain.ChainParameterTypes, chain.ChainWrittenRef))];
            case CompoundAssignmentExpression compound:
                return Access(compound.Target);
            case ForEachStatement loop:
                return Enumeration(loop);
            case PropertySubpattern sub when PatternCalls.GetterOf(sub) is { } property:
                return [Getter(sub, property, Projection(sub))];
            case ListPattern list when PatternCalls.CountOf(list) is { } count:
                return [Getter(list, count, Projection(list))];
            case ListPatternElement element when owners.GetValueOrDefault(element) is ListPattern parent:
                return Element(parent, element);
            default:
                return [];
        }
    }

    private IEnumerable<MemberRun> Evaluate(object node)
    {
        switch(node)
        {
            case InvocationExpression call:
                return Invocation(call);
            case NewExpression { Initializer.Count: 0 } creation:
                return [Construction(creation)];
            case FunctionReferenceExpression reference:
                return [new MemberRun(reference, RunKind.Deferred, reference.Method,
                    Receiver(reference.Method, reference.Receiver), Generated(reference, reference.Method.ParametersList, InputRole.Forwarded))
                {
                    TypeArguments = reference.TypeArguments,
                    Context = [.. reference.ContextTypes.Select(Close)],
                }];
            case ObjectInitializerAssignment entry when !entry.IsTargetFailed:
                return Initializer(entry);
            case DefaultExpression fallback when PurityJudge.DefinitionOf(Close(fallback.Type)) is ConcreteType { DefaultBlock: { } block }:
                return [new MemberRun(fallback, RunKind.Construct, block, new(ReceiverKind.Fresh, fallback), [])];
            case BinaryExpression { Operator: { Modifiers.IsIntrinsic: false } op } binary:
                return [Operator(binary, op, [binary.Left, binary.Right], binary.ParameterTypes, binary.OperatorClosing)];
            case UnaryExpression { Operator: { Modifiers.IsIntrinsic: false } op } unary:
                return [Operator(unary, op, [unary.Operand], unary.ParameterTypes, unary.OperatorClosing)];
            case CastExpression { Operator: { Modifiers.IsIntrinsic: false } op } cast:
                return [Operator(cast, op, [cast.Operand], cast.ParameterType is { } slot ? [slot] : null, cast.OperatorClosing)
                    with { Conditional = cast.IsConditional }];
            case ImplicitConversionExpression conversion:
                return Conversion(conversion);
            case AssignmentExpression assignment:
                return Access(assignment.Target, assignment.Value);
            case CompoundAssignmentExpression compound:
                return Compound(compound);
            case ReplaceExpression replace:
                return Access(replace.Slot).Concat(Access(replace.Slot, replace.Value, true));
            case SwapExpression swap:
                return Access(swap.Left).Concat(Access(swap.Right))
                    .Concat(Access(swap.Left, swap.Right, true)).Concat(Access(swap.Right, swap.Left, true));
            case CloneExpression clone:
                return Copies(clone);
            case BinaryExpression or InterpolatedStringExpression or InterpolatedStringHole:
                return Callbacks(node);
            case MemberAccessExpression or PropertyReferenceExpression or ExtensionPropertyAccessExpression or IndexExpression:
                return Access((Expression)node);
            default:
                return [];
        }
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
            Closing = substitution,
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

    private MemberRun Construction(NewExpression creation)
    {
        return new MemberRun(creation, RunKind.Construct, PurityJudge.ConstructorOf(creation), new(ReceiverKind.Fresh, creation),
            Bind(creation.Constructor?.ParametersList ?? [], creation.Arguments, creation.ParameterTypes, creation.WrittenRef, creation.EmptySpreads))
        {
            Context = [.. creation.ContextTypes.Select(Close)],
            Closing = TypeSubstitution.ForReceiver(Close(creation.Type) as ConstructedType),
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