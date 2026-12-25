using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal sealed class InstanceArrays
{
    private readonly HashSet<Field> fresh = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Field> sharedStores = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> exposed = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> written = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, HashSet<object>> aliases = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Field> controlled = new(ReferenceEqualityComparer.Instance);

    public InstanceArrays(IEnumerable<SourceRoot> roots, IEnumerable<MistType> types)
    {
        foreach(var type in types.OfType<ConcreteType>())
        {
            if(type.CloneSourceType is { } source && type.CastOperatorsList.Exists(cast => cast is { CopiesClone: true, CopiesDerivedClone: false }))
            {
                ExposeCopiedFields(type);
                ExposeCopiedFields(source);
            }
        }

        foreach(var root in roots)
        {
            if((root.Initializes ?? root.Member as Field) is { } field && root.Root is Expression value)
            {
                Store(field, value);
            }

            var byReference = root.Member is Property { Modifiers.IsRef: true } or Indexer { Modifiers.IsRef: true }
                || (root.Member is Constructor && root.Root is Expression);
            foreach(var (node, state) in BodyWalker.DescendantsAndSelf(root.Root, new Site(null, Use.Value, byReference, null), Enter))
            {
                Visit(node, state);
            }
        }

        foreach(var field in fresh)
        {
            if(!sharedStores.Contains(field) && KeepsControl(field))
            {
                _ = controlled.Add(field);
            }
        }
    }

    public bool Controls(Field field)
    {
        return controlled.Contains(Declaration(field));
    }

    public bool ControlsOwn(Expression expression)
    {
        return ThisField(OriginSurvey.Unwrapped(expression)) is { } field && Controls(field);
    }

    public bool ExchangesOwnElements(object node)
    {
        return node is SwapExpression { Left: IndexExpression { Indexer: null } left, Right: IndexExpression { Indexer: null } right }
            && ThisField(OriginSurvey.Unwrapped(left.Receiver)) is { } a && ThisField(OriginSurvey.Unwrapped(right.Receiver)) is { } b
            && ReferenceEquals(Declaration(a), Declaration(b)) && Controls(a);
    }

    private bool KeepsControl(Field field)
    {
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<object>([field]);
        while(pending.TryPop(out var next))
        {
            if(!seen.Add(next))
            {
                continue;
            }

            if(exposed.Contains(next) || (!ReferenceEquals(next, field) && written.Contains(next)))
            {
                return false;
            }

            if(aliases.TryGetValue(next, out var destinations))
            {
                foreach(var destination in destinations)
                {
                    pending.Push(destination);
                }
            }
        }

        return true;
    }

    private void ExposeCopiedFields(IMistType type)
    {
        foreach(var declaration in OwnedTypes.Declarations(Requirement.Unrefined(type)))
        {
            exposed.UnionWith(declaration.FieldsList.Where(PrivateArray).Select(Declaration));
        }
    }

    private static Site Enter(object node, Site parent)
    {
        if(parent.Node is not { } from)
        {
            return parent with { Node = node };
        }

        var use = UseOf(from, node, parent.Use);
        var receiver = from is ImplicitConversionExpression { Operator: null } ? parent.Alias : StopsAt(from, node, parent.Use);
        return new Site(node, use, parent.ByReference || ByReference(from, node), receiver);
    }

    private void Visit(object node, Site site)
    {
        switch(node)
        {
            case Expression expression when ArrayName(expression) is { } name:
                UseReference(name, site);
                break;
            case AssignmentExpression assignment when FieldOf(assignment.Target) is { } field:
                Store(field, assignment.Value, assignment.Target);
                break;
            case ObjectInitializerAssignment { Member: FieldResult { Field: var field } } entry:
                Store(field, entry.Value);
                break;
            case PropertySubpattern { Member: FieldResult { Field: var field } }:
                _ = exposed.Add(Declaration(field));
                break;
        }
    }

    private void UseReference(object name, Site site)
    {
        if(site.ByReference || (site.Use == Use.Value && site.Alias is null))
        {
            _ = exposed.Add(name);
        }
        else if(site.Use == Use.Mutate)
        {
            _ = written.Add(name);
        }
        else if(site.Alias is { } target && !ReferenceEquals(name, target))
        {
            if(!aliases.TryGetValue(name, out var destinations))
            {
                destinations = new HashSet<object>(ReferenceEqualityComparer.Instance);
                aliases.Add(name, destinations);
            }

            _ = destinations.Add(target);
        }
    }

    private void Store(Field field, Expression value, Expression? target = null)
    {
        if(!PrivateArray(field) || field.DeclaringType is not ClassType)
        {
            return;
        }

        var stores = Fresh(value) || (target is not null && Grows(target, value)) ? fresh : sharedStores;
        _ = stores.Add(Declaration(field));
    }

    private static bool PrivateArray(Field field)
    {
        return Declaration(field) is
        {
            DeclaringType: ConcreteType { IsIntrinsic: false },
            Modifiers: { Accessibility: Accessibility.Private, IsStatic: false, IsRef: false },
        } declaration && Indexability.ArrayElement(Requirement.Unrefined(declaration.Type)) is not null;
    }

    private static object? ArrayName(Expression expression)
    {
        return expression switch
        {
            _ when FieldOf(expression) is { } field && PrivateArray(field) => Declaration(field),
            LocalReferenceExpression { Local: { IsRef: false } local } when IsArray(local.Type) => (object?)local.Parameter ?? local,
            _ => null,
        };
    }

    private static bool IsArray(IMistType type)
    {
        return Indexability.ArrayElement(Requirement.Unrefined(type)) is not null;
    }

    private static Field Declaration(Field field)
    {
        return field.StorageSource is { } source ? Declaration(source) : field;
    }

    private static Field? FieldOf(Expression expression)
    {
        return expression switch
        {
            FieldReferenceExpression reference => reference.Field,
            MemberAccessExpression { Member: FieldResult result } => result.Field,
            _ => null,
        };
    }

    private static bool Fresh(Expression value)
    {
        return OriginSurvey.Unwrapped(value) is ArrayCreationExpression or ArrayLiteralExpression;
    }

    private static bool Grows(Expression target, Expression value)
    {
        return ThisField(target) is { } field && OriginSurvey.Unwrapped(value) is InvocationExpression { Arguments: [var source] } invocation
            && BorrowedElements.IsRelocation(invocation.Method)
            && ThisField(OriginSurvey.Unwrapped(source)) is { } from
            && ReferenceEquals(Declaration(field), Declaration(from));
    }

    private static Field? ThisField(Expression expression)
    {
        return expression is FieldReferenceExpression or MemberAccessExpression { Receiver: ThisExpression } ? FieldOf(expression) : null;
    }

    // Follow references available only through checked bodies and private slots. An observer may read the array but must never write or expose it.
    private static Use UseOf(object node, object child, Use use)
    {
        return node switch
        {
            ExpressionStatement => Use.Discard,
            AssignmentExpression assignment when use == Use.Discard && ReferenceEquals(child, assignment.Target) => Use.Store,
            AssignmentExpression assignment when use == Use.Discard && Grows(assignment.Target, assignment.Value) => Use.Growth,
            CompoundAssignmentExpression compound when ReferenceEquals(child, compound.Target) || ReferenceEquals(child, compound.TargetRead) => Use.Mutate,
            SwapExpression or ReplaceExpression when child is Expression place && ArrayName(place) is null
                && Exchanges.Written(node).Any(target => ReferenceEquals(child, target)) => Use.Mutate,
            ImplicitConversionExpression { Operator: null } => use,
            InvocationExpression call when use == Use.Growth && BorrowedElements.IsRelocation(call.Method)
                && call.Arguments is [var source] && ReferenceEquals(child, source) => Use.Read,
            MemberAccessExpression access when ReferenceEquals(child, access.Receiver) && SlotReads.IsLength(access) => Use.Read,
            MemberAccessExpression access when ReferenceEquals(child, access.Receiver)
                && use is Use.Store or Use.Mutate => Use.Mutate,
            IndexExpression { Indexer: null, Slice: null } index when ReferenceEquals(child, index.Receiver)
                && !Indexability.IsRange(index.Index.Type) => use is Use.Store or Use.Mutate ? Use.Mutate : Use.Read,
            _ => Use.Value,
        };
    }

    private static object? StopsAt(object node, object child, Use use)
    {
        return node switch
        {
            LocalDeclarationStatement { Local: { IsRef: false, Parameter: null } local } declaration
                when ReferenceEquals(child, declaration.Initializer) && IsArray(local.Type) => local,
            AssignmentExpression assignment when use == Use.Discard && ReferenceEquals(child, assignment.Value) => ArrayName(assignment.Target),
            InvocationExpression { Method.Modifiers.IsStatic: true } call => ParameterAt(call.Method, call.Arguments, child),
            NewExpression creation => ParameterAt(creation.Constructor, creation.Arguments, child),
            _ => null,
        };
    }

    private static Parameter? ParameterAt(Method? method, IReadOnlyList<Expression> arguments, object child)
    {
        var declaration = method?.SourceDeclaration ?? method;
        if(declaration is not { Body: not null } || declaration.ParametersList.Count != arguments.Count)
        {
            return null;
        }

        for(var i = 0; i < arguments.Count; i++)
        {
            if(ReferenceEquals(arguments[i], child) && declaration.ParametersList[i] is { IsFlattened: false } parameter
                && !LendingConvention.PassesLocation(parameter) && IsArray(parameter.Type))
            {
                return parameter;
            }
        }

        return null;
    }

    private static bool ByReference(object node, object child)
    {
        return node switch
        {
            ReturnStatement { IsRef: true } or RefRebindStatement or LocalDeclarationStatement { Local.IsRef: true } => true,
            InvocationExpression call => Lent(call.Arguments, call.Parameters, child),
            NewExpression creation => Lent(creation.Arguments, creation.Constructor?.ParametersList, child),
            MemberAccessExpression { Member: PropertyResult property } access => ReferenceEquals(access.Receiver, child)
                && (property.Property.Modifiers.IsRef || OwnedTypes.IsValueHolder(access.Receiver.Type)),
            ExtensionPropertyAccessExpression access => ReferenceEquals(access.Receiver, child)
                && (access.Property.Modifiers.IsRef || OwnedTypes.IsValueHolder(access.Receiver.Type)),
            MemberAccessExpression { Member: MethodGroupResult } access => ReferenceEquals(access.Receiver, child) && OwnedTypes.IsValueHolder(access.Receiver.Type),
            FunctionReferenceExpression { Receiver: { } receiver } => ReferenceEquals(receiver, child) && OwnedTypes.IsValueHolder(receiver.Type),
            MethodGroupExpression { Receiver: { } receiver } => ReferenceEquals(receiver, child) && OwnedTypes.IsValueHolder(receiver.Type),
            IndexExpression { Indexer: { } indexer } index => ReferenceEquals(index.Receiver, child)
                ? indexer.Modifiers.IsRef || OwnedTypes.IsValueHolder(index.Receiver.Type) : Lent([index.Index], indexer.ParametersList, child),
            ForEachStatement { Variable.IsRef: true } loop => ReferenceEquals(child, loop.Collection),
            _ => false,
        };
    }

    private static bool Lent(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, object child)
    {
        for(var i = 0; parameters is not null && i < arguments.Count && i < parameters.Count; i++)
        {
            if(ReferenceEquals(arguments[i], child) && LendingConvention.PassesLocation(parameters[i]))
            {
                return true;
            }
        }

        return false;
    }

    private enum Use
    {
        Value,
        Discard,
        Read,
        Store,
        Growth,
        Mutate,
    }

    private readonly record struct Site(object? Node, Use Use, bool ByReference, object? Alias);
}