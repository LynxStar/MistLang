using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Content;

internal enum TaskRole
{
    Selection,
    Conversion,
    Suppress,
    Lift,
    WhenAll,
    Aggregate,
    Payload,
    Await,
    Declaration,
    LocalWrite,
    Pattern,
    Split,
    Discard,
    Return,
    LambdaResult,
    Store,
    EntryArgument,
    Capture,
    Assign,
    Exchange,
    Argument,
    Receiver,
    Other,
}

// The first holder, the use to name in a refusal and the eventual home can be three different points on one path.
internal sealed class TaskUse
{
    private TaskUse(Expression value, object? parent, TaskRole role, object? site, LocalVariable? local = null, TaskUse? next = null)
    {
        Value = value;
        Parent = parent;
        Role = role;
        Site = site;
        Local = local;
        Next = next;
    }

    public Expression Value { get; }
    public object? Parent { get; }
    public TaskRole Role { get; }
    public object? Site { get; }
    public LocalVariable? Local { get; }
    public TaskUse? Next { get; }

    public bool SuppliesValue => Parent switch
    {
        CastExpression cast => ReferenceEquals(cast.Operand, Value),
        AsExpression converted => ReferenceEquals(converted.Operand, Value),
        LocalDeclarationStatement declaration => ReferenceEquals(declaration.Initializer, Value),
        _ => true,
    };

    public TaskUse FirstHolder => Role is TaskRole.Suppress or TaskRole.Lift ? Next! : this;

    private bool Forwards => Role is TaskRole.Selection or TaskRole.Conversion;

    public bool ForwardsTask => Role is TaskRole.Suppress or TaskRole.WhenAll
        || (Forwards && Next is { } next && TaskResult.Awaits(next.Value.Type));

    public TaskUse Escaping => Follow(static use => use.Forwards || use.Role is TaskRole.Suppress or TaskRole.Lift);

    public TaskUse Selected => Follow(static use => use.Forwards && use.SuppliesValue);

    public TaskUse Carried => Follow(static use => (use.Forwards && use.SuppliesValue) || use.Role is TaskRole.Aggregate or TaskRole.Payload);

    private TaskUse Follow(Func<TaskUse, bool> forwards)
    {
        var use = this;
        while(use.Next is { } next && forwards(use))
        {
            use = next;
        }

        return use;
    }

    public static TaskUse? Produced(Expression source, Func<object, object?> parent, object? body, bool returns)
    {
        return source is AsyncExpression or AsyncBlockExpression || (source is InvocationExpression && TaskResult.IsTask(source.Type))
            || parent(source) is AsyncExpression ? Of(source, parent, body, returns) : null;
    }

    public IEnumerable<Expression> Producers()
    {
        if(Value is AsyncExpression wrapper)
        {
            yield return wrapper.Operand;
        }

        yield return Value;
    }

    public static TaskUse Of(Expression value, Func<object, object?> parent, object? body = null, bool returns = false)
    {
        var site = parent(value);

        TaskUse through(TaskRole role, Expression next)
        {
            return new(value, site, role, next, next: Of(next, parent, body, returns));
        }

        TaskUse at(TaskRole role, object? consumer = null, LocalVariable? holder = null)
        {
            return new(value, site, role, consumer ?? site, holder);
        }

        switch(site)
        {
            case AsyncExpression async:
                return through(async.IsLift ? TaskRole.Lift : TaskRole.Suppress, async);
            case ImplicitConversionExpression { Operator: null } or CastExpression { Operator: null } or AsExpression:
                return through(TaskRole.Conversion, (Expression)site);
            case SwitchArm arm when ReferenceEquals(arm.Result, value) && parent(arm) is SwitchExpression selection:
                return through(TaskRole.Selection, selection);
            case CoalesceExpression coalesce:
                return through(TaskRole.Selection, coalesce);
            case ResultConstructionExpression or ResultIdentityExpression:
                return through(TaskRole.Payload, (Expression)site);
            case ArrayLiteralExpression array when WhenAll(array, parent) is { } all:
                return through(TaskRole.WhenAll, all);
            case TupleLiteralExpression tuple when Split(tuple, value, parent) is var (split, target):
                return at(TaskRole.Split, split, target);
            case TupleLiteralExpression or ArrayLiteralExpression:
                return through(TaskRole.Aggregate, (Expression)site);
            case MemberAccessExpression access when parent(access) is InvocationExpression awaited && ReferenceEquals(TaskResult.Dropped(awaited), value):
                return at(TaskRole.Await, awaited);
            case LocalDeclarationStatement declaration:
                return at(TaskRole.Declaration, declaration, declaration.Local);
            case ExpressionStatement statement:
                return at(TaskRole.Discard, Enclosing(statement, parent));
            case IsPatternExpression { Pattern: TypeTestPattern { Binding: { IsRef: false } bound } pattern } test
                when ReferenceEquals(test.Scrutinee, value) && TaskResult.Awaits(bound.Type):
                return value is LocalReferenceExpression { Local: var tested } && !pattern.MovesScrutinee
                    ? at(TaskRole.Pattern, test, tested) : at(TaskRole.Pattern, pattern, bound);
            case SwitchExpression { Scrutinee: LocalReferenceExpression { Local: { IsRef: false } local } } choice
                when ReferenceEquals(choice.Scrutinee, value) && TaskResult.Awaits(local.Type)
                && choice.Arms.All(arm => arm.Pattern is not TypeTestPattern { MovesScrutinee: true } and not TuplePattern { MovesScrutinee: true }):
                return at(TaskRole.Pattern, choice, local);
            case ReturnStatement:
            case null when returns:
                return at(TaskRole.Return);
            case LambdaExpression lambda when ReferenceEquals(lambda.Result, value):
                return at(TaskRole.LambdaResult);
            case FunctionReferenceExpression or MethodGroupExpression:
                return at(TaskRole.Capture);
            case Expression writer when SourceWrite.IsTarget(writer, value):
                return at(SourceWrite.Update(writer) is null ? TaskRole.Exchange : TaskRole.Assign);
            case AssignmentExpression assignment when SourceWrite.Of(assignment) is var write && ReferenceEquals(write.Value, value):
                return write.Target is LocalReferenceExpression reference
                    ? at(TaskRole.LocalWrite, site, reference.Local) : at(TaskRole.Store);
            case ReplaceExpression replacement when ReferenceEquals(SourceWrite.Of(replacement).Value, value):
                return at(TaskRole.Store);
            case ObjectInitializerAssignment entry when parent(entry) is NewExpression creation:
                return at(entry.Add is null ? TaskRole.Store : TaskRole.EntryArgument, creation);
            case null when body is not null && !ReferenceEquals(body, value):
            case InvocationExpression invocation when !ReferenceEquals(invocation.Receiver, value):
            case NewExpression or ImplicitConversionExpression or CastExpression:
            case BinaryExpression { Operator: not null } or UnaryExpression { Operator: not null }:
            case ObjectInitializerAssignment { Add: not null }:
            case IndexExpression index when ReferenceEquals(index.Index, value):
                return at(TaskRole.Argument);
            case MemberAccessExpression or ExtensionPropertyAccessExpression or IndexExpression or InvocationExpression:
                return at(TaskRole.Receiver);
            default:
                return at(TaskRole.Other);
        }
    }

    private static InvocationExpression? WhenAll(Expression literal, Func<object, object?> parentOf)
    {
        object current = literal;

        while(parentOf(current) is { } parent)
        {
            switch(parent)
            {
                case ImplicitConversionExpression { Operator: null } or CastExpression { Operator: null }:
                    current = parent;
                    continue;
                case InvocationExpression { Method: { Name: "WhenAll", ParametersList.Count: 1 } method } call
                    when call.Arguments.Count == 1 && ReferenceEquals(call.Arguments[0], current) && IsTask(method.DeclaringType):
                    return call;
            }

            return null;
        }

        return null;
    }

    private static bool IsTask(MemberType? declaring)
    {
        return declaring is not null && (declaring.FullyQualifiedName == WellKnownTypes.TaskGeneric.FullyQualifiedName
            || declaring.FullyQualifiedName == WellKnownTypes.Task.FullyQualifiedName);
    }

    private static (TaskSplit Split, LocalVariable Target)? Split(TupleLiteralExpression literal, Expression element, Func<object, object?> parentOf)
    {
        var index = -1;

        for(var i = 0; i < literal.Elements.Count; i++)
        {
            if(ReferenceEquals(literal.Elements[i], element))
            {
                index = i;
            }
        }

        return index >= 0 && parentOf(literal) is TupleDeconstructionStatement split
            && ReferenceEquals(split.Initializer, literal) && index < split.Targets.Count && split.Targets[index] is { IsRef: false } target
            && TaskResult.Awaits(target.Type)
            ? (new TaskSplit(split, index), target)
            : null;
    }

    private static Block? Enclosing(object node, Func<object, object?> parentOf)
    {
        while(parentOf(node) is { } parent)
        {
            if(parent is Block block)
            {
                return block;
            }

            node = parent;
        }

        return null;
    }
}