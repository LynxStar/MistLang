using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// Holder keys follow references: locals key themselves, parameters use <see cref="Parameter"/> across
/// body-local wrappers, and Drop fields use <see cref="Field"/>. Each holder has an ending Leave node.
/// A with view, and a pattern variable of a value that is not owned, alias their holder; leases and foreach elements own nothing.
/// </summary>
internal sealed class LifetimeOwners
{
    private readonly Dictionary<object, object> homes = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, object> aliases = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, Expression> references = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, Expression> elements = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, (Statement Scope, Block Body, object Owner)> scopes = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, List<LocalVariable>> bound = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, (object Holder, Expression Scrutinee)> taken = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, PatternSite> takers = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Expression, LocalVariable> handOffs = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, List<LocalVariable>> handedAt = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Expression, object> installs = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalVariable> leases = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> tested = new(ReferenceEqualityComparer.Instance);

    private readonly LocalOwnership locals;

    private IReadOnlyDictionary<object, object>? parents;

    private LifetimeOwners(object root)
    {
        locals = LocalOwnership.For(root);
    }

    public Dictionary<LocalVariable, LocalDeclarationStatement> Declarations { get; } = new(ReferenceEqualityComparer.Instance);

    public List<object> Entered { get; } = [];

    public int Count => homes.Count;

    public object? Self { get; private set; }

    public IEnumerable<object> All => homes.Keys;

    public IEnumerable<(Statement Scope, Block Body, object Owner)> Scopes => scopes.Values;

    public IReadOnlyDictionary<object, List<LocalVariable>> Bound => bound;

    public IReadOnlyDictionary<LocalVariable, (object Holder, Expression Scrutinee)> Taken => taken;

    public IReadOnlyDictionary<Expression, LocalVariable> HandOffs => handOffs;

    public IReadOnlySet<LocalVariable> Leases => leases;

    public IReadOnlyList<LocalVariable> HandedAt(object node)
    {
        return handedAt.GetValueOrDefault(node) ?? [];
    }

    public static LifetimeOwners Of(object root, Method? method, ConcreteType? holder)
    {
        var owners = new LifetimeOwners(root);

        if(method is not null && ReferenceEquals(method.Body, root))
        {
            foreach(var parameter in method.ParametersList.Where(parameter => Owns(parameter.Type, parameter.Modifier.IsRef, parameter.Modifier.Ownership)))
            {
                owners.Enter(parameter, root);
            }

            if(SpendsThis(method) && LocalLifetimes.IsHeld(method.DeclaringType!))
            {
                owners.Self = method;
                owners.Enter(method, root);
            }
            else if(SpentReceiver(method) is { } receiver)
            {
                owners.Self = receiver;
                owners.Enter(receiver, root);
            }

            if(method is { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false } && holder is not null)
            {
                foreach(var slot in InstanceStorage.Of(holder).Where(slot => LocalLifetimes.IsHeld(slot.Type)))
                {
                    owners.Enter(slot.Member, root);
                }
            }
        }

        foreach(var node in BodyWalker.DescendantsAndSelf(root))
        {
            foreach(var carrier in LentValues.CarriersOf(node))
            {
                owners.homes[carrier] = root;
            }
        }

        foreach(var node in BodyWalker.DescendantsAndSelf(root))
        {
            switch(node)
            {
                case WithBlockStatement scope:
                    foreach(var test in BodyWalker.DescendantsAndSelf(scope.Value).Where(test => test is IsPatternExpression or SwitchExpression))
                    {
                        owners.Bind(test, root);
                    }

                    owners.Scope(scope);
                    break;

                case IsPatternExpression or SwitchExpression:
                    owners.Bind(node, root);
                    break;

                case LocalFunctionStatement function:
                    foreach(var parameter in function.Function.ParametersList.Where(parameter => Owns(parameter.Type, parameter.Modifier.IsRef, parameter.Modifier.Ownership)))
                    {
                        owners.homes[parameter] = function.Body;
                    }

                    break;

                case LambdaExpression lambda:
                    foreach(var parameter in lambda.Parameters.Where(parameter => Owns(parameter.Type, parameter.IsRef, parameter.Ownership) && !LocalLifetimes.Shares(parameter.Type)))
                    {
                        owners.homes[parameter] = lambda;
                    }

                    break;

                default:
                    owners.Declare(node);
                    break;
            }
        }

        foreach(var early in owners.taken.Count == 0 ? [] : PatternHandOffs.Early(root, site => owners.taken.ContainsKey(site.Binding)))
        {
            owners.handOffs[early.Reference] = early.Binding;
            if(!owners.handedAt.TryGetValue(early.At, out var handed))
            {
                owners.handedAt[early.At] = handed = [];
            }

            handed.Add(early.Binding);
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

        if(OwnershipAnalyzer.Unwrapped(expression) is AssignmentExpression stored)
        {
            return OwnerOf(stored.Target);
        }

        expression = OwnershipAnalyzer.Resolved(expression);
        return expression switch
        {
            ThisExpression when Self is not null => Self,
            LocalReferenceExpression { Local: var local } when homes.ContainsKey(local) => local,
            LocalReferenceExpression { Local: { IsReadonly: false } local } when references.TryGetValue(local, out var storage) && local.Parameter is null => OwnerOf(storage),
            LocalReferenceExpression { Local: var local } when aliases.TryGetValue(local, out var viewed) => viewed,
            LocalReferenceExpression { Local.Parameter: { } parameter } when homes.ContainsKey(parameter) => parameter,
            LocalReferenceExpression { Local: var local } when references.TryGetValue(local, out var aliased) => OwnerOf(aliased),
            _ => FieldOf(expression),
        };
    }

    public bool TakenAt(LocalVariable binding, Expression use)
    {
        return takers.TryGetValue(binding, out var site) && parents is not null && PatternBindings.Entered(site, use, parents);
    }

    public object? Replaced(AssignmentExpression assignment)
    {
        return !assignment.IsCoalescing && TargetOf(assignment.Target) is { } target && AutomaticallyDrops(target) ? target : null;
    }

    public object? Introduced(LocalVariable variable)
    {
        return homes.ContainsKey(variable) ? variable
            : variable.Parameter is { } parameter && homes.ContainsKey(parameter) ? parameter
            : null;
    }

    public Expression Referred(Expression target)
    {
        var seen = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);
        while(target is LocalReferenceExpression { Local: { Parameter: null } local } && seen.Add(local) && references.TryGetValue(local, out var storage))
        {
            target = OwnershipAnalyzer.Unwrapped(storage);
        }

        return target;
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
        return (LocalLifetimes.IsHeld(type) || LocalLifetimes.IsScoped(type))
            && !isRef && ownership is not (OwnershipKind.Frozen or OwnershipKind.Borrowed);
    }

    public static bool AutomaticallyDrops(object owner)
    {
        return owner switch
        {
            LocalVariable local => LocalLifetimes.IsHeld(local.Type),
            Parameter parameter => LocalLifetimes.IsHeld(parameter.Type),
            Field field => LocalLifetimes.IsHeld(field.Type),
            Property property => LocalLifetimes.IsHeld(property.Type),
            Expression expression => LocalLifetimes.IsHeld(expression.Type),
            Method { DeclaringType: { } declaring } => LocalLifetimes.IsHeld(declaring),
            _ => false,
        };
    }

    public static bool SpendsThis(Method method)
    {
        return method is { Modifiers.IsStatic: false, DeclaringType: not null, Body: not null } and not Constructor
            && method is not { Name: "Drop", ParametersList.Count: 0 }
            && new ThisTiers().Required(method) == ThisTier.Owned;
    }

    public static LocalVariable? SpentReceiver(Method method)
    {
        return method is { Modifiers.IsStatic: false, DeclaringType: null, Body: not null, DeclaringBlock.Receiver: { } receiver }
            && method is not { Name: "Drop", ParametersList.Count: 0 }
            && LocalLifetimes.IsHeld(receiver.Type) && new ThisTiers().Required(method) == ThisTier.Owned
            ? receiver
            : null;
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
        object? field = expression switch
        {
            FieldReferenceExpression reference => reference.Field,
            MemberAccessExpression { Receiver: ThisExpression, Member: FieldResult found } => found.Field,
            PropertyReferenceExpression reference => reference.Property,
            MemberAccessExpression { Receiver: ThisExpression, Member: PropertyResult found } => found.Property,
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
                    else if(statement is TupleDeconstructionStatement deconstruction && LocalOwnership.Taken(deconstruction) is TupleLiteralExpression tuple
                        && tuple.Elements.Count == deconstruction.Targets.Count)
                    {
                        for(var i = 0; i < tuple.Elements.Count; i++)
                        {
                            if(Leased(deconstruction.Targets[i], tuple.Elements[i]))
                            {
                                _ = leases.Add(deconstruction.Targets[i]);
                            }
                            else if(Owns(deconstruction.Targets[i]))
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
        if(!LocalLifetimes.IsHeld(declaration.Local.Type) && !LocalLifetimes.IsScoped(declaration.Local.Type) && !locals.IsLoan(declaration.Local))
        {
            return;
        }

        Declarations[declaration.Local] = declaration;

        if(declaration.Local.IsRef && declaration.Initializer is { } storage)
        {
            references[declaration.Local] = storage;
        }

        if(declaration.Initializer is { } source && Leased(declaration.Local, source))
        {
            _ = leases.Add(declaration.Local);
        }
        else if(Owns(declaration.Local))
        {
            homes[declaration.Local] = home;
        }
    }

    private bool Leased(LocalVariable local, Expression source)
    {
        return local is { IsRef: false, WrittenOwnership: not OwnershipKind.Owned } && OwnerOf(source) is null
            && (IsView(source) || (OwnershipAnalyzer.Resolved(source) is LocalReferenceExpression { Local: var lender } && leases.Contains(lender)));
    }

    private void Scope(WithBlockStatement scope)
    {
        if(locals.IsView(scope.Value) || IsRelevantParameter(scope.Value.Type))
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
    /// A relevant value a with installs keeps its holder's own release at scope exit (drop-semantics 5.10), as a closed
    /// relevant type's does, so the scope releases its installed instance without taking the holder's over.
    /// </summary>
    internal static bool IsRelevantParameter(IMistType type)
    {
        return (OptionalUnion.InnerType(type) ?? type) is TypeParameter parameter && OwnedTypes.DisciplineOf(parameter) is SubstructuralDiscipline.Relevant;
    }

    /// <summary>
    /// A binding that owns by its role (ownership-v3 Requirements 10.2 and 10.3) takes its value from the scrutinee's holder
    /// where its region is entered (<see cref="PatternBindings.EnterAt"/>), or earlier where it is changed
    /// (<see cref="PatternHandOffs"/>), and owns it to the end of its scope; until then it names the holder's value, so a move
    /// of it before entry is a move of the holder, and a test or guard that fails leaves the value where it was. A binding of
    /// a value that is not owned (a task) only ever names its holder's.
    /// </summary>
    private void Bind(object test, object root)
    {
        if(!tested.Add(test))
        {
            return;
        }

        parents ??= OwnershipAnalyzer.Parents(root);
        foreach(var site in PatternBindings.Sites([test]))
        {
            if(!LocalLifetimes.IsHeld(site.Binding.Type) || site.Nested || OwnerOf(site.Scrutinee) is not { } holder)
            {
                continue;
            }

            if(!OwnedSlots.IsOwnedValue(site.Binding.Type))
            {
                aliases[site.Binding] = holder;
            }
            else if(locals.OwnsByRole(site.Binding))
            {
                homes[site.Binding] = PatternBindings.ScopeEnd(site, parents);
                taken[site.Binding] = (holder, site.Scrutinee);
                takers[site.Binding] = site;
                var at = PatternBindings.EnterAt(site, parents);
                if(!bound.TryGetValue(at, out var entering))
                {
                    bound[at] = entering = [];
                }

                entering.Add(site.Binding);
            }
        }
    }

    private bool Owns(LocalVariable local)
    {
        return !locals.IsLoan(local) && Owns(local.Type, local.IsRef, local.Ownership);
    }
}