using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel;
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

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// Holder keys follow references: locals, fields and held operands key themselves, and parameters use
/// <see cref="Parameter"/> across body-local wrappers. Each holder ends as its home node is left.
/// Pattern and with views alias their holder; leases and foreach elements own nothing.
/// </summary>
internal sealed class LifetimeOwners
{
    private readonly FlowGraphs flowGraphs;

    private readonly Dictionary<object, object> homes = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, SwitchArm> untrackedBindings = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, object> aliases = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, LocalVariable> views = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, Expression> references = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, Expression> elements = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, (WithBlockStatement Scope, object Owner)> scopes = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Expression, object> installs = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Expression> selections = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> aliasable = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, HeldTask> tasks = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Expression> heldOperands = new(ReferenceEqualityComparer.Instance);
    private HashSet<object>? homeNodes;

    private readonly LocalTiers locals;

    private LifetimeOwners(FlowGraphs flowGraphs, LocalTiers locals, Func<SwitchArm, bool> guardCanFail)
    {
        this.flowGraphs = flowGraphs;
        this.locals = locals;
        Bindings = new PatternBindings(flowGraphs, guardCanFail, type => OwnedTypes.IsOwnedValue(type, flowGraphs.Clones), BindingHome);
    }

    public PatternBindings Bindings { get; }

    public Dictionary<LocalVariable, LocalDeclarationStatement> Declarations { get; } = new(ReferenceEqualityComparer.Instance);

    public List<object> Entered { get; } = [];

    public object? Receiver { get; private set; }

    public List<Field> ConstructionFields { get; } = [];

    public bool IsConstructionField(object owner)
    {
        return owner is Field field && ConstructionFields.Contains(field);
    }

    public int Count => homes.Count;

    public IEnumerable<object> All => homes.Keys;

    public IEnumerable<object> Aliasable => aliasable;

    public IReadOnlyDictionary<object, HeldTask> Tasks => tasks;

    public List<PatternLifetime> Patterns { get; } = [];

    public IEnumerable<(WithBlockStatement Scope, object Owner)> Scopes => scopes.Values;

    public IEnumerable<Expression> Selections => selections;

    public IEnumerable<Expression> HeldOperands => heldOperands;

    public static LifetimeOwners Of(FlowGraphs flowGraphs, object root, Method? method, ConcreteType? holder, LocalTiers? tiers = null, Func<SwitchArm, bool>? guardCanFail = null,
        Indexer? indexer = null)
    {
        var owners = new LifetimeOwners(flowGraphs, tiers ?? flowGraphs.Tiers, guardCanFail ?? (arm => flowGraphs.GraphOf(root).GuardCanFail(arm)));

        if(method is Constructor chaining && ChainCalls.Holds(chaining, root))
        {
            foreach(var parameter in chaining.ParametersList.Where(parameter => Owns(flowGraphs, parameter.Type, parameter.Modifier.IsRef, parameter.Modifier.Ownership)))
            {
                owners.Enter(parameter, chaining);
            }
        }

        if(method is not null && ReferenceEquals(method.Body, root))
        {
            if(OwnedReceivers.Of(flowGraphs, method) is { Owner: var self })
            {
                owners.Receiver = self;
                owners.Enter(self, root);
            }

            foreach(var parameter in method.ParametersList.Where(parameter => Owns(flowGraphs, parameter.Type, parameter.Modifier.IsRef, parameter.Modifier.Ownership)))
            {
                owners.Enter(parameter, root);
            }

            foreach(var parameter in method.ParametersList.Where(parameter => RelevantHandoffs.Follows(flowGraphs, parameter, root)))
            {
                _ = owners.aliasable.Add(parameter);
                owners.Enter(parameter, root);
            }

            foreach(var parameter in method.ParametersList.Where(parameter => !ChainCalls.Names(method, parameter) && owners.Follow(parameter, TaskHolders.Following(flowGraphs, parameter, root), root)))
            {
                owners.Entered.Add(parameter);
            }

            if(method is Constructor constructor && holder is not null)
            {
                foreach(var field in holder.FieldsList.Where(field => field.Modifiers.IsStatic == constructor.Modifiers.IsStatic && ReplacementLifetimes.Ends(flowGraphs, field.Type)))
                {
                    owners.ConstructionFields.Add(field);
                    owners.homes[field] = root;
                }
            }

            if(method is { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false } && holder is not null)
            {
                foreach(var slot in InstanceStorage.Layout(holder).SelectMany(InstanceStorage.Of))
                {
                    if(slot.Field is { } field && LocalLifetimes.IsTracked(flowGraphs, field.Type))
                    {
                        owners.Enter(field, root);
                    }
                    else if(LocalLifetimes.IsRelevantSlot(flowGraphs, slot.Type) && (slot.Field is not null
                        || slot.Property is { Getter.IsAuto: true, Setter: null or { IsAuto: true } }))
                    {
                        _ = owners.aliasable.Add(slot.Member);
                        owners.Enter(slot.Member, root);
                    }
                }
            }
        }

        foreach(var parameter in indexer?.ParametersList.Where(parameter => RelevantHandoffs.Follows(flowGraphs, parameter, root)) ?? [])
        {
            _ = owners.aliasable.Add(parameter);
            owners.Enter(parameter, root);
        }

        foreach(var node in BodyWalker.DescendantsAndSelf(root))
        {
            if(LentValues.ResultCarrierOf(flowGraphs, node) is { } carrier)
            {
                owners.homes[carrier] = root;
            }

            foreach(var held in Flow.HeldOperands.Of(flowGraphs, node))
            {
                owners.homes[held] = root;
                _ = owners.heldOperands.Add(held);
            }
        }

        var queried = new HashSet<LambdaExpression>(QueriedLambdas.In(root), ReferenceEqualityComparer.Instance);

        if(root is Expression expressed)
        {
            foreach(var site in owners.Bindings.OfRoot(expressed))
            {
                owners.Bind(site);
            }
        }

        foreach(var node in BodyWalker.DescendantsAndSelf(root))
        {
            if(node is ForStatement { Initializer: LocalDeclarationStatement initializer } loop)
            {
                _ = owners.Follow(initializer.Local, TaskHolders.Following(flowGraphs, initializer, loop), loop);
                owners.Declare(initializer, loop);
            }

            foreach(var site in owners.Bindings.Sites(node))
            {
                owners.Bind(site);
            }

            foreach(var lent in LentValues.Of(flowGraphs, node).Select(found => found.Value).Concat(LentValues.HeldReceiversAt(flowGraphs, node, root)))
            {
                var leaf = Operands.Unwrapped(lent);
                if(leaf is ResultPropagationExpression || (leaf is LocalReferenceExpression { Local: var yielded } && owners.homes.GetValueOrDefault(yielded) is SwitchArm))
                {
                    _ = owners.selections.Add(leaf);
                }
            }

            switch(node)
            {
                case WithBlockStatement scope:
                    owners.Scope(scope);
                    break;

                case RefRebindStatement { Local: { } rebound }:
                    _ = owners.references.Remove(rebound);
                    break;

                case IsPatternExpression test:
                    owners.View(test.Pattern, test.Scrutinee);
                    if(owners.OwnerOf(test.Scrutinee) is { } tested)
                    {
                        owners.Alias(test.Pattern, tested);
                    }

                    break;

                case SwitchExpression choice:
                    foreach(var arm in choice.Arms)
                    {
                        owners.View(arm.Pattern, choice.Scrutinee);
                    }

                    if(owners.Bindings.HoldsSelectedScrutinee(choice) || owners.Bindings.ResumesTemporary(choice) || PatternBindings.HoldsPropagated(flowGraphs, choice.Scrutinee))
                    {
                        owners.TransferSelection(choice.Scrutinee);
                    }

                    if(owners.OwnerOf(choice.Scrutinee) is { } chosen)
                    {
                        foreach(var arm in choice.Arms)
                        {
                            owners.Alias(arm.Pattern, chosen);
                        }
                    }

                    break;

                case LambdaExpression lambda when !queried.Contains(lambda) && (lambda.Body ?? (object?)lambda.Result) is { } body:
                    foreach(var parameter in lambda.Parameters.Where(parameter => LocalLifetimes.EntersRelevant(flowGraphs, parameter.Type)
                        && parameter is { IsRef: false, Ownership: not (OwnershipKind.Borrowed or OwnershipKind.Frozen) }))
                    {
                        _ = owners.aliasable.Add(parameter);
                        owners.homes[parameter] = body;
                    }

                    break;

                case LocalFunctionStatement function:
                    foreach(var parameter in function.Function.ParametersList.Where(parameter => Owns(flowGraphs, parameter.Type, parameter.Modifier.IsRef, parameter.Modifier.Ownership)))
                    {
                        owners.homes[parameter] = function.Body;
                    }

                    foreach(var parameter in function.Function.ParametersList.Where(parameter => RelevantHandoffs.Follows(flowGraphs, parameter, function.Body)))
                    {
                        _ = owners.aliasable.Add(parameter);
                        owners.homes[parameter] = function.Body;
                    }

                    foreach(var parameter in function.Function.ParametersList)
                    {
                        _ = owners.Follow(parameter, TaskHolders.Following(flowGraphs, parameter, function.Body), function.Body);
                    }

                    break;

                default:
                    owners.Declare(node);
                    break;
            }
        }

        foreach(var lambda in BodyWalker.DescendantsAndSelf(root).OfType<LambdaExpression>().Where(lambda => lambda.Result is not null && !EndedValues.ReturnsNothing(lambda)))
        {
            owners.selections.UnionWith(Operands.Selected(lambda.Result!).Where(leaf => owners.LambdaParameterAt(leaf) is not null));
        }

        return owners;
    }

    public bool Owns(object owner)
    {
        return homes.ContainsKey(owner);
    }

    public object? AliasableAt(Expression operand)
    {
        return RelevantHandoffs.ParameterAt(operand) is { } parameter && aliasable.Contains(parameter) ? parameter
            : Operands.Unwrapped(operand) is LocalReferenceExpression { Local: var local } && aliasable.Contains(local) ? local
            : StorageOf(operand) is { } slot && aliasable.Contains(slot) ? slot : null;
    }

    /// <summary>
    /// The followed lambda parameter an operand hands on, by its own name or by a pattern's name for the same value. A
    /// write to the pattern's name leaves the parameter as it was, so <see cref="AliasableAt"/> does not see through one.
    /// </summary>
    public LocalVariable? LambdaParameterAt(Expression operand)
    {
        var local = (Operands.Unwrapped(operand) as LocalReferenceExpression)?.Local;
        while(local is not null && views.TryGetValue(local, out var viewed))
        {
            local = viewed;
        }

        return local is { Parameter: null } && aliasable.Contains(local) && !tasks.ContainsKey(local) ? local : null;
    }

    public bool IsAliasable(object owner)
    {
        return aliasable.Contains(owner);
    }

    public bool IsHome(object owner, object node)
    {
        return homes.TryGetValue(owner, out var home) && ReferenceEquals(home, node);
    }

    public bool HasHomeIn(object owner, IReadOnlySet<object> nodes)
    {
        return homes.TryGetValue(owner, out var home) && nodes.Contains(home);
    }

    public Expression? ElementOf(LocalVariable target)
    {
        return elements.GetValueOrDefault(target);
    }

    public (WithBlockStatement Scope, object Owner)? ScopeEndingAt(object node)
    {
        return scopes.TryGetValue(node, out var scope) ? scope : null;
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

        expression = CloneCalls.Taken(flowGraphs, expression);
        if(ResultTransfers.Source(expression) is { } source)
        {
            return OwnerOf(source);
        }

        expression = SelectedPlaces.Resolved(expression);
        return expression switch
        {
            _ when heldOperands.Contains(expression) => expression,
            LocalReferenceExpression { Local: var local } when homes.ContainsKey(local) && !aliasable.Contains(local) => local,
            LocalReferenceExpression { Local: var local } when aliases.TryGetValue(local, out var viewed) => viewed,
            LocalReferenceExpression { Local.Parameter: { } parameter } when homes.ContainsKey(parameter) && !aliasable.Contains(parameter) => parameter,
            ThisExpression => Receiver,
            _ => StorageOf(expression),
        };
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
            LocalReferenceExpression { Local: var local } when homes.ContainsKey(local) && !tasks.ContainsKey(local) => local,
            LocalReferenceExpression { Local.Parameter: { } parameter } when homes.ContainsKey(parameter) && !aliasable.Contains(parameter) => parameter,
            _ => StorageOf(target),
        };
    }

    public static bool Owns(FlowGraphs flowGraphs, IMistType type, bool isRef, OwnershipKind ownership)
    {
        return (LocalLifetimes.IsTracked(flowGraphs, type) || LocalLifetimes.IsScoped(flowGraphs, type))
            && !isRef && ownership is not (OwnershipKind.Frozen or OwnershipKind.Borrowed);
    }

    public static bool AutomaticallyDrops(FlowGraphs flowGraphs, object owner)
    {
        return owner switch
        {
            LocalVariable local => LocalLifetimes.IsTracked(flowGraphs, local.Type) || LocalLifetimes.EntersRelevant(flowGraphs, local.Type) || TaskResult.Awaits(local.Type),
            Parameter parameter => LocalLifetimes.IsTracked(flowGraphs, parameter.Type) || TaskResult.Awaits(parameter.Type),
            Field field => LocalLifetimes.IsTracked(flowGraphs, field.Type) || LocalLifetimes.IsRelevantSlot(flowGraphs, field.Type),
            Property property => LocalLifetimes.IsRelevantSlot(flowGraphs, property.Type),
            Expression expression => LocalLifetimes.IsTracked(flowGraphs, expression.Type) || LocalLifetimes.EntersRelevant(flowGraphs, expression.Type),
            _ => ReferenceEquals(owner, BodyView.ThisRoot),
        };
    }

    internal static bool RelevantOwner(FlowGraphs flowGraphs, object owner)
    {
        return owner switch
        {
            LocalVariable local => LocalLifetimes.EntersRelevant(flowGraphs, local.Type),
            Field field => LocalLifetimes.IsRelevantSlot(flowGraphs, field.Type),
            Property property => LocalLifetimes.IsRelevantSlot(flowGraphs, property.Type),
            _ => false,
        };
    }

    public static bool IsView(FlowGraphs flowGraphs, Expression expression)
    {
        if(expression is SwitchExpression or CoalesceExpression)
        {
            var leaves = Operands.Selected(expression).ToList();
            return leaves.Count != 0 && leaves.All(expression => IsView(flowGraphs, expression));
        }

        expression = SelectedPlaces.Resolved(expression);
        var valueType = OptionalUnion.InnerType(expression.Type) ?? expression.Type;
        return (LocalLifetimes.IsTracked(flowGraphs, valueType) || LocalLifetimes.IsScoped(flowGraphs, valueType)) && expression switch
        {
            LocalReferenceExpression { Local: var local } => local.IsContextBound || local.IsRef || local.Ownership is OwnershipKind.Frozen or OwnershipKind.Borrowed
                || local.Parameter is { Modifier: { IsRef: true } or { Ownership: OwnershipKind.Frozen or OwnershipKind.Borrowed } },
            FieldReferenceExpression or MemberAccessExpression { Member: FieldResult } => true,
            _ => false,
        };
    }

    private object? StorageOf(Expression expression)
    {
        object? storage = expression switch
        {
            PropertyReferenceExpression reference => reference.Property,
            MemberAccessExpression { Receiver: ThisExpression, Member: PropertyResult found } => found.Property,
            FieldReferenceExpression reference => reference.Field,
            MemberAccessExpression { Receiver: ThisExpression, Member: FieldResult found } => found.Field,
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: true } found } => found.Field,
            _ => null,
        };

        return storage is not null && homes.ContainsKey(storage) ? storage : null;
    }

    private void Enter(object owner, object root)
    {
        homes[owner] = root;
        Entered.Add(owner);
    }

    private void Declare(object node)
    {
        if(node is not Block block)
        {
            return;
        }

        foreach(var statement in block.Statements)
        {
            if(statement is LocalDeclarationStatement declaration)
            {
                _ = Follow(declaration.Local, TaskHolders.Following(flowGraphs, declaration, block), block);
                Declare(declaration, block);
            }
            else if(statement is TupleDeconstructionStatement { Initializer: TupleLiteralExpression tuple } deconstruction
                && tuple.Elements.Count == deconstruction.Targets.Count)
            {
                for(var i = 0; i < tuple.Elements.Count; i++)
                {
                    var target = deconstruction.Targets[i];
                    var element = tuple.Elements[i];
                    _ = Follow(target, TaskHolders.Following(flowGraphs, target, element, block), block);
                    if(!locals.IsLoan(target) && Flow.HeldOperands.TakesElement(flowGraphs, target, element))
                    {
                        homes[target] = block;
                        elements[target] = element;
                    }
                }
            }
        }
    }

    private bool Follow(object holder, HeldTask? held, object home)
    {
        if(held is not { } followed)
        {
            return false;
        }

        tasks[holder] = followed;
        homes[holder] = home;
        return aliasable.Add(holder);
    }

    private void Declare(LocalDeclarationStatement declaration, object home)
    {
        var relevant = (LocalLifetimes.IsRelevant(flowGraphs, declaration.Local.Type) && !declaration.Local.IsRef) || tasks.ContainsKey(declaration.Local);
        if(!LocalLifetimes.IsTracked(flowGraphs, declaration.Local.Type) && !LocalLifetimes.IsScoped(flowGraphs, declaration.Local.Type) && !relevant && !locals.IsLoan(declaration.Local))
        {
            return;
        }

        Declarations[declaration.Local] = declaration;

        if(declaration.Local.IsRef && declaration.Initializer is { } storage)
        {
            references[declaration.Local] = storage;
        }

        if(Owns(declaration.Local) || relevant)
        {
            homes[declaration.Local] = home;
        }
    }

    private void Scope(WithBlockStatement scope)
    {
        if(locals.IsView(flowGraphs, scope))
        {
            return;
        }

        if(OwnerOf(scope.Value) is { } held && !RelevantOwner(flowGraphs, held))
        {
            installs[scope.Value] = held;
            if(scope.Binding is { } named)
            {
                aliases[named] = held;
            }
        }
        else
        {
            foreach(var leaf in Operands.Selected(scope.Value))
            {
                if(OwnerOf(leaf) is { } owner && !RelevantOwner(flowGraphs, owner))
                {
                    installs[leaf] = owner;
                }
            }

            if(scope.Binding is { } binding && Owns(binding))
            {
                homes[binding] = scope.Body;
                if(LocalLifetimes.IsScoped(flowGraphs, binding.Type))
                {
                    scopes[scope.Body] = (scope, binding);
                }
            }
        }
    }

    private SwitchArm? BindingHome(Expression leaf)
    {
        return leaf is LocalReferenceExpression { Local: var local }
            ? homes.GetValueOrDefault(local) as SwitchArm ?? untrackedBindings.GetValueOrDefault(local)
            : null;
    }

    private void Bind(MovingPatternSite site)
    {
        var binding = site.Binding;
        if(binding.IsFailed)
        {
            return;
        }

        if(site.ReleasesCallResult)
        {
            Patterns.Add(new RelevantPatternLifetime(site));
            return;
        }

        if(!LocalLifetimes.IsTracked(flowGraphs, binding.Type))
        {
            if(site.Test is SwitchArm arm && OwnedTypes.IsOwnedValue(binding.Type, flowGraphs.Clones))
            {
                untrackedBindings[binding] = arm;
            }

            return;
        }

        var holder = OwnerOf(site.Scrutinee);
        if((site.SwitchCustody && Operands.Unwrapped(site.Scrutinee) is SwitchExpression or CoalesceExpression)
            || (site.Test is SwitchArm && PatternBindings.HoldsPropagated(flowGraphs, site.Scrutinee)))
        {
            holder = homes.ContainsKey(site.Scrutinee) ? site.Scrutinee : null;
        }

        var temporary = holder is null && (site.SwitchCustody || (!IsView(flowGraphs, site.Scrutinee)
            && Operands.Selected(site.Scrutinee).All(leaf => EndedValues.IsTemporary(leaf) || OwnerOf(leaf) is not null)));
        if(holder is null && !temporary)
        {
            return;
        }

        holder ??= site.Scrutinee;
        if(temporary)
        {
            _ = homes.TryAdd(holder, site.HolderScope);
            TransferSelection(site.Scrutinee);
        }

        homes[binding] = site.Scope;
        Patterns.Add(new PatternHandoff(site, holder, temporary || (site.Test is SwitchArm && ReferenceEquals(holder, site.Scrutinee))));
    }

    /// <summary>
    /// A root standing alone has no node that takes its value, so what it yields leaves its owner as it is selected.
    /// </summary>
    public void HandOn(Expression root, bool lends)
    {
        TransferSelection(root, lends);
    }

    private void TransferSelection(Expression scrutinee, bool lends = false)
    {
        foreach(var leaf in Operands.Selected(scrutinee).Where(leaf => OwnerOf(leaf) is { } owner && !(lends && owner is Parameter)))
        {
            _ = selections.Add(leaf);
        }
    }

    public bool HomesAt(object node)
    {
        homeNodes ??= new HashSet<object>(homes.Values, ReferenceEqualityComparer.Instance);
        return homeNodes.Contains(node);
    }

    private void View(Pattern pattern, Expression scrutinee)
    {
        if(Operands.Unwrapped(scrutinee) is not LocalReferenceExpression { Local: { Parameter: null } viewed })
        {
            return;
        }

        if(pattern.Binding is { } binding && LocalLifetimes.IsRelevant(flowGraphs, binding.Type))
        {
            views[binding] = viewed;
        }

        foreach(var operand in pattern is ConjunctionPattern conjunction ? conjunction.Operands : [])
        {
            View(operand, scrutinee);
        }
    }

    private void Alias(Pattern pattern, object owner)
    {
        if(pattern.Binding is { } binding && !homes.ContainsKey(binding) && LocalLifetimes.IsTracked(flowGraphs, binding.Type))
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
        return !locals.IsLoan(local) && Owns(flowGraphs, local.Type, local.IsRef, local.Ownership);
    }
}