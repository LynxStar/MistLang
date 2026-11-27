using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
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

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// Holder keys follow references: locals key themselves, parameters use <see cref="Parameter"/> across
/// body-local wrappers, and Drop fields use <see cref="Field"/>. Each holder has an ending Leave node.
/// Pattern and with views alias their holder; leases and foreach elements own nothing.
/// </summary>
internal sealed class LifetimeOwners
{
    private readonly Dictionary<object, object> homes = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, object> aliases = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, Expression> references = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, Expression> elements = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, (Statement Scope, Block Body, object Owner)> scopes = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Block, Expression> scrutinees = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Block, LocalVariable> bound = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<AssignmentExpression> stated = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Expression, object> installs = new(ReferenceEqualityComparer.Instance);

    private readonly LocalOwnership locals;

    private LifetimeOwners(object root)
    {
        locals = LocalOwnership.For(root);
    }

    public Dictionary<LocalVariable, LocalDeclarationStatement> Declarations { get; } = new(ReferenceEqualityComparer.Instance);

    public List<object> Entered { get; } = [];

    public int Count => homes.Count;

    public IEnumerable<object> All => homes.Keys;

    public IEnumerable<(Statement Scope, Block Body, object Owner)> Scopes => scopes.Values;

    public IReadOnlyDictionary<Block, Expression> Scrutinees => scrutinees;

    public IReadOnlyDictionary<Block, LocalVariable> Bound => bound;

    public static LifetimeOwners Of(object root, Method? method, ConcreteType? holder)
    {
        var owners = new LifetimeOwners(root);

        if(method is not null && ReferenceEquals(method.Body, root))
        {
            foreach(var parameter in method.ParametersList.Where(parameter => Owns(parameter.Type, parameter.Modifier.IsRef, parameter.Modifier.Ownership)))
            {
                owners.Enter(parameter, root);
            }

            if(method is { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false } && holder is not null)
            {
                foreach(var field in holder.FieldsList.Where(field => !field.Modifiers.IsStatic && LocalLifetimes.IsTracked(field.Type)))
                {
                    owners.Enter(field, root);
                }
            }
        }

        foreach(var node in BodyWalker.DescendantsAndSelf(root))
        {
            if(LentValues.ResultCarrierOf(node) is { } carrier)
            {
                owners.homes[carrier] = root;
            }
        }

        foreach(var node in BodyWalker.DescendantsAndSelf(root))
        {
            switch(node)
            {
                case WithBlockStatement scope:
                    owners.Scope(scope);
                    break;

                case IfStatement branch:
                    owners.Consume(branch);
                    break;

                case ExpressionStatement { Expression: AssignmentExpression { IsCoalescing: false } assignment }:
                    _ = owners.stated.Add(assignment);
                    break;

                case IsPatternExpression test when owners.OwnerOf(test.Scrutinee) is { } tested:
                    owners.Alias(test.Pattern, tested);
                    break;

                case SwitchExpression choice when owners.OwnerOf(choice.Scrutinee) is { } chosen:
                    foreach(var arm in choice.Arms)
                    {
                        owners.Alias(arm.Pattern, chosen);
                    }

                    break;

                case LocalFunctionStatement function:
                    foreach(var parameter in function.Function.ParametersList.Where(parameter => Owns(parameter.Type, parameter.Modifier.IsRef, parameter.Modifier.Ownership)))
                    {
                        owners.homes[parameter] = function.Body;
                    }

                    break;

                default:
                    owners.Declare(node);
                    break;
            }
        }

        return owners;
    }

    public bool Owns(object owner)
    {
        return homes.ContainsKey(owner);
    }

    public bool IsHome(object owner, object node)
    {
        return homes.TryGetValue(owner, out var home) && ReferenceEquals(home, node);
    }

    public Expression? ElementOf(LocalVariable target)
    {
        return elements.GetValueOrDefault(target);
    }

    public (Statement Scope, object Owner)? ScopeEndingAt(object node)
    {
        return scopes.TryGetValue(node, out var scope) ? (scope.Scope, scope.Owner) : null;
    }

    /// <summary>
    /// The owner a <c>with(r)</c> moves into the scope's custody as its value is evaluated: from there the
    /// scope keeps the installed instance and releases it once, so the holder's own name releases only a
    /// value assigned to it afresh, never the installed one again.
    /// </summary>
    public object? InstalledFrom(Expression value)
    {
        return installs.GetValueOrDefault(value);
    }

    public object? OwnerOf(Expression expression)
    {
        if(homes.ContainsKey(expression))
        {
            return expression;
        }

        if(ResultTransfers.Source(expression) is { } source)
        {
            return OwnerOf(source);
        }

        expression = OwnershipAnalyzer.Resolved(expression);
        return expression switch
        {
            LocalReferenceExpression { Local: var local } when homes.ContainsKey(local) => local,
            LocalReferenceExpression { Local: var local } when aliases.TryGetValue(local, out var viewed) => viewed,
            LocalReferenceExpression { Local.Parameter: { } parameter } when homes.ContainsKey(parameter) => parameter,
            _ => FieldOf(expression),
        };
    }

    public object? Replaced(AssignmentExpression assignment)
    {
        return stated.Contains(assignment) && TargetOf(assignment.Target) is { } target && AutomaticallyDrops(target)
            && !OwnershipAnalyzer.Selected(assignment.Value).Any(leaf => ReferenceEquals(OwnerOf(leaf), target))
            ? target
            : null;
    }

    public object? Introduced(LocalVariable variable)
    {
        return homes.ContainsKey(variable) ? variable
            : variable.Parameter is { } parameter && homes.ContainsKey(parameter) ? parameter
            : null;
    }

    public object? TargetOf(Expression target)
    {
        return target switch
        {
            LocalReferenceExpression { Local: var local } when references.TryGetValue(local, out var storage) => TargetOf(storage),
            LocalReferenceExpression { Local: var local } when homes.ContainsKey(local) => local,
            LocalReferenceExpression { Local.Parameter: { } parameter } when homes.ContainsKey(parameter) => parameter,
            _ => FieldOf(target),
        };
    }

    public static bool Owns(IMistType type, bool isRef, OwnershipKind ownership)
    {
        return (LocalLifetimes.IsTracked(type) || LocalLifetimes.IsScoped(type))
            && !isRef && ownership is not (OwnershipKind.Frozen or OwnershipKind.Borrowed);
    }

    public static bool AutomaticallyDrops(object owner)
    {
        return owner switch
        {
            LocalVariable local => LocalLifetimes.IsTracked(local.Type),
            Parameter parameter => LocalLifetimes.IsTracked(parameter.Type),
            Field field => LocalLifetimes.IsTracked(field.Type),
            Expression expression => LocalLifetimes.IsTracked(expression.Type),
            _ => false,
        };
    }

    public static bool IsView(Expression expression)
    {
        if(expression is SwitchExpression or CoalesceExpression)
        {
            var leaves = OwnershipAnalyzer.Selected(expression).ToList();
            return leaves.Count != 0 && leaves.All(IsView);
        }

        expression = OwnershipAnalyzer.Resolved(expression);
        var valueType = OptionalUnion.InnerType(expression.Type) ?? expression.Type;
        return (LocalLifetimes.IsTracked(valueType) || LocalLifetimes.IsScoped(valueType)) && expression switch
        {
            LocalReferenceExpression { Local: var local } => local.IsContextBound || local.IsRef || local.Ownership is OwnershipKind.Frozen or OwnershipKind.Borrowed
                || local.Parameter is { Modifier: { IsRef: true } or { Ownership: OwnershipKind.Frozen or OwnershipKind.Borrowed } },
            FieldReferenceExpression or MemberAccessExpression { Member: FieldResult } => true,
            _ => false,
        };
    }

    private object? FieldOf(Expression expression)
    {
        var field = expression switch
        {
            FieldReferenceExpression reference => reference.Field,
            MemberAccessExpression { Receiver: ThisExpression, Member: FieldResult found } => found.Field,
            _ => null,
        };

        return field is not null && homes.ContainsKey(field) ? field : null;
    }

    private void Enter(object owner, object root)
    {
        homes[owner] = root;
        Entered.Add(owner);
    }

    private void Declare(object node)
    {
        switch(node)
        {
            case Block block:
                foreach(var statement in block.Statements)
                {
                    if(statement is LocalDeclarationStatement declaration)
                    {
                        Declare(declaration, block);
                    }
                    else if(statement is TupleDeconstructionStatement { Initializer: TupleLiteralExpression tuple } deconstruction
                        && tuple.Elements.Count == deconstruction.Targets.Count)
                    {
                        for(var i = 0; i < tuple.Elements.Count; i++)
                        {
                            if(Owns(deconstruction.Targets[i]))
                            {
                                homes[deconstruction.Targets[i]] = block;
                                elements[deconstruction.Targets[i]] = tuple.Elements[i];
                            }
                        }
                    }
                }

                break;

            case ForStatement { Initializer: LocalDeclarationStatement initializer } loop:
                Declare(initializer, loop);
                break;
        }
    }

    private void Declare(LocalDeclarationStatement declaration, object home)
    {
        if(!LocalLifetimes.IsTracked(declaration.Local.Type) && !LocalLifetimes.IsScoped(declaration.Local.Type) && !locals.IsLoan(declaration.Local))
        {
            return;
        }

        Declarations[declaration.Local] = declaration;

        if(declaration.Local.IsRef && declaration.Initializer is { } storage)
        {
            references[declaration.Local] = storage;
        }

        if(Owns(declaration.Local))
        {
            homes[declaration.Local] = home;
        }
    }

    private void Scope(WithBlockStatement scope)
    {
        if(locals.IsView(scope.Value))
        {
            return;
        }

        if(OwnerOf(scope.Value) is { } held)
        {
            installs[scope.Value] = held;
            if(scope.Binding is { } named)
            {
                aliases[named] = held;
            }
        }
        else
        {
            foreach(var leaf in OwnershipAnalyzer.Selected(scope.Value))
            {
                if(OwnerOf(leaf) is { } owner)
                {
                    installs[leaf] = owner;
                }
            }

            if(scope.Binding is { } binding && Owns(binding))
            {
                homes[binding] = scope.Body;
                if(LocalLifetimes.IsScoped(binding.Type))
                {
                    scopes[scope.Body] = (scope, scope.Body, binding);
                }
            }
        }
    }

    /// <summary>
    /// A moving pattern on the condition's true path makes its variable the payload's owner for the
    /// branch it guards, and the variable's scope ends with that branch. The variable names the value its
    /// scrutinee's holder held, so the branch's end releases it through that holder, as a <c>with</c> does.
    /// A temporary scrutinee has no holder, so its variable owns it outright, whichever pattern binds it.
    /// </summary>
    private void Consume(IfStatement branch)
    {
        foreach(var link in Conjuncts(branch.Condition))
        {
            if(link is not IsPatternExpression { Pattern: TypeTestPattern { Binding: { } binding } moving } test
                || !LocalLifetimes.IsTracked(binding.Type))
            {
                continue;
            }

            if(moving.MovesScrutinee && OwnerOf(test.Scrutinee) is (LocalVariable or Parameter) and var owner)
            {
                scopes[branch.ThenBranch] = (branch.ThenBranch, branch.ThenBranch, owner);
                scrutinees[branch.ThenBranch] = test.Scrutinee;
                return;
            }

            if(OwnershipAnalyzer.Unwrapped(test.Scrutinee) is InvocationExpression or NewExpression && OwnerOf(test.Scrutinee) is null)
            {
                homes[binding] = branch.ThenBranch;
                bound[branch.ThenBranch] = binding;
                return;
            }
        }
    }

    private static IEnumerable<Expression> Conjuncts(Expression condition)
    {
        return condition is BinaryExpression { OperatorKind: BinaryOperatorKind.LogicalAnd } both
            ? [.. Conjuncts(both.Left), .. Conjuncts(both.Right)]
            : [condition];
    }

    private void Alias(Pattern pattern, object owner)
    {
        if(pattern.Binding is { } binding && LocalLifetimes.IsTracked(binding.Type))
        {
            aliases[binding] = owner;
        }

        switch(pattern)
        {
            case TypeTestPattern { Refinement: { } refinement }:
                Alias(refinement, owner);
                break;

            case TuplePattern tuple:
                foreach(var element in tuple.Elements)
                {
                    Alias(element, owner);
                }

                break;

            case NegatedPattern negated:
                Alias(negated.Operand, owner);
                break;

            case ConjunctionPattern conjunction:
                foreach(var operand in conjunction.Operands)
                {
                    Alias(operand, owner);
                }

                break;

            case DisjunctionPattern disjunction:
                foreach(var operand in disjunction.Operands)
                {
                    Alias(operand, owner);
                }

                break;
        }
    }

    private bool Owns(LocalVariable local)
    {
        return !locals.IsLoan(local) && Owns(local.Type, local.IsRef, local.Ownership);
    }
}