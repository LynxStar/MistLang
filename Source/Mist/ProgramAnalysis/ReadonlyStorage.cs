using System.Runtime.CompilerServices;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramAnalysis;

internal sealed record ReadonlyHit(MistDiagnostic Descriptor, Expression At, string Name, string? Kind, Field? Field = null)
{
    public void Report(AnalysisContext context, string action, SyntaxNode? use = null)
    {
        var at = use ?? At.Node;
        if(Field is { } field)
        {
            context.Report(
                Descriptor, at, [At],
                new NameValue(field.Name), field.DeclaringType is { } declaring ? DiagnosticSnapshot.Type(declaring, declaring.Name) : new TypeValue("unavailable", "?"));
        }
        else if(Kind is { } kind)
        {
            context.Report(Descriptor, at, [At], new EnumValue(kind), new NameValue(Name), new EnumValue(action));
        }
        else
        {
            context.Report(Descriptor, at, [At], new NameValue(Name), new EnumValue(action));
        }
    }
}

internal static class ReadonlyStorage
{
    private static readonly ConditionalWeakTable<AnalysisContext, HashSet<object>> Deferred = new();

    /// <summary>
    /// Null for a node of a lambda, local function or async block inside a constructor: it can run after construction, so
    /// the constructor's right to initialize readonly fields does not cover it.
    /// </summary>
    public static object? MemberOf(AnalysisContext context, object node)
    {
        var member = context.MemberOf(node);
        return member is Constructor && Deferred.GetValue(context, Collect).Contains(node) ? null : member;
    }

    public static bool Defers(object node)
    {
        return node is LambdaExpression or LocalFunctionStatement or AsyncBlockExpression;
    }

    private static HashSet<object> Collect(AnalysisContext context)
    {
        var nested = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach(var node in context.Nodes.Where(node => Defers(node) && context.MemberOf(node) is Constructor))
        {
            nested.UnionWith(BodyWalker.ChildrenOf(node).SelectMany(BodyWalker.DescendantsAndSelf));
        }

        return nested;
    }

    public static ReadonlyHit? Of(Expression location, object? member, CloneDerivation clones, Func<Method, ThisTier>? level = null,
        bool holdsPart = false, Func<LocalVariable, Expression?>? patternLender = null)
    {
        var current = Operands.Unwrapped(location);
        var whole = !holdsPart;

        while(true)
        {
            if(Hit(current, member, clones, whole ? null : level) is { } hit)
            {
                return hit;
            }

            if(current is MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var receiver }
                && OwnedTypes.IsValueHolder(receiver.Type))
            {
                current = Operands.Unwrapped(receiver);
                whole = false;
                continue;
            }

            if(current is LocalReferenceExpression { Local: var local } && patternLender?.Invoke(local) is { } lender)
            {
                foreach(var source in Operands.Selected(lender))
                {
                    if(Of(source, member, clones, level, holdsPart: !whole, patternLender) is { Field: not null } restricted)
                    {
                        return restricted with { At = location };
                    }
                }
            }

            return null;
        }
    }

    private static bool ChangesReceiver(LocalVariable local, object? member, Func<Method, ThisTier> level)
    {
        return member is Method method && ReferenceEquals(local, PositionDecision.ExtensionReceiver(method)) && level(method) == ThisTier.Borrowed;
    }

    private static ReadonlyHit? Hit(Expression current, object? member, CloneDerivation clones, Func<Method, ThisTier>? partLevel)
    {
        if(PositionDecision.ReadonlyReference(current) is { } through)
        {
            return new ReadonlyHit(ProgramAnalysisDiagnostics.ReadonlyReferenceWritten, current, through, null);
        }

        return current switch
        {
            LocalReferenceExpression { Local: { IsRef: false } local } when PositionDecision.ReadonlyKind(local, member, clones) is { } kind
                && (partLevel is null || !ChangesReceiver(local, member, partLevel))
                => new ReadonlyHit(ProgramAnalysisDiagnostics.ReadonlyVariableReassigned, current, local.Name, kind),
            ThisExpression when !OwnedTypes.IsValue(Requirement.Unrefined(current.Type))
                => new ReadonlyHit(ProgramAnalysisDiagnostics.ReadonlyVariableReassigned, current, "this", "receiver"),
            FieldReferenceExpression { Field: { } field } when IsFixed(field, current, member)
                => new ReadonlyHit(ProgramAnalysisDiagnostics.ReadonlyFieldAssigned, current, field.Name, null, field),
            MemberAccessExpression { Member: FieldResult { Field: { } field } } when IsFixed(field, current, member)
                => new ReadonlyHit(ProgramAnalysisDiagnostics.ReadonlyFieldAssigned, current, field.Name, null, field),
            _ => null,
        };
    }

    public static bool IsFixed(Field field, Expression target, object? member)
    {
        return (field.Modifiers.IsReadonly && !Constructs(field, target, member)) || SetsInReadonlyStruct(field.DeclaringType, target, member);
    }

    public static bool Constructs(Field field, Expression target, object? member)
    {
        if(member is not Constructor { DeclaringType: { } built } constructor || !ReferenceEquals(field.DeclaringType, built))
        {
            return false;
        }

        return field.Modifiers.IsStatic
            ? constructor.Modifiers.IsStatic
            : !constructor.Modifiers.IsStatic && target is FieldReferenceExpression or MemberAccessExpression { Receiver: ThisExpression };
    }

    /// <summary>
    /// A readonly property is set as a readonly field is assigned (readonly-contexts Requirement 5.1). An
    /// <c>init</c> accessor is left to <see cref="AccessorDecision.Write"/>, and a setter that states a promise
    /// of its own in place of <c>readonly</c> (purity Requirement 1.5) is an ordinary setter.
    /// </summary>
    public static bool SetsOutsideConstruction(Property property, Expression target, object? member)
    {
        return (property is { Modifiers.IsReadonly: true, Setter: { IsInit: false } setter }
            && ReadonlyInference.Declared(setter, property.Modifiers).IsReadonly
            && !Constructs(property, target, member))
            || (IsAutomatic(property) && SetsInReadonlyStruct(property.DeclaringType, target, member));
    }

    public static bool IsAutomatic(Property property)
    {
        return property is { Getter.IsAuto: true, Setter: { IsAuto: true, IsInit: false }, Modifiers.IsStatic: false };
    }

    public static bool StoresItsValue(Property property)
    {
        return property is { Setter: { IsInit: false } setter, Modifiers.IsStatic: false }
            && (setter.IsAuto || new object?[] { setter.Body, setter.ExpressionBody }.OfType<object>().SelectMany(BodyWalker.DescendantsAndSelf)
                .SelectMany(Written).Any(target => Operands.Unwrapped(target) is BackingFieldReferenceExpression));
    }

    private static IEnumerable<Expression> Written(object node)
    {
        return node switch
        {
            AssignmentExpression assignment => [assignment.Target],
            CompoundAssignmentExpression compound => [compound.Target],
            _ => Exchanges.Written(node),
        };
    }

    public static bool InheritsReadonly(IMistType? holder, MemberType? declaring)
    {
        return holder is not null && PurityJudge.DefinitionOf(holder) is StructType { IsReadonly: true } inheriting
            && ConformanceAnalyzer.ReceiverChain(inheriting).Skip(1).Any(link => ReferenceEquals(link.Type, declaring));
    }

    private static bool SetsInReadonlyStruct(MemberType? declaring, Expression target, object? member)
    {
        var (holder, isOwn) = target switch
        {
            MemberAccessExpression { Receiver: var receiver } => (receiver.Type, receiver is ThisExpression),
            FieldReferenceExpression or PropertyReferenceExpression => (DeclaringTypeOf(member), true),
            _ => (null, false),
        };

        return InheritsReadonly(holder, declaring) && !(isOwn && member is Constructor);
    }

    private static MemberType? DeclaringTypeOf(object? member)
    {
        return member switch
        {
            Method method => method.DeclaringType,
            Property property => property.DeclaringType,
            Indexer indexer => indexer.DeclaringType,
            _ => null,
        };
    }

    private static bool Constructs(Property property, Expression target, object? member)
    {
        if(member is not Constructor { DeclaringType: { } built } constructor || !ReferenceEquals(property.DeclaringType, built))
        {
            return false;
        }

        return property.Modifiers.IsStatic
            ? constructor.Modifiers.IsStatic
            : !constructor.Modifiers.IsStatic && target is PropertyReferenceExpression or MemberAccessExpression { Receiver: ThisExpression };
    }
}