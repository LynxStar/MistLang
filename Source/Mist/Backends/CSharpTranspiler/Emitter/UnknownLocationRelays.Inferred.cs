using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A type argument that holds <c>unknown</c> is spelled <c>object</c>, a closing the object behind a view does not have. The
/// relay is generic in the method's own parameters and the call writes none, so the runtime binder reads from the object each
/// one a class closes; the rest are stated by an argument typed by them. An interface or an optional view states nothing the
/// binder can count on, because <c>object</c> already serves a covariant closing and an absent value has no type to read.
/// The relay keeps the method's own accessibility, so whatever could call the method can call it and name its types;
/// a default's is written on the type that inherits it. There it calls the member a call on that type reaches, except where C# would
/// have asked the object: through a view or a type parameter it goes through the closing, which the object answers.
/// </summary>
internal static partial class UnknownLocationRelays
{
    private static UnknownLocationRelay? Inferring(InvocationExpression call, UnknownLocationRelay? lending)
    {
        if(call is not { Method: { } called } || AsyncPromotion.Declaration(called) is not { } method
            || Closing(call, called) is not { Declared: { Count: > 0 } declared, Arguments: var arguments }
            || arguments.Count != declared.Count || !arguments.Any(TypeParameterOccurrences.BearsUnknown)
            || method is { IsSupplied: true } or { Modifiers: { IsClrProjected: true } or { IsRef: true } }
            || Declaring(call, method) is not var (owner, closing) || (owner is StructType && !method.Modifiers.IsStatic && AsyncPromotion.EmitsAsync(method))
            || (method.DeclaringBlock is not null && declared.Any(parameter => parameter.IsDependent))
            || (method.DeclaringType is AbstractType && MethodEmitter.HidesParameters(method))
            || UnionSpecialization.Specializes(method) || Monomorph.PacksIn(declared).Count > 0
            || SlotLift.Synthesized(declared).Count > 0 || ConstructionLowering.TracksCall(method) || GenericReadonlyLoan.ReturnsLoan(method))
        {
            return null;
        }

        var viewing = TypeSubstitution.ForParameters(declared, arguments);
        var extended = ViewedReceiver(call, method);
        var behind = extended is null ? null : ClosingAbstract(extended, call, method.DeclaringBlock!);
        var opened = declared.Where((parameter, i) => TypeParameterOccurrences.BearsUnknown(arguments[i])
            && ((extended is not null && (Closes(extended, parameter) || behind?.Closing.Bindings.ContainsKey(parameter) == true))
                || method.ParametersList.Exists(taken => taken is { IsFlattened: false, Modifier.IsRef: false } && Closes(taken.Type, parameter)
                    && DynamicOperands.Spells(viewing.Apply(taken.Type, interner: null))))).ToList();
        if(opened.Count == 0 || HidesBeyondWitness(method, opened))
        {
            return null;
        }

        var viewedBy = TypeSubstitution.ForParameters(opened, opened.ConvertAll(parameter => arguments[declared.IndexOf(parameter)]));
        var lent = Reached(call, method).Select(parameter => (parameter, Collected: IsCollected(call, parameter) ? ValuePack.ElementOf(parameter) : null))
            .Where(each => each.Collected is not null || TypeParameterOccurrences.In(each.parameter.Type).Any(opened.Contains))
            .Select(each => new LentParameter(each.parameter, viewedBy.Apply(Written(closing, each.Collected ?? each.parameter.Type), interner: null), each.Collected is not null))
            .Where(each => IsRetried(each, method) || IsEntered(Arguments(call, each.Parameter), each, viewing.Apply(each.Parameter.Type, interner: null), closing)).ToList();
        if(lending is not null)
        {
            var received = Viewed((ClassType)lending.Owner!, (ConstructedType)DefaultSlots.ConcreteReceiver(((MemberAccessExpression)call.Receiver).Receiver.Type))!;
            lent = [.. lending.Lent.Select(each => each with { Viewed = viewedBy.Apply(each.Viewed, interner: null) }),
                .. lent.Where(each => !lending.Lends(each.Parameter)).Select(each => each with { Viewed = received.Apply(each.Viewed, interner: null) })];
        }

        var isNamed = behind is not null && IsNamedByCarrier(behind.Definition);
        var holder = isNamed ? null : SourceClass(behind);
        return new UnknownLocationRelay(holder ?? owner, method, closing, lent, UnknownReturn.Declared, "")
        {
            Stated = [.. declared.Where(parameter => !opened.Contains(parameter))],
            Opened = opened,
            Behind = isNamed || holder is not null ? behind : null,
            IsSelected = call.DefaultClosing is not null,
            AsksObject = closing is not null && call.Receiver is MemberAccessExpression { Receiver: var asked } && (DynamicOperands.Is(asked) || SlotReads.Receiving(asked.Type) is TypeParameter),
        };
    }

    private static (ConcreteType? Owner, IMistType? Closing)? Declaring(InvocationExpression call, Method method)
    {
        if(method.DeclaringBlock is not null)
        {
            return call.DefaultClosing is null && ExtensionCalls.Carrier(method) is not null ? (null, null) : null;
        }

        if(method.DeclaringType is ConcreteType declaring)
        {
            return call.DefaultClosing is null ? (declaring, null) : null;
        }

        var receiver = call.Receiver is MemberAccessExpression access ? DefaultSlots.ConcreteReceiver(access.Receiver.Type) : adopters?.GetValueOrDefault(call);
        if(method is not { Body: not null, Modifiers.IsStatic: false } || ((receiver as ConstructedType)?.Definition ?? receiver) is not ConcreteType adopter
            || (adopter is StructType && call.Receiver is MemberAccessExpression { Receiver: ThisExpression })
            || ConfinedDefaultRelays.Name(adopter, method, selectedClosing: null) is not null)
        {
            return null;
        }

        var received = TypeSubstitution.ForReceiver(receiver as ConstructedType);
        var closing = QualifiedAnswers.Reached(adopter).FirstOrDefault(each => ReferenceEquals(each.Abstract, method.DeclaringType)
            && (call.DefaultClosing is null || ContextKeys.Same(received.Apply(each.Closing, interner: null), call.DefaultClosing))).Closing;
        return closing is null ? null : (adopter, closing);
    }

    public static IEnumerable<(TypeParameter Taken, TypeParameter Stored)> Forwarded(IEnumerable<object> nodes)
    {
        return nodes.Select(Called).OfType<InvocationExpression>()
            .Select(Relaying).OfType<UnknownLocationRelay>().Where(relay => relay.Method.DeclaringType is not AbstractType)
            .SelectMany(relay => relay.Opened.SelectMany(parameter => Holders(relay, parameter).Select(holder => (parameter, holder.Stored))));
    }

    public static string? StoredWitness(UnknownLocationRelay relay, TypeParameter parameter)
    {
        using var declared = DependentCarrierNames.RenamingParameters(new Dictionary<TypeParameter, string>());
        return Holders(relay, parameter).Where(holder => holder.IsDirect && ClosingWitnesses.IsWitnessed(holder.Stored) && !relay.Lent.Any(lent => lent.Parameter.Name == holder.Name))
            .Select(holder => $"{(relay.ExtendsOwner && holder.Name == relay.Block!.ReceiverParameterName ? "this" : IdentifierSpelling.Of(holder.Name))}.{SlotRoutes.Hidden(holder.Stored)}").FirstOrDefault();
    }

    internal static IEnumerable<string> Hidden(UnknownLocationRelay relay)
    {
        var enclosing = SlotRoutes.HiddenNames(SlotRoutes.Carried(relay.Block?.TypeParametersList ?? []));
        var read = relay.Opened.Where(ClosingWitnesses.IsWitnessed).ToDictionary(SlotRoutes.Hidden, parameter =>
            StoredWitness(relay, parameter) ?? $"{ClosingWitnesses.Of(TypeNameEmitter.Emit(parameter))}.Hidden", StringComparer.Ordinal);
        return enclosing.Concat(MethodEmitter.HiddenParameters(relay.Method).Select(parameter => parameter[(parameter.LastIndexOf(' ') + 1)..]))
            .Select(name => read.GetValueOrDefault(name, name));
    }

    public static string? StatedArguments(UnknownLocationRelay? relay, InvocationExpression call)
    {
        if(relay is not { Stated: { Count: > 0 } stated })
        {
            return null;
        }

        var (declared, arguments) = Closing(call, call.Method!);
        return string.Join(", ", stated.Select(parameter =>
            $"default({Statement(BodyEmitter.EmitTypeArguments([arguments[declared.IndexOf(parameter)]], [parameter]))})!"));
    }

    private static IEnumerable<(string Name, TypeParameter Stored, bool IsDirect)> Holders(UnknownLocationRelay relay, TypeParameter parameter)
    {
        var taken = relay.Method.ParametersList.Where(each => each is { IsFlattened: false, Modifier.IsRef: false }).Select(each => (each.Name, each.Type));
        if(relay.Block is { ResolvedReceiverType: { } receiver } block && !relay.Method.Modifiers.IsStatic)
        {
            taken = taken.Prepend((block.ReceiverParameterName, receiver));
        }

        var kept = relay.Behind is { } behind && behind.Closing.Apply(parameter, interner: null) is TypeParameter own ? new[] { (relay.Block!.ReceiverParameterName, own, true) } : [];
        return kept.Concat(taken.SelectMany(each => Filled(each.Type, parameter).Select(filled => (each.Name, filled, BodyEmitter.Unaliased(each.Type) is ConstructedType { Definition: ClassType direct } closed
            && direct.TypeParametersList.IndexOf(filled) is >= 0 and var place && ReferenceEquals(closed.TypeArguments[place], parameter)))));
    }

    private static IEnumerable<TypeParameter> Filled(IMistType type, TypeParameter parameter)
    {
        return BodyEmitter.Unaliased(type) is ConstructedType { Definition: MemberType definition } closed
            ? definition.TypeParametersList.Zip(closed.TypeArguments).SelectMany(pair => ReferenceEquals(pair.Second, parameter) ? [pair.First] : Filled(pair.Second, parameter)) : [];
    }

    private static bool HidesBeyondWitness(Method method, List<TypeParameter> opened)
    {
        return MethodEmitter.HidesParameters(method) && (method.TypeParametersList.Exists(SlotRoutes.IsValueRouted) || AbstractDispatch.HiddenSlots(method).Count > 0
            || opened.Exists(DefaultConstraintWitness.Constrains) || ConstructorWitnesses.Of(opened).Count > 0
            || ContextKeyWitnesses.Keys(method).Any(key => TypeParameterOccurrences.In(key).Any(opened.Contains)));
    }

    private static IMistType? ViewedReceiver(InvocationExpression call, Method method)
    {
        return method is { Modifiers.IsStatic: false, DeclaringBlock.ResolvedReceiverType: { } extended } && call.Receiver is MemberAccessExpression { Receiver.Type: var type } access
            && (access.IsConditional || OptionalUnion.InnerType(type) is null) && DynamicOperands.Spells(type) ? OptionalUnion.InnerType(extended) ?? extended : null;
    }

    /// <summary>
    /// An object may close an abstract the view's class closes a second time, and then C# infers nothing from the abstract. The relay
    /// takes the class instead, which every object closes once, and reads the abstract's closing in the class's own parameters. A class
    /// the extension's carrier cannot name, being private or copied per closing, holds the relay itself. A sealed class of .NET can hold
    /// none, and the abstract serves there because nothing derives from it.
    /// </summary>
    private static ViewedClass? ClosingAbstract(IMistType extended, InvocationExpression call, ExtensionBlock block)
    {
        if(BodyEmitter.Unaliased(extended) is not ConstructedType { Definition: AbstractType contract } closed
            || contract.TypeParametersList.Exists(parameter => parameter.ClrDeclaresOut || parameter.ClrDeclaresIn)
            || DefaultSlots.ConcreteReceiver(((MemberAccessExpression)call.Receiver).Receiver.Type) is not ConstructedType { Definition: ClassType viewed }
            || QualifiedAnswers.Reached(viewed).Where(each => ReferenceEquals(each.Abstract, contract)).ToList() is not [{ Closing: ConstructedType reached }]
            || !(viewed.Assembly.HasMistSource || viewed.Modifiers.IsSealed || IsNamedByCarrier(viewed)))
        {
            return null;
        }

        var parameters = TypeParameterOccurrences.In(closed).Distinct<TypeParameter>(ReferenceEqualityComparer.Instance).ToList();
        var places = parameters.ConvertAll(parameter => closed.TypeArguments.ToList().FindIndex(argument => ReferenceEquals(argument, parameter)));
        if(places.Contains(-1) || block.TypeParametersList.Count != parameters.Count)
        {
            return null;
        }

        var closing = TypeSubstitution.ForParameters(parameters, places.ConvertAll(place => reached.TypeArguments[place]));
        return ContextKeys.Same(closing.Apply(closed, interner: null), reached) ? new ViewedClass(viewed, closing) : null;
    }

    private static ClassType? SourceClass(ViewedClass? behind)
    {
        return behind?.Definition is { Assembly.HasMistSource: true } viewed ? viewed : null;
    }

    private static bool IsNamedByCarrier(ClassType viewed)
    {
        return !viewed.TypeParametersList.Exists(parameter => parameter.IsDependent || parameter.IsPack) && SlotLift.Synthesized(viewed).Count == 0
            && TypeParameterReach.Around(viewed.DeclaringType).Count == 0 && !UnionSpecialization.Specializes(viewed) && !UnknownClosingRelays.Restricted(viewed);
    }

    private static (List<TypeParameter> Declared, IReadOnlyList<IMistType> Arguments) Closing(InvocationExpression call, Method method)
    {
        var written = (call.Receiver as MemberAccessExpression)?.TypeArguments ?? (call.Receiver as MethodReferenceExpression)?.TypeArguments ?? [];

        if(method is { ClosedBlock: null, DeclaringBlock.TypeParametersList: { Count: > 0 } enclosing })
        {
            return ([.. enclosing, .. method.TypeParametersList], [.. enclosing, .. written]);
        }

        var (arguments, parameters) = ExtensionBlockEmitter.CallTypeArguments(method, written);
        return ([.. parameters ?? method.TypeParametersList], arguments);
    }

    internal static string? StatedParameters(IReadOnlyList<TypeParameter> stated)
    {
        return stated.Count == 0 ? null : string.Join(", ", stated.Select(parameter =>
            $"{Statement($"<{TypeNameEmitter.Emit(parameter)}>")} {IdentifierSpelling.Generated("__stated", parameter.Name)}"));
    }

    private static string Statement(string closing)
    {
        return $"{TypeNames.Of("System.Runtime.CompilerServices.StrongBox")}{closing}";
    }

    private static bool Closes(IMistType type, TypeParameter parameter)
    {
        return BodyEmitter.Unaliased(type) is ConstructedType { Definition: ClassType } closed && Indexability.ArrayElement(closed) is null
            && closed.TypeArguments.Any(argument => ReferenceEquals(argument, parameter) || Closes(argument, parameter));
    }
}