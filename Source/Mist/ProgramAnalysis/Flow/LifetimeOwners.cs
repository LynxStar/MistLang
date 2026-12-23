using Mist.ProgramAnalysis.Ownership;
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
/// Holder keys follow references: locals, fields and held operands key themselves, and parameters use
/// <see cref="Parameter"/> across body-local wrappers. Each holder ends as its home node is left.
/// Pattern and with views alias their holder; leases and foreach elements own nothing.
/// </summary>
internal sealed class LifetimeOwners
{
    private readonly Dictionary<object, object> homes = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, SwitchArm> untrackedBindings = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, object> aliases = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, Expression> references = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, Expression> elements = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, (WithBlockStatement Scope, object Owner)> scopes = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Expression, object> installs = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Expression> selections = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Parameter> aliasable = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Expression> heldOperands = new(ReferenceEqualityComparer.Instance);
    private HashSet<object>? homeNodes;

    private readonly LocalTiers locals;
    private bool replacesInherited;

    private LifetimeOwners(LocalTiers locals, Func<SwitchArm, bool> guardCanFail)
    {
        this.locals = locals;
        Bindings = new PatternBindings(guardCanFail, type => OwnedTypes.IsOwnedValue(type, FlowGraphs.Shared.Clones), BindingHome);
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

    public IEnumerable<object> Followed => homes.Keys.Where(owner => owner is LocalVariable local ? FollowsInherited(local) : owner is Parameter parameter && (aliasable.Contains(parameter) || FollowsInherited(parameter)));

    public List<PatternLifetime> Patterns { get; } = [];

    public IEnumerable<(WithBlockStatement Scope, object Owner)> Scopes => scopes.Values;

    public IEnumerable<Expression> Selections => selections;

    public IEnumerable<Expression> HeldOperands => heldOperands;

    public static LifetimeOwners Of(object root, Method? method, ConcreteType? holder, LocalTiers? tiers = null, Func<SwitchArm, bool>? guardCanFail = null)
    {
        var owners = new LifetimeOwners(tiers ?? LocalTiers.Current, guardCanFail ?? (arm => FlowGraphs.Shared.GraphOf(root).GuardCanFail(arm)));

        if(method is Constructor chaining && ChainCalls.Holds(chaining, root))
        {
            foreach(var parameter in chaining.ParametersList.Where(parameter => Owns(parameter.Type, parameter.Modifier.IsRef, parameter.Modifier.Ownership)))
            {
                owners.Enter(parameter, chaining);
            }
        }

        owners.replacesInherited = BodyWalker.DescendantsAndSelf(root).OfType<AssignmentExpression>().Any(ReplacementLifetimes.EndsInherited);

        if(method is not null && ReferenceEquals(method.Body, root))
        {
            if(OwnedReceivers.Of(method) is { Owner: var self })
            {
                owners.Receiver = self;
                owners.Enter(self, root);
            }

            var chained = method is Constructor chain && ChainCalls.Of(chain) is { } call
                ? BodyWalker.DescendantsAndSelf(call).OfType<LocalReferenceExpression>().Select(passed => passed.Local.Parameter).ToHashSet() : [];
            foreach(var parameter in method.ParametersList.Where(parameter => Owns(parameter.Type, parameter.Modifier.IsRef, parameter.Modifier.Ownership)
                || (!chained.Contains(parameter) && owners.FollowsInherited(parameter))))
            {
                owners.Enter(parameter, root);
            }

            foreach(var parameter in method.ParametersList.Where(parameter => RelevantHandoffs.Follows(parameter, root)))
            {
                _ = owners.aliasable.Add(parameter);
                owners.Enter(parameter, root);
            }

            if(method is Constructor constructor && holder is not null)
            {
                foreach(var field in holder.FieldsList.Where(field => field.Modifiers.IsStatic == constructor.Modifiers.IsStatic && ReplacementLifetimes.Ends(field.Type)))
                {
                    owners.ConstructionFields.Add(field);
                    owners.homes[field] = root;
                }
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

            foreach(var held in Flow.HeldOperands.Of(node))
            {
                owners.homes[held] = root;
                _ = owners.heldOperands.Add(held);
            }
        }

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
                owners.Declare(initializer, loop);
            }

            foreach(var site in owners.Bindings.Sites(node))
            {
                owners.Bind(site);
            }

            foreach(var lent in LentValues.Of(node).Select(found => found.Value).Concat(LentValues.HeldReceiversAt(node, root)))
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

                case IsPatternExpression test when owners.OwnerOf(test.Scrutinee) is { } tested:
                    owners.Alias(test.Pattern, tested);
                    break;

                case SwitchExpression choice:
                    if(owners.Bindings.HoldsSelectedScrutinee(choice) || owners.Bindings.ResumesTemporary(choice) || PatternBindings.HoldsPropagated(choice.Scrutinee))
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

                case LocalFunctionStatement function:
                    foreach(var parameter in function.Function.ParametersList.Where(parameter =>
                        Owns(parameter.Type, parameter.Modifier.IsRef, parameter.Modifier.Ownership) || owners.FollowsInherited(parameter)))
                    {
                        owners.homes[parameter] = function.Body;
                    }

                    foreach(var parameter in function.Function.ParametersList.Where(parameter => RelevantHandoffs.Follows(parameter, function.Body)))
                    {
                        _ = owners.aliasable.Add(parameter);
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

    public Parameter? AliasableAt(Expression operand)
    {
        return RelevantHandoffs.ParameterAt(operand) is { } parameter && aliasable.Contains(parameter) ? parameter : null;
    }

    public bool IsAliasable(object owner)
    {
        return owner is Parameter parameter && aliasable.Contains(parameter);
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

        if(ResultTransfers.Source(expression) is { } source)
        {
            return OwnerOf(source);
        }

        expression = SelectedPlaces.Resolved(expression);
        return expression switch
        {
            _ when heldOperands.Contains(expression) => expression,
            LocalReferenceExpression { Local: var local } when homes.ContainsKey(local) => local,
            LocalReferenceExpression { Local: var local } when aliases.TryGetValue(local, out var viewed) => viewed,
            LocalReferenceExpression { Local.Parameter: { } parameter } when homes.ContainsKey(parameter) && !aliasable.Contains(parameter) => parameter,
            ThisExpression => Receiver,
            _ => FieldOf(expression),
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
            LocalReferenceExpression { Local: var local } when homes.ContainsKey(local) => local,
            LocalReferenceExpression { Local.Parameter: { } parameter } when homes.ContainsKey(parameter) && !aliasable.Contains(parameter) => parameter,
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
            LocalVariable local => LocalLifetimes.IsTracked(local.Type) || LocalLifetimes.IsRelevant(local.Type),
            Parameter parameter => LocalLifetimes.IsTracked(parameter.Type),
            Field field => LocalLifetimes.IsTracked(field.Type),
            Expression expression => LocalLifetimes.EndsTracked(expression.Type),
            _ => ReferenceEquals(owner, BodyView.ThisRoot),
        };
    }

    internal static bool RelevantOwner(object owner)
    {
        return owner switch
        {
            LocalVariable local => LocalLifetimes.IsRelevant(local.Type),
            Field field => LocalLifetimes.IsRelevant(field.Type),
            _ => false,
        };
    }

    public static bool IsView(Expression expression)
    {
        if(expression is SwitchExpression or CoalesceExpression)
        {
            var leaves = Operands.Selected(expression).ToList();
            return leaves.Count != 0 && leaves.All(IsView);
        }

        expression = SelectedPlaces.Resolved(expression);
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
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: true } found } => found.Field,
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
        if(node is not Block block)
        {
            return;
        }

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
                    if(Owns(deconstruction.Targets[i]) || FollowsInherited(deconstruction.Targets[i]))
                    {
                        homes[deconstruction.Targets[i]] = block;
                        elements[deconstruction.Targets[i]] = tuple.Elements[i];
                    }
                }
            }
        }
    }

    private void Declare(LocalDeclarationStatement declaration, object home)
    {
        if(FollowsInherited(declaration.Local))
        {
            homes[declaration.Local] = home;
            return;
        }

        if(replacesInherited && declaration.Local.IsRef && LocalLifetimes.InheritsTracked(declaration.Local.Type) && declaration.Initializer is { } aliased)
        {
            references[declaration.Local] = aliased;
        }

        var relevant = LocalLifetimes.IsRelevant(declaration.Local.Type) && !declaration.Local.IsRef;
        if(!LocalLifetimes.IsTracked(declaration.Local.Type) && !LocalLifetimes.IsScoped(declaration.Local.Type) && !relevant && !locals.IsLoan(declaration.Local))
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
        if(locals.IsView(scope))
        {
            return;
        }

        if(OwnerOf(scope.Value) is { } held && !RelevantOwner(held))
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
                if(OwnerOf(leaf) is { } owner && !RelevantOwner(owner))
                {
                    installs[leaf] = owner;
                }
            }

            if(scope.Binding is { } binding && Owns(binding))
            {
                homes[binding] = scope.Body;
                if(LocalLifetimes.IsScoped(binding.Type))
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

        if(!LocalLifetimes.IsTracked(binding.Type) && !(site.Test is SwitchArm && PatternBindings.OwnsInherited(binding, site.Scrutinee)))
        {
            if(site.Test is SwitchArm arm && OwnedTypes.IsOwnedValue(binding.Type, FlowGraphs.Shared.Clones))
            {
                untrackedBindings[binding] = arm;
            }

            return;
        }

        var holder = OwnerOf(site.Scrutinee);
        if((site.SwitchCustody && Operands.Unwrapped(site.Scrutinee) is SwitchExpression or CoalesceExpression)
            || (site.Test is SwitchArm && PatternBindings.HoldsPropagated(site.Scrutinee)))
        {
            holder = homes.ContainsKey(site.Scrutinee) ? site.Scrutinee : null;
        }

        var temporary = holder is null && (site.SwitchCustody || (!IsView(site.Scrutinee)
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

    private void Alias(Pattern pattern, object owner)
    {
        if(pattern.Binding is { } binding && !homes.ContainsKey(binding)
            && (LocalLifetimes.IsTracked(binding.Type) || (replacesInherited && LocalLifetimes.InheritsTracked(binding.Type))))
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

    private bool FollowsInherited(Parameter parameter)
    {
        return replacesInherited && parameter.Modifier is { IsRef: false, Ownership: not (OwnershipKind.Frozen or OwnershipKind.Borrowed) }
            && LocalLifetimes.InheritsTracked(parameter.Type);
    }

    private bool FollowsInherited(LocalVariable local)
    {
        return replacesInherited && local is { IsRef: false, Ownership: not (OwnershipKind.Frozen or OwnershipKind.Borrowed) }
            && !locals.IsLoan(local) && LocalLifetimes.InheritsTracked(local.Type);
    }

    private bool Owns(LocalVariable local)
    {
        return !locals.IsLoan(local) && Owns(local.Type, local.IsRef, local.Ownership);
    }
}