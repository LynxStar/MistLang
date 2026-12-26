using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed record UnknownLocationRelay(ConcreteType? Owner, Method Method, IMistType? Closing, IReadOnlyList<LentParameter> Lent, UnknownReturn Returned, string Name)
{
    public IReadOnlySet<int> Exact { get; } = Lent.Where(each => each.IsCollected || (!each.Parameter.Modifier.IsRef && !UnknownEntries.IsObject(each.Viewed)))
        .Select(each => Method.ParametersList.IndexOf(each.Parameter)).ToHashSet();

    public IReadOnlyList<TypeParameter>? Stated { get; init; }

    public IReadOnlyList<TypeParameter> Opened { get; init; } = [];

    public ViewedClass? Behind { get; init; }

    public ExtensionBlock? Block => Method.DeclaringBlock;

    public bool ExtendsOwner => Owner is not null && Block is not null;

    public bool IsSelected { get; init; }

    public bool AsksObject { get; init; }

    public bool Lends(Parameter parameter)
    {
        return Lent.Any(each => ReferenceEquals(each.Parameter, parameter));
    }
}

internal sealed record ViewedClass(ClassType Definition, TypeSubstitution Closing);

/// <param name="Viewed">
/// The parameter's type in the class's own parameters, except that each one the receiver closes with <c>unknown</c> is closed so.
/// Of a <c>params</c> parameter whose arguments the call lists, the type of one of them.
/// </param>
internal sealed record LentParameter(Parameter Parameter, IMistType Viewed, bool IsCollected);

/// <summary>
/// A value or a location passed to a parameter typed by the closing of a receiver closed with <c>unknown</c> is spelled
/// <c>object</c>, and the runtime binder matches an argument that is not <c>dynamic</c> by that static type. The call names
/// a relay that takes <c>object</c> inside the class, where the closing has a name, and casts there. An argument the binder
/// already reads as <c>dynamic</c> is left to it. An async member's location is the cell that stores it. Only a closing that is
/// <c>object</c> itself is lent the caller's own location; for any other the relay lends a typed copy, because a closure
/// may store another type in the location during the call. The copy is stored back only if its bits changed, so a write
/// made to the location meanwhile is lost only to a member that also wrote; until the call ends, a member lent a copy
/// and the location do not see each other's writes, nor do two copies of one location.
/// </summary>
internal static partial class UnknownLocationRelays
{
    [ThreadStatic]
    private static List<UnknownLocationRelay>? current;

    [ThreadStatic]
    private static IReadOnlyDictionary<object, ClassType>? adopters;

    [ThreadStatic]
    private static IReadOnlyList<ClassType>? declared;

    public static IEnumerable<IMistType> Lent => current?.SelectMany(relay => relay.Lent).Select(lent => lent.Parameter.Type)
        .SelectMany(type => TypeParameterOccurrences.In(type).Prepend(type)) ?? [];

    /// <param name="classes">The program's classes, one of which may declare an overload beside the member a call through its base selects.</param>
    public static IDisposable Enter(IEnumerable<object> nodes, IReadOnlyDictionary<object, ClassType>? unqualified = null, IReadOnlyList<ClassType>? classes = null)
    {
        var scope = new Scope(current, adopters, declared);
        adopters = unqualified;
        var relays = new List<UnknownLocationRelay>();
        declared = classes;

        foreach(var node in nodes)
        {
            if(Called(node) is { Method: { } method } call && Relaying(call) is { } lending && Find(relays, lending) is null)
            {
                relays.Add(lending with { Name = IdentifierSpelling.Generated($"__{method.Name}_lent", $"{relays.Count}") });
            }
        }

        if(relays.Exists(relay => relay.Opened.Any(parameter => ClosingWitnesses.IsWitnessed(parameter) && StoredWitness(relay, parameter) is null)))
        {
            ClosingWitnesses.DescribeHidden();
        }

        current = relays;
        return scope;
    }

    private static InvocationExpression? Called(object node)
    {
        return node is ExtensionPropertyAccessExpression property ? ExtensionPropertyCalls.Getter(property) : node as InvocationExpression;
    }

    public static bool Engages(Expression reached)
    {
        return reached is InvocationExpression { Method: not null } call && Relaying(call) is not null;
    }

    public static UnknownLocationRelay? Of(InvocationExpression call)
    {
        return current is { Count: > 0 } relays && Relaying(call) is { } lending ? Find(relays, lending) : null;
    }

    public static void Emit(ConcreteType type, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        foreach(var relay in current?.FindAll(each => ReferenceEquals(each.Owner, type)) ?? [])
        {
            if(relay is { Stated: not null, AsksObject: false })
            {
                TypeEmitter.SeparateMember(writer, ref anyEmitted);
                UnknownClosingRelays.EmitInferred(relay, relay.Stated, writer, diagnostics);
            }
            else if(type is ClassType viewed)
            {
                UnknownClosingRelays.EmitCopies(relay.Method, relay.Closing, viewed, relay.Name, relay.Lent, relay.Returned, writer, diagnostics, ref anyEmitted, relay.Stated);
            }
        }
    }

    public static void Emit(ExtensionBlock block, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var anyEmitted = true;
        foreach(var relay in current?.FindAll(each => ReferenceEquals(each.Block, block) && !each.ExtendsOwner) ?? [])
        {
            TypeEmitter.SeparateMember(writer, ref anyEmitted);
            UnknownClosingRelays.EmitInferred(relay, relay.Stated!, writer, diagnostics);
        }
    }

    internal static IMistType? Closing(ClassType owner, MemberType? declaring)
    {
        return declaring is AbstractType contract
            ? QualifiedAnswers.Reached(owner).First(each => ReferenceEquals(each.Abstract, contract)).Closing : null;
    }

    internal static IMistType Written(IMistType? closing, IMistType type)
    {
        return closing is ConstructedType reached ? TypeSubstitution.ForReceiver(reached).Apply(type, interner: null) : type;
    }

    private static UnknownLocationRelay? Relaying(InvocationExpression call)
    {
        var lending = Lending(call);
        return Inferring(call, lending) ?? lending ?? (IsRivalled(call) ? Lending(call, isRivalled: true) : null);
    }

    private static bool IsRivalled(InvocationExpression call)
    {
        return declared is not null && call is { Receiver: MemberAccessExpression access, Method: { } method }
            && DefaultSlots.ConcreteReceiver(access.Receiver.Type) is ConstructedType { Definition: ClassType viewed } view && UnknownViews.IsClosedWithUnknown(view)
            && declared.Any(type => !ReferenceEquals(type, viewed) && type.MethodsList.Exists(rival => rival.Name == method.Name && ValuePack.AcceptsCount(rival.ParametersList, call.Arguments.Count))
                && Ancestry.SubstitutionTo(type, viewed, interner: null) is not null);
    }

    private static UnknownLocationRelay? Lending(InvocationExpression call, bool isRivalled = false)
    {
        if(call is not { Receiver: MemberAccessExpression access, Method: { DeclaringType: { } declaring } method }
            || method is { IsSupplied: true } or { Modifiers: { IsStatic: true } or { IsClrProjected: true } }
            || DefaultSlots.ConcreteReceiver(access.Receiver.Type) is not ConstructedType { Definition: ClassType viewed } view
            || !UnknownViews.IsClosedWithUnknown(view)
            || (declaring as ClassType ?? (declaring is AbstractType ? viewed : null)) is not { } owner
            || (Reached(call, method) is var reached && reached.Count == 0 && !method.Modifiers.IsRef && !isRivalled)
            || (ConstructionLowering.TracksCall(method)
                && (method.Modifiers.IsRef || GenericReadonlyLoan.ReturnsLoan(method) || method.ParametersList.Exists(BorrowedCarrier.IsReadonly))))
        {
            return null;
        }

        var written = call.DefaultClosing is { } selected ? UnknownClosingRelays.Selected(view, method, selected)?.Closing : Closing(owner, declaring);
        var viewing = call.DefaultClosing is null ? Ancestry.SubstitutionTo(view, declaring, interner: null)
            : written is null ? null : TypeSubstitution.ForReceiver(call.DefaultClosing as ConstructedType);
        var viewedBy = viewing is null ? null : Viewed(owner, view);
        var lent = viewedBy is null ? []
            : reached.Select(parameter => (parameter, Collected: IsCollected(call, parameter) ? ValuePack.ElementOf(parameter) : null))
                .Select(each => new LentParameter(each.parameter, viewedBy.Apply(Written(written, each.Collected ?? each.parameter.Type), interner: null), each.Collected is not null))
                .Where(each => IsReadonlyLoan(each.Parameter, method)
                    || IsRetried(each, method) || IsEntered(Arguments(call, each.Parameter), each, viewing!.Apply(each.Parameter.Type, interner: null), written)).ToList();
        var returned = UnknownReturns.Of(method.Modifiers, call.Type, access.IsConditional, method.ParametersList);
        return (lent.Count == 0 && returned == UnknownReturn.Declared && !isRivalled) || (written is null && call.DefaultClosing is not null) ? null
            : new UnknownLocationRelay(owner, method, written, lent, returned, "");
    }

    internal static TypeSubstitution? Viewed(ClassType owner, ConstructedType view)
    {
        if(Ancestry.SubstitutionTo(view, owner, interner: null) is not { } closing)
        {
            return null;
        }

        var unknown = owner.TypeParametersList.Select(parameter => (Parameter: parameter, Closed: closing.Apply(parameter, interner: null)))
            .Where(each => TypeParameterOccurrences.BearsUnknown(each.Closed)).ToList();
        return TypeSubstitution.ForParameters(unknown.ConvertAll(each => each.Parameter), unknown.ConvertAll(each => each.Closed));
    }

    private static bool IsRetried(LentParameter lent, Method method)
    {
        return ViewedBodies.Takes(lent.Parameter) && UnknownEntries.IsObject(lent.Viewed) && ViewedBodies.Of(method) is not null;
    }

    internal static bool IsEntered(IEnumerable<Expression> arguments, LentParameter lent, IMistType viewed, IMistType? closing)
    {
        var parameter = lent.Parameter;
        var written = Written(closing, parameter.Type);
        if(lent.IsCollected)
        {
            var element = Written(closing, ValuePack.ElementOf(parameter)!);
            var structured = UnknownEntries.HasParts(lent.Viewed, element);
            return (structured || (UnknownEntries.IsObject(lent.Viewed) ? !UnknownEntries.IsObject(element) : !UnknownEntries.IsArray(written)))
                && (!UnknownEntries.IsArray(written) || arguments.Any(structured ? IsTypedByCSharp : IsHeldAsObject));
        }

        if(!parameter.IsFlattened && UnknownEntries.IsObject(viewed))
        {
            return !UnknownEntries.IsObject(written) && (parameter.Modifier.IsRef || arguments.Any(IsHeldAsObject));
        }

        if(BorrowedCarrier.IsReadonly(parameter))
        {
            return UnknownEntries.HasParts(lent.Viewed, written);
        }

        return !parameter.Modifier.IsRef && UnknownEntries.HasParts(lent.Viewed, written)
            && arguments.Any(IsTypedByCSharp) && !(parameter.IsFlattened && arguments.Any(IsArrayOfValues));
    }

    private static IEnumerable<Expression> Arguments(InvocationExpression call, Parameter parameter)
    {
        var parameters = AsyncPromotion.Declaration(call.Method!).ParametersList;
        return call.Arguments.Where((_, i) => ReferenceEquals(parameters.ElementAtOrDefault(ValuePack.SlotOf(parameters, call.Arguments.Count, i)), parameter));
    }

    private static bool IsCollected(InvocationExpression call, Parameter parameter)
    {
        return parameter.IsFlattened && BodyEmitter.Collected(call.Arguments, AsyncPromotion.Declaration(call.Method!).ParametersList, call.ParameterTypes) is not null;
    }

    private static bool IsBuiltByRelay(InvocationExpression call, Parameter parameter)
    {
        return IsCollected(call, parameter) && !UnknownEntries.IsArray(parameter.Type) && !TypeParameterOccurrences.BearsUnknown(parameter.Type);
    }

    private static bool IsArrayOfValues(Expression argument)
    {
        return argument is ImplicitConversionExpression { Operator: null } conversion ? IsArrayOfValues(conversion.Operand) : UnknownEntries.IsArrayOfValues(argument.Type);
    }

    private static bool IsTypedByCSharp(Expression argument)
    {
        return argument switch
        {
            TupleLiteralExpression or LambdaExpression or FunctionReferenceExpression => true,
            ImplicitConversionExpression { Operator: null } conversion => IsTypedByCSharp(conversion.Operand),
            CloneExpression clone => IsTypedByCSharp(clone.Source),
            _ => !BindsAtRunTime(argument),
        };
    }

    private static List<Parameter> Reached(InvocationExpression call, Method method)
    {
        return method.ParametersList.FindAll(parameter => (IsReadonlyLoan(parameter, method) || TypeParameterOccurrences.In(parameter.Type).Any() || IsBuiltByRelay(call, parameter)) && (parameter.Modifier.IsRef
            ? call.DefaultClosing is null && LendsLocation(parameter, method)
            : (!parameter.IsFlattened || ValuePack.ElementOf(parameter) is not null)
                && !LendingConvention.PassesLocation(parameter) && !AsyncLentLocations.TakesCell(method, parameter)));
    }

    private static bool LendsLocation(Parameter parameter, Method method)
    {
        return AsyncLentLocations.TakesCell(method, parameter)
            ? BodyEmitter.AsyncLoanProjection.Of(AsyncPromotion.Declaration(method), parameter) is null
            : BorrowedCarrier.IsReadonly(parameter) || (ArgumentKeywords.For(parameter, method) == "ref " && !BorrowedCarrier.PassesLoan(parameter, method));
    }

    private static bool IsReadonlyLoan(Parameter parameter, Method method)
    {
        return BorrowedCarrier.IsReadonly(parameter) && BorrowedCarrier.PassesLoan(parameter, method);
    }

    private static bool IsHeldAsObject(Expression argument)
    {
        return UnknownEntries.IsObject(argument.Type) && !BindsAtRunTime(argument);
    }

    private static bool BindsAtRunTime(object node)
    {
        return (node is Expression { Type: var type } && TypeParameterOccurrences.BearsUnknown(type) && TypeNameEmitter.Emit(type) == TypeNameEmitter.Dynamic)
            || (node is not (NewExpression or LambdaExpression) && BodyWalker.ChildrenOf(node).Any(BindsAtRunTime));
    }

    private static UnknownLocationRelay? Find(List<UnknownLocationRelay> relays, UnknownLocationRelay lending)
    {
        return relays.Find(relay => ReferenceEquals(relay.Owner, lending.Owner) && ReferenceEquals(relay.Behind?.Definition, lending.Behind?.Definition)
            && relay.Method.Equals(lending.Method) && relay.Returned == lending.Returned && relay.IsSelected == lending.IsSelected && relay.AsksObject == lending.AsksObject
            && (lending.Stated is null ? relay.Stated is null : relay.Stated is not null && relay.Stated.SequenceEqual(lending.Stated) && relay.Opened.SequenceEqual(lending.Opened))
            && (lending.Closing is null ? relay.Closing is null : relay.Closing is not null && ContextKeys.Same(relay.Closing, lending.Closing)) && relay.Lent.Count == lending.Lent.Count
            && relay.Lent.Zip(lending.Lent).All(pair => ReferenceEquals(pair.First.Parameter, pair.Second.Parameter)
                && pair.First.IsCollected == pair.Second.IsCollected && ContextKeys.Same(pair.First.Viewed, pair.Second.Viewed)));
    }

    private sealed class Scope(List<UnknownLocationRelay>? enclosing, IReadOnlyDictionary<object, ClassType>? unqualified, IReadOnlyList<ClassType>? classes) : IDisposable
    {
        public void Dispose()
        {
            declared = classes;
            adopters = unqualified;
            current = enclosing;
        }
    }
}