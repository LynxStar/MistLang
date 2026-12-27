using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

/// <summary>
/// One compile shares it between every inference and rule, so nothing here may ask for an inferred promise, a constructor's
/// signature or the ownership check: their answers change while it is held.
/// </summary>
internal sealed class OriginSurvey
{
    private readonly HashSet<LocalVariable> aliased = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalVariable> assigned = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalVariable> elementsWritten = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalVariable> escaped = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, List<Expression>> values = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, List<Expression>> refTargets = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, Bound> bound = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, Expression> leased = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, LambdaExpression> heldLambdas = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Method, LocalFunctionStatement> functions = new(ReferenceEqualityComparer.Instance);

    private readonly ThisEscapes escapes;

    public OriginSurvey(ThisEscapes escapes, object root, bool isClosure)
    {
        this.escapes = escapes;
        var (parameters, inside) = (isClosure, root) switch
        {
            (true, LambdaExpression lambda) => (lambda.Parameters, Captures.Inside(lambda)),
            (true, LocalFunctionStatement function) => (function.Parameters, Captures.Inside(function)),
            _ => ([], BodyWalker.DescendantsAndSelf(root).ToList()),
        };

        Declared = Captures.OwnNames([], inside);
        Own = parameters.Count == 0 ? Declared : Captures.OwnNames(parameters, inside);
        Read(inside);
    }

    public IReadOnlySet<LocalVariable> Declared { get; }

    public IReadOnlySet<LocalVariable> Own { get; }

    public IReadOnlySet<LocalVariable> Aliased => aliased;

    public IReadOnlySet<LocalVariable> Assigned => assigned;

    public IReadOnlySet<LocalVariable> ElementsWritten => elementsWritten;

    public IReadOnlySet<LocalVariable> Escaped => escaped;

    public IReadOnlyDictionary<LocalVariable, List<Expression>> Values => values;

    public IReadOnlyDictionary<LocalVariable, List<Expression>> RefTargets => refTargets;

    public IReadOnlyDictionary<LocalVariable, Bound> Bindings => bound;

    public IReadOnlyDictionary<LocalVariable, Expression> Leased => leased;

    public IReadOnlyDictionary<LocalVariable, LambdaExpression> HeldLambdas => heldLambdas;

    public IReadOnlyDictionary<Method, LocalFunctionStatement> Functions => functions;

    private void Read(IReadOnlyList<object> inside)
    {
        var targets = new HashSet<object>(ReferenceEqualityComparer.Instance);

        foreach(var node in inside)
        {
            switch(node)
            {
                case LocalDeclarationStatement declaration:
                    values[declaration.Local] = declaration.Initializer is { } initializer ? [initializer] : [];

                    if(declaration is { Local: { Ownership: OwnershipKind.Frozen, Parameter: null }, Initializer: { } lender })
                    {
                        leased[declaration.Local] = lender;
                    }

                    if(declaration.Local.IsRef && declaration.Initializer is { } referent)
                    {
                        refTargets[declaration.Local] = [referent];
                        MarkAliased(referent);
                    }

                    break;

                case RefRebindStatement { Local: { } rebound } rebind:
                    if(refTargets.TryGetValue(rebound, out var referents))
                    {
                        referents.Add(rebind.Source);
                    }

                    MarkAliased(rebind.Source);
                    break;

                case WithBlockStatement { Binding: { } binding } ambient:
                    values[binding] = [ambient.Value];
                    break;

                case AssignmentExpression assignment:
                    foreach(var (target, value) in Deconstructions.Pairs(assignment))
                    {
                        Assign(target, value);
                    }

                    if(assignment.Target is TupleLiteralExpression written)
                    {
                        targets.UnionWith(BodyWalker.DescendantsAndSelf(written));
                    }

                    break;

                case CompoundAssignmentExpression compound:
                    Assign(compound.Target, compound);

                    if(compound.Operator is { Modifiers.IsIntrinsic: false } compoundOperator)
                    {
                        MarkHanded([compound.Target, compound.Value], compoundOperator.ParametersList);
                    }

                    break;

                case SwapExpression or ReplaceExpression:
                    foreach(var (target, value) in Exchanges.Stores(node))
                    {
                        Assign(target, value);
                    }

                    break;

                case InvocationExpression invocation:
                    MarkByRef(invocation.Arguments, invocation.Parameters);
                    MarkHanded(invocation.Arguments, invocation.Parameters);
                    if(invocation.Method is not { Modifiers: { IsReadonly: true } or { IsPure: true } })
                    {
                        MarkStructAssigned(Operands.ReceiverOf(invocation));
                    }

                    if(invocation.Method is { Modifiers.IsStatic: false } called && Operands.ReceiverOf(invocation) is { } receiver && escapes.Leaks(called))
                    {
                        MarkEscaped(receiver);
                    }

                    break;

                case MemberAccessExpression { Member: PropertyResult { Property: var property } } access when Leaks(property.Getter, property.Setter):
                    MarkEscaped(access.Receiver);
                    break;

                case ExtensionPropertyAccessExpression extension when Leaks(extension):
                    MarkEscaped(extension.Receiver);
                    break;

                case IndexExpression { Indexer: { } indexer } index:
                    MarkHanded([index.Index], indexer.ParametersList);

                    if(Leaks(indexer.Getter, indexer.Setter))
                    {
                        MarkEscaped(index.Receiver);
                    }

                    break;

                case BinaryExpression { Operator: { Modifiers.IsIntrinsic: false } binaryOperator } binary:
                    MarkHanded([binary.Left, binary.Right], binaryOperator.ParametersList);
                    break;

                case UnaryExpression { Operator: { Modifiers.IsIntrinsic: false } unaryOperator } unary:
                    MarkHanded([unary.Operand], unaryOperator.ParametersList);
                    break;

                case ImplicitConversionExpression { Operator: { } implicitOperator } conversion when Retains(implicitOperator):
                    MarkHanded([conversion.Operand], implicitOperator.ParametersList);
                    break;

                case CastExpression { Operator: { } castOperator } cast when Retains(castOperator):
                    MarkHanded([cast.Operand], castOperator.ParametersList);
                    break;

                case NewExpression allocation:
                    MarkByRef(allocation.Arguments, allocation.Constructor?.ParametersList);
                    MarkHanded(allocation.Arguments, allocation.Constructor?.ParametersList);
                    break;

                case ObjectInitializerAssignment { IsTargetFailed: false } entry:
                    MarkEscaped(entry.Value);
                    break;

                case TupleLiteralExpression tuple when !targets.Contains(tuple):
                    MarkEscaped(tuple.Elements);
                    break;

                case ArrayLiteralExpression array:
                    MarkEscaped(array.Elements);
                    break;

                case AnonymousObjectExpression anonymous:
                    MarkEscaped(anonymous.Values);
                    break;

                case LambdaExpression lambda:
                    MarkCaptured(lambda.Parameters, Captures.Inside(lambda));
                    break;

                case LocalFunctionStatement function:
                    functions[function.Function] = function;
                    MarkCaptured(function.Parameters, Captures.Inside(function));
                    break;

                case IsPatternExpression test:
                    BindPattern(test.Pattern, test.Scrutinee, []);
                    break;

                case SwitchExpression chosen:
                    foreach(var arm in chosen.Arms)
                    {
                        BindPattern(arm.Pattern, chosen.Scrutinee, []);
                    }

                    break;
            }
        }

        SpreadEscapes();

        foreach(var (local, list) in values)
        {
            if(!assigned.Contains(local) && !aliased.Contains(local) && list is [var only] && Unwrapped(only) is LambdaExpression lambda)
            {
                heldLambdas[local] = lambda;
            }
        }
    }

    private void SpreadEscapes()
    {
        var copies = new Dictionary<LocalVariable, List<LocalVariable>>(ReferenceEqualityComparer.Instance);

        foreach(var (holder, list) in values)
        {
            copies[holder] = list.SelectMany(Sources).Where(source => Origins.Shares(source.Type)).ToList();
        }

        foreach(var (binding, source) in bound)
        {
            if(source.Hops.Count == 0)
            {
                _ = copies.TryAdd(binding, []);
                copies[binding].AddRange(Sources(source.Scrutinee).Where(scrutinee => Origins.Shares(scrutinee.Type)));
            }
        }

        var pending = new Stack<LocalVariable>(escaped);

        while(pending.TryPop(out var holder))
        {
            foreach(var source in copies.GetValueOrDefault(holder) ?? [])
            {
                if(escaped.Add(source))
                {
                    pending.Push(source);
                }
            }
        }
    }

    private static IEnumerable<LocalVariable> Sources(Expression value)
    {
        return Stripped(value) switch
        {
            LocalReferenceExpression reference => [reference.Local],
            MethodGroupExpression { Receiver: { } receiver } => Sources(receiver).Where(local => Origins.Shares(local.Type)),
            FunctionReferenceExpression { Receiver: { } receiver } => Sources(receiver).Where(local => Origins.Shares(local.Type)),
            SwitchExpression chosen => chosen.Arms.SelectMany(arm => Sources(arm.Result)),
            CoalesceExpression coalesce => Sources(coalesce.Left).Concat(Sources(coalesce.Right)),
            AssignmentExpression assignment => Sources(assignment.Value),
            _ => [],
        };
    }

    private bool Leaks(ExtensionPropertyAccessExpression access)
    {
        return access.Block?.Receiver is not { } receiver
            || new[] { access.Property.Getter, access.Property.Setter }.Any(accessor => accessor is { IsAuto: false } && escapes.LeaksReceiver(accessor, receiver));
    }

    private bool Leaks(PropertyAccessor? getter, PropertyAccessor? setter)
    {
        return (getter is { IsAuto: false } && escapes.Leaks(getter)) || (setter is { IsAuto: false } && escapes.Leaks(setter));
    }

    private bool Retains(CastOperator conversion)
    {
        return conversion.ClonesThrough is { } through
            ? escapes.Leaks(through)
            : !(conversion.CopiesClone || conversion.CopiesDerivedClone || conversion.Modifiers.IsIntrinsic);
    }

    private void Assign(Expression target, Expression value)
    {
        if(target is not LocalReferenceExpression local)
        {
            MarkStructAssigned(ReceiverOf(target));
            MarkEscaped(value);
            return;
        }

        if(local.Local.IsRef || local.Local.Parameter?.Modifier.IsRef == true)
        {
            MarkEscaped(value);
        }

        _ = assigned.Add(local.Local);

        if(values.TryGetValue(local.Local, out var list))
        {
            list.Add(value);
        }
    }

    private void BindPattern(Pattern? pattern, Expression scrutinee, IReadOnlyList<Hop> hops)
    {
        if(pattern?.Binding is { } binding)
        {
            var level = hops.Count == 0 ? scrutinee.Type : hops[^1].Field.Type;
            bound[binding] = new Bound(scrutinee, hops, Origins.Narrows(level, binding.Type));
        }

        switch(pattern)
        {
            case PropertyPattern property:
                BindPattern(property.TypeTest, scrutinee, hops);

                foreach(var subpattern in property.Subpatterns)
                {
                    if(subpattern.Member is FieldResult { Field: var field })
                    {
                        BindPattern(subpattern.Pattern, scrutinee, [.. hops, new Hop(field, property.NarrowedType)]);
                    }
                }

                break;

            case ConjunctionPattern conjunction:
                foreach(var operand in conjunction.Operands)
                {
                    BindPattern(operand, scrutinee, hops);
                }

                break;

            case DisjunctionPattern disjunction:
                foreach(var operand in disjunction.Operands)
                {
                    BindPattern(operand, scrutinee, hops);
                }

                break;

            case NegatedPattern negated:
                BindPattern(negated.Operand, scrutinee, hops);
                break;

            case TypeTestPattern { Refinement: { } refinement }:
                BindPattern(refinement, scrutinee, hops);
                break;
        }
    }

    public static Expression Unwrapped(Expression expression)
    {
        return expression is ImplicitConversionExpression { Operator: null } conversion ? Unwrapped(conversion.Operand) : expression;
    }

    private void MarkByRef(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters)
    {
        if(parameters is null)
        {
            return;
        }

        for(var i = 0; i < arguments.Count && i < parameters.Count; i++)
        {
            if(parameters[i].Modifier.IsRef)
            {
                MarkAliased(arguments[i]);
            }
        }
    }

    private void MarkAliased(Expression argument)
    {
        if(argument is LocalReferenceExpression reference)
        {
            _ = aliased.Add(reference.Local);
            return;
        }

        if(Root(argument, OwnedTypes.IsValue) is { } root)
        {
            _ = aliased.Add(root);
        }

        MarkElementsWritten(argument);
    }

    private void MarkHanded(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters)
    {
        for(var i = 0; i < arguments.Count; i++)
        {
            if(parameters is null || i >= parameters.Count || !(parameters[i].Modifier.Ownership is OwnershipKind.Owned || IsLease(parameters[i].Modifier)))
            {
                MarkEscaped(arguments[i]);
            }
        }
    }

    private void MarkEscaped(IEnumerable<Expression> values)
    {
        foreach(var value in values)
        {
            MarkEscaped(value);
        }
    }

    private void MarkEscaped(Expression value)
    {
        escaped.UnionWith(Sources(value));
    }

    private static bool IsLease(ParameterModifier modifier)
    {
        return modifier.Ownership is OwnershipKind.Borrowed or OwnershipKind.Frozen || modifier is { IsReadonly: true, IsRef: true };
    }

    private void MarkCaptured(IEnumerable<LocalVariable> parameters, IReadOnlyList<object> inside)
    {
        var names = Captures.OwnNames(parameters, inside);

        foreach(var reference in inside.OfType<LocalReferenceExpression>())
        {
            if(!names.Contains(reference.Local))
            {
                _ = escaped.Add(reference.Local);
            }
        }
    }

    private static Expression Stripped(Expression expression)
    {
        return expression switch
        {
            ImplicitConversionExpression { Operator: null } conversion => Stripped(conversion.Operand),
            CastExpression { Operator: null } cast => Stripped(cast.Operand),
            AsExpression converted => Stripped(converted.Operand),
            _ => expression,
        };
    }

    private void MarkStructAssigned(Expression? receiver)
    {
        if(receiver is null)
        {
            return;
        }

        if(Root(receiver, OwnedTypes.IsValue) is { } root)
        {
            _ = assigned.Add(root);
        }

        MarkElementsWritten(receiver);
    }

    private void MarkElementsWritten(Expression place)
    {
        if(Root(place, OwnedTypes.IsValueHolder) is { } root)
        {
            _ = elementsWritten.Add(root);
        }
    }

    private static LocalVariable? Root(Expression place, Func<IMistType, bool> isHeldByValue)
    {
        return place switch
        {
            LocalReferenceExpression reference when isHeldByValue(reference.Local.Type) => reference.Local,
            MemberAccessExpression { Member: FieldResult } access when isHeldByValue(access.Receiver.Type) => Root(access.Receiver, isHeldByValue),
            IndexExpression { Indexer: null } index when isHeldByValue(index.Receiver.Type) => Root(index.Receiver, isHeldByValue),
            _ => null,
        };
    }

    private static Expression? ReceiverOf(Expression target)
    {
        return target switch
        {
            MemberAccessExpression access => access.Receiver,
            IndexExpression index => index.Receiver,
            ExtensionPropertyAccessExpression extension => extension.Receiver,
            _ => null,
        };
    }
}

internal sealed record Bound(Expression Scrutinee, IReadOnlyList<Hop> Hops, bool Narrowed);

internal readonly record struct Hop(Field Field, IMistType HolderType);