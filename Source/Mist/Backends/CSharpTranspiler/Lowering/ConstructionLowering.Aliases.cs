using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// A plain read of a relevant reference slot passed by value is an alias, which gives the receiving parameter nothing to
/// release (drop-semantics Requirement 6.5). The callee cannot tell it from a value handed over, so the call states it as
/// the argument's construction state. Only parameters of a type some call passes such a read to take that state. The
/// parameters declared <c>T : relevant</c> count as one type, because a method and the implementation or override that
/// answers for it each declare their own.
/// </summary>
internal static partial class ConstructionLowering
{
    private static readonly object OpenParameter = new();

    [ThreadStatic]
    private static HashSet<object>? aliasedTypes;

    [ThreadStatic]
    private static HashSet<object>? lentTypes;

    [ThreadStatic]
    private static Dictionary<Expression, LocalVariable?>? aliasReads;

    [ThreadStatic]
    private static HashSet<Expression>? aliasArguments;

    [ThreadStatic]
    private static HashSet<IMistType>? listCallbackValues;

    public static bool CarriesArgument(IMistType type)
    {
        return Carries(type) || PassesAliases(type) || CarriesListCallbackValue(type) || TracksStackOwner(type);
    }

    private static bool TracksParameter(Parameter parameter)
    {
        return Carries(parameter.Type) || (PassesAliases(parameter.Type) && (!parameter.Modifier.IsRef || AliasKeys(parameter.Type).Any(lentTypes!.Contains)))
            || (!parameter.Modifier.IsRef && CarriesListCallbackValue(parameter.Type));
    }

    private static bool CarriesListCallbackValue(IMistType type)
    {
        return listCallbackValues?.Contains(TypeNameEmitter.Closed(type)) == true;
    }

    public static bool PassesAliases(IMistType type)
    {
        return aliasedTypes is { Count: > 0 } && HoldsReference(type) && AliasKeys(type).Any(aliasedTypes.Contains);
    }

    public static bool CarriesValue(Expression value)
    {
        return Carries(TypeNameEmitter.Closed(value.Type)) || StatesAlias(value);
    }

    public static bool MayHoldAlias(Expression target)
    {
        return target is LocalReferenceExpression { Local: var local } && !Carries(local.Type)
            && (local.Parameter is { } parameter ? TracksParameter(parameter) : PassesAliases(local.Type) && FlagOf(local) is not null);
    }

    /// <summary>
    /// Whether <paramref name="argument"/>, or a selection inside it, may pass an alias, so its state is not simply true.
    /// </summary>
    public static bool StatesAlias(Expression argument)
    {
        return aliasArguments?.Contains(argument) == true && !IsQueryInput(Operands.Unwrapped(argument));
    }

    public static bool StatesArgument(Expression argument)
    {
        return StatesAlias(argument) || IsMarkedElement(Operands.Unwrapped(argument));
    }

    public static bool IsAliasRead(Expression value)
    {
        return aliasReads?.ContainsKey(value) == true && (!IsQueryInput(value) || IsMarkedElement(value));
    }

    public static string? AliasState(Expression value)
    {
        return aliasReads?.GetValueOrDefault(value) is { } parameter ? FlagOf(parameter) : null;
    }

    private static void ResetAliases()
    {
        aliasedTypes = null;
        lentTypes = null;
        aliasReads = null;
        aliasArguments = null;
        listCallbackValues = null;
        queriedLambdas = null;
        markedElements = null;
        renamedElements = null;
        elementReads = null;
        WithinQuery = false;
    }

    private static void DiscoverAliases(ProgramModel.Model.ProgramModel model)
    {
        var views = new Dictionary<LocalVariable, LocalVariable?>(ReferenceEqualityComparer.Instance);
        var passed = new List<(Expression Argument, IMistType Declared, IMistType Closed)>();
        var lent = new List<Parameter>();
        aliasedTypes = new HashSet<object>(ReferenceEqualityComparer.Instance);
        listCallbackValues = new HashSet<IMistType>(ReferenceEqualityComparer.Instance);
        var nodes = EmittedSources.Bodies(model).SelectMany(source => BodyWalker.DescendantsAndSelf(source.Root)).ToList();
        foreach(var node in nodes)
        {
            Viewed(node, views);
            passed.AddRange(PassedByValue(node));
            lent.AddRange(LentParameters(node));
            var lentElement = node switch
            {
                InvocationExpression { Method: { } method, ParameterTypes: [var callback] } => StoredLists.LentCallbackElement(method, callback),
                FunctionReferenceExpression group => StoredLists.LentCallback(group)?.Element,
                _ => null,
            };
            if(lentElement is { } element)
            {
                if(HoldsReference(element))
                {
                    aliasedTypes.UnionWith(AliasKeys(element));
                }
                else
                {
                    _ = listCallbackValues.Add(element);
                }
            }
        }

        foreach(var chained in EmittedSources.Types(model).OfType<ConcreteType>().SelectMany(type => type.ConstructorsList).Select(ChainCalls.Of).OfType<NewExpression>())
        {
            passed.AddRange(PassedByValue(chained));
        }

        lentTypes = new HashSet<object>(ReferenceEqualityComparer.Instance);
        aliasReads = new Dictionary<Expression, LocalVariable?>(ReferenceEqualityComparer.Instance);
        aliasArguments = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        RecordAliases(passed, views, closedOnly: true);
        DiscoverQueries(nodes);
        DiscoverLentElements(nodes);
        DiscoverLentIndexes(nodes);
        passed.AddRange(nodes.OfType<IndexExpression>().SelectMany(IndexedByValue));
        RecordAliases(passed, views, closedOnly: false);
        DiscoverQueryElements(model, nodes);
        lentTypes.UnionWith(lent.Where(parameter => PassesAliases(parameter.Type)).SelectMany(parameter => AliasKeys(parameter.Type)));
    }

    /// <summary>
    /// The first pass, over calls that close every parameter, decides which queries C# may still bind as expression trees.
    /// What an open parameter or an index adds afterwards must not take a tree away.
    /// </summary>
    private static void RecordAliases(
        List<(Expression Argument, IMistType Declared, IMistType Closed)> passed, Dictionary<LocalVariable, LocalVariable?> views, bool closedOnly)
    {
        int previous;
        do
        {
            previous = aliasArguments!.Count + aliasedTypes!.Count;
            foreach(var (argument, declared, closed) in passed)
            {
                if(StatesAlias(argument) || RecordAlias(argument, views))
                {
                    aliasedTypes.UnionWith(AliasKeys(declared).Concat(AliasKeys(closed)).Where(key => !closedOnly || !ReferenceEquals(key, OpenParameter)));
                }
            }
        }
        while(aliasArguments.Count + aliasedTypes.Count != previous);
    }

    private static void DiscoverLentIndexes(IReadOnlyList<object> nodes)
    {
        var queried = queriedLambdas!.SelectMany(BodyWalker.DescendantsAndSelf).OfType<IndexExpression>().Where(LendsQueryInput);
        foreach(var lent in nodes.Select(IndexHandoffs.Repeated).OfType<IndexExpression>().Concat(queried))
        {
            aliasedTypes!.UnionWith(IndexedByValue(lent).SelectMany(index => AliasKeys(index.Declared).Concat(AliasKeys(index.Closed))));
        }
    }

    private static IEnumerable<(Expression Argument, IMistType Declared, IMistType Closed)> IndexedByValue(IndexExpression index)
    {
        if(IndexHandoffs.ParameterOf(index) is { } taken && (index.ParameterType ?? taken.Type) is var closed && (HoldsReference(taken.Type) || HoldsReference(closed)))
        {
            yield return (index.Index, taken.Type, closed);
        }
    }

    private static bool RecordAlias(Expression argument, Dictionary<LocalVariable, LocalVariable?> views)
    {
        var bare = Operands.Unwrapped(argument);
        var found = bare switch
        {
            SwitchExpression choice => choice.Arms.Aggregate(false, (any, arm) => RecordAlias(arm.Result, views) || any),
            CoalesceExpression coalesce => RecordAlias(coalesce.Left, views) | RecordAlias(coalesce.Right, views),
            IndexExpression { Indexer: null or { Modifiers.IsIntrinsic: true } or { DeclaringType.Assembly.Kind: MistAssemblyKind.Ambient } }
                or LocalReferenceExpression { Local.IsIterationVariable: true }
                => PassesAliases(bare.Type) && !HoldsPayload(bare.Type) && aliasReads!.TryAdd(bare, null),
            LocalReferenceExpression { Local.Parameter: { Modifier.IsRef: false } parameter } => PassesAliases(parameter.Type),
            ReplaceExpression { Slot: LocalReferenceExpression { Local: var local } } =>
                (local.Parameter is { Modifier.IsRef: false } || ReferenceEquals(views.GetValueOrDefault(local), local)) && PassesAliases(local.Type),
            LocalReferenceExpression { Local: var local } when views.TryGetValue(local, out var source) =>
                (source is null || PassesAliases(source.Type)) && aliasReads!.TryAdd(bare, source),
            _ => ReadsSlot(bare) && aliasReads!.TryAdd(bare, null),
        };
        if(found)
        {
            _ = aliasArguments!.Add(argument);
            _ = aliasArguments.Add(bare);
        }

        return found;
    }

    private static bool ReadsSlot(Expression value)
    {
        return HoldsReference(value.Type) && value switch
        {
            FieldReferenceExpression or BackingFieldReferenceExpression or MemberAccessExpression { Member: FieldResult } => true,
            PropertyReferenceExpression { Property: var property } => IsAutomatic(property),
            MemberAccessExpression { Member: PropertyResult { Property: var property } } => IsAutomatic(property),
            _ => false,
        };
    }

    private static bool IsAutomatic(Property property)
    {
        return property is { Getter.IsAuto: true, Modifiers.IsRef: false, DeclaringType: ConcreteType };
    }

    public static bool TracksExtension(Method method)
    {
        var declaration = AsyncPromotion.Declaration(method);
        return declaration is { DeclaringBlock.DeclarationNode: not null, Modifiers.IsIntrinsic: false }
            && declaration.ParametersList.Any(parameter => PassesAliases(parameter.Type));
    }

    public static bool HoldsPayload(IMistType type)
    {
        return UnionMembers.Of(TypeNameEmitter.Closed(type))?.Count(member => !OptionalUnion.IsVoid(member)) > 1;
    }

    public static string PayloadOf(IMistType type, string value)
    {
        var closed = TypeNameEmitter.Closed(type);
        return HoldsPayload(closed) ? $"{value}.Payload"
            : HeldUnions.IsFilled(OptionalUnion.InnerType(closed) ?? closed) ? $"{TypeNames.Of(HeldUnions.Runtime)}.Held({value})"
            : value;
    }

    public static bool MayHoldValue(IMistType type)
    {
        var closed = TypeNameEmitter.Closed(type);
        return HasValueArm(closed) || (UnionMembers.Of(closed) is null && !TypeNameEmitter.IsReferenceKind(closed));
    }

    public static bool HasValueArm(IMistType type)
    {
        return UnionMembers.Of(TypeNameEmitter.Closed(type))?.Any(member => !OptionalUnion.IsVoid(member) && !TypeNameEmitter.IsReferenceKind(member)) == true;
    }

    private static bool HoldsReference(IMistType type)
    {
        var closed = TypeNameEmitter.Closed(type);
        return LocalLifetimes.EntersRelevant(closed) && AliasKeys(closed).Any();
    }

    private static IEnumerable<object> AliasKeys(IMistType type)
    {
        return (UnionMembers.Of(type) ?? [type]).Where(member => !OptionalUnion.IsVoid(member)
                && (TypeNameEmitter.IsReferenceKind(member) || LocalLifetimes.EntersOpen(member)))
            .Select(member => LocalLifetimes.EntersOpen(member) ? OpenParameter
                : (object?)PurityJudge.DefinitionOf(member) ?? OwnedTypes.Unwrapped(member));
    }

    private static void Viewed(object node, Dictionary<LocalVariable, LocalVariable?> views)
    {
        switch(node)
        {
            case LambdaExpression lambda:
                foreach(var parameter in lambda.Parameters)
                {
                    views[parameter] = parameter;
                }

                break;

            case IsPatternExpression test:
                View(test.Pattern, Operands.Unwrapped(test.Scrutinee), views);
                break;

            case SwitchExpression choice:
                foreach(var arm in choice.Arms)
                {
                    View(arm.Pattern, Operands.Unwrapped(choice.Scrutinee), views);
                }

                break;
        }
    }

    private static void View(Pattern pattern, Expression subject, Dictionary<LocalVariable, LocalVariable?> views)
    {
        if(pattern.Binding is { } binding && HoldsReference(binding.Type))
        {
            if(ReadsSlot(subject))
            {
                views[binding] = null;
            }
            else if(subject is LocalReferenceExpression { Local: var local })
            {
                if(local.Parameter is { Modifier.IsRef: false })
                {
                    views[binding] = local;
                }
                else if(views.TryGetValue(local, out var source))
                {
                    views[binding] = source;
                }
            }
        }

        if(pattern is ConjunctionPattern conjunction)
        {
            foreach(var operand in conjunction.Operands)
            {
                View(operand, subject, views);
            }
        }
    }

    private static IEnumerable<Parameter> LentParameters(object node)
    {
        return node is InvocationExpression { Parameters: { } parameters } call
            ? call.Arguments.Take(parameters.Count).Where((_, i) => parameters[i].Modifier.IsRef)
                .Select(Operands.Unwrapped).OfType<LocalReferenceExpression>().Select(local => local.Local.Parameter).OfType<Parameter>().Where(parameter => !parameter.Modifier.IsRef)
            : [];
    }

    private static IEnumerable<(Expression Argument, IMistType Declared, IMistType Closed)> PassedByValue(object node)
    {
        if(node is ArrayLiteralExpression literal && HoldsReference(literal.ElementType))
        {
            foreach(var element in literal.Elements)
            {
                yield return (element, literal.ElementType, literal.ElementType);
            }
        }

        var (arguments, parameters, closed) = node switch
        {
            InvocationExpression { Method: { } method } call => (call.Arguments, AsyncPromotion.Declaration(method).ParametersList, call.ParameterTypes),
            InvocationExpression { Receiver.Type: IFunctionType function } call => (call.Arguments, null, function.ParameterTypes),
            NewExpression { Constructor: { } constructor } creation => (creation.Arguments, constructor.ParametersList, creation.ParameterTypes),
            _ => ((IReadOnlyList<Expression>)[], (IReadOnlyList<Parameter>?)null, (IReadOnlyList<IMistType>?)null),
        };
        for(var i = 0; i < arguments.Count && i < (parameters?.Count ?? closed?.Count ?? 0); i++)
        {
            var declared = parameters?[i].Type ?? closed![i];
            var target = closed?.ElementAtOrDefault(i) ?? declared;
            if(parameters?[i].Modifier is not ({ IsRef: true } or { Ownership: OwnershipKind.Borrowed or OwnershipKind.Frozen })
                && (HoldsReference(declared) || HoldsReference(target)))
            {
                yield return (arguments[i], declared, target);
            }
        }
    }
}