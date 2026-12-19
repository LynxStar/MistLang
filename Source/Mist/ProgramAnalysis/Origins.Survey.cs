using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal sealed partial class Origins
{
    private void Survey(IReadOnlyList<object> inside)
    {
        var values = new Dictionary<LocalVariable, List<Expression>>(ReferenceEqualityComparer.Instance);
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
                        Assign(target, value, values);
                    }

                    if(assignment.Target is TupleLiteralExpression written)
                    {
                        targets.UnionWith(BodyWalker.DescendantsAndSelf(written));
                    }

                    break;

                case CompoundAssignmentExpression compound:
                    Assign(compound.Target, compound, values);

                    if(compound.Operator is { Modifiers.IsIntrinsic: false } compoundOperator)
                    {
                        MarkHanded([compound.Target, compound.Value], compoundOperator.ParametersList);
                    }

                    break;

                case SwapExpression or ReplaceExpression:
                    foreach(var (target, value) in Exchanges.Stores(node))
                    {
                        Assign(target, value, values);
                    }

                    break;

                case InvocationExpression invocation:
                    MarkByRef(invocation.Arguments, invocation.Parameters);
                    MarkHanded(invocation.Arguments, invocation.Parameters);
                    if(invocation.Method is not { Modifiers: { IsReadonly: true } or { IsPure: true } })
                    {
                        MarkStructAssigned(Operands.ReceiverOf(invocation));
                    }

                    if(invocation.Method is { Modifiers.IsStatic: false } called && Operands.ReceiverOf(invocation) is { } receiver && ThisEscapes.Leaks(called))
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

        SpreadEscapes(values);

        foreach(var (local, _) in values)
        {
            if(!aliased.Contains(local) && !local.IsRef)
            {
                _ = fresh.Add(local);
            }
        }

        var changed = true;

        while(changed)
        {
            changed = false;

            foreach(var local in fresh.ToList())
            {
                if(values[local].Exists(value => Of(value) != Origin.Own))
                {
                    _ = fresh.Remove(local);
                    changed = true;
                }
            }
        }

        foreach(var (local, list) in values)
        {
            if(!assigned.Contains(local) && !aliased.Contains(local) && list is [var only] && Unwrapped(only) is LambdaExpression lambda)
            {
                heldLambdas[local] = lambda;
            }
        }
    }

    private void SpreadEscapes(Dictionary<LocalVariable, List<Expression>> values)
    {
        var copies = new Dictionary<LocalVariable, List<LocalVariable>>(ReferenceEqualityComparer.Instance);

        foreach(var (holder, list) in values)
        {
            copies[holder] = list.SelectMany(Sources).Where(source => Shares(source.Type)).ToList();
        }

        foreach(var (binding, source) in bound)
        {
            if(source.Hops.Count == 0)
            {
                _ = copies.TryAdd(binding, []);
                copies[binding].AddRange(Sources(source.Scrutinee).Where(scrutinee => Shares(scrutinee.Type)));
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
            MethodGroupExpression { Receiver: { } receiver } => Sources(receiver).Where(local => Shares(local.Type)),
            FunctionReferenceExpression { Receiver: { } receiver } => Sources(receiver).Where(local => Shares(local.Type)),
            SwitchExpression chosen => chosen.Arms.SelectMany(arm => Sources(arm.Result)),
            CoalesceExpression coalesce => Sources(coalesce.Left).Concat(Sources(coalesce.Right)),
            AssignmentExpression assignment => Sources(assignment.Value),
            _ => [],
        };
    }

    public static bool Shares(IMistType type, HashSet<StructType>? visiting = null)
    {
        return type switch
        {
            StructType { IsIntrinsic: true } => false,
            StructType structure => (visiting ??= new(ReferenceEqualityComparer.Instance)).Add(structure)
                && structure.FieldsList.Any(field => !field.Modifiers.IsStatic && Shares(field.Type, visiting)),
            ITupleType tuple => tuple.ElementTypes.Any(element => Shares(element, visiting)),
            _ => OwnedTypes.IsValue(type) || !IsUnchangeable(type),
        };
    }

    private static bool Leaks(ExtensionPropertyAccessExpression access)
    {
        return access.Block?.Receiver is not { } receiver
            || new[] { access.Property.Getter, access.Property.Setter }.Any(accessor => accessor is { IsAuto: false } && ThisEscapes.LeaksReceiver(accessor, receiver));
    }

    private static bool Leaks(PropertyAccessor? getter, PropertyAccessor? setter)
    {
        return (getter is { IsAuto: false } && ThisEscapes.Leaks(getter)) || (setter is { IsAuto: false } && ThisEscapes.Leaks(setter));
    }

    private static bool Retains(CastOperator conversion)
    {
        return conversion.ClonesThrough is { } through
            ? ThisEscapes.Leaks(through)
            : !(conversion.CopiesClone || conversion.CopiesDerivedClone || conversion.Modifiers.IsIntrinsic);
    }

    private void Assign(Expression target, Expression value, Dictionary<LocalVariable, List<Expression>> values)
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
            bound[binding] = new Bound(scrutinee, hops, IsOwnCopy(binding) && !OwnedTypes.IsValue(level), Narrows(level, binding.Type));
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

    private static Expression Unwrapped(Expression expression)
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
        }
        else if(StructRoot(argument) is { } root)
        {
            _ = aliased.Add(root);
        }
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
        if(receiver is not null && StructRoot(receiver) is { } root)
        {
            _ = assigned.Add(root);
        }
    }

    private static LocalVariable? StructRoot(Expression expression)
    {
        return expression switch
        {
            LocalReferenceExpression reference when OwnedTypes.IsValue(reference.Local.Type) => reference.Local,
            MemberAccessExpression { Member: FieldResult } access when OwnedTypes.IsValue(access.Receiver.Type) => StructRoot(access.Receiver),
            IndexExpression { Indexer: null } index when OwnedTypes.IsValue(index.Receiver.Type) => StructRoot(index.Receiver),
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

    private sealed record Bound(Expression Scrutinee, IReadOnlyList<Hop> Hops, bool Unboxed, bool Narrowed);

    private readonly record struct Hop(Field Field, IMistType HolderType);
}