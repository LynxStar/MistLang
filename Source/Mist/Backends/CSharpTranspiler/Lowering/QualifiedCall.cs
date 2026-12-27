using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// A qualified member is emitted twice over: its body as a public member under a generated `__` name,
/// and the C# explicit implementation of its closing as a forwarder to it. A call on the type that only
/// that member answers (explicit-closing-implementations Requirement 7.3) names the public member rather
/// than casting to the closing, which would box a struct and lose what the member writes to it. While a default
/// is restated on a type (<see cref="Restating"/>), a call on <c>this</c> in its body of a slot of an abstract the
/// type splits (<see cref="QualifiedAnswers.Splits"/>) would be ambiguous on the type, so it goes to the closing
/// that default reaches instead: to the qualified member by name, on a struct to the relay of a `with` mapping's
/// member, whose own name an overload or a local of the default could take, or else through a cast to that closing
/// (<see cref="Through"/>), so C# dispatches it there. A declaration emitted once per closing spells a type parameter as
/// its argument, on which C# no longer sees the closing the parameter's constraint names, so a slot read through the
/// parameter is reached the same two ways (Requirement 7.1): on a class through a cast, so that a deriving class still
/// answers, and on a struct by name. A default the struct has no copy of runs in the interface, through a cast.
/// </summary>
internal static class QualifiedCall
{
    [ThreadStatic]
    private static (ConcreteType Type, IMistType Through, bool HasCell)? restating;

    public static IDisposable Restating(ConcreteType type, Method method, IReadOnlyList<ConstructedType> path, bool hasCell = false)
    {
        var previous = restating;
        var through = path.Count > 0 && ReferenceEquals(path[^1].Definition, method.DeclaringType) ? (IMistType)path[^1] : method.DeclaringType!;
        restating = (type, TypeSubstitution.ForPath(receiver: null, path, interner: null).Apply(through, interner: null), hasCell);
        return new Scope(() => restating = previous);
    }

    public static IMistType Receiver(Expression receiver)
    {
        return receiver is ThisExpression && restating is { } scope ? scope.Type : receiver.Type;
    }

    public static bool RestatesOn(Expression? target)
    {
        return restating is not null && OnSelf(target);
    }

    public static bool OnSelf(Expression? target)
    {
        return target is null or ThisExpression;
    }

    public static string? Name(
        IMistType? receiver, object? selected, IMistType? selectedClosing = null, ConcreteType? writer = null, Expression? target = null,
        IReadOnlyList<ConstructedType>? path = null)
    {
        if(target is ThisExpression && restating is null && BodyEmitter.ImplicitWriter is { } author
            && BodyEmitter.ImplicitReceiver is StructType { BaseType: not null } absorbing && !ReferenceEquals(absorbing, author))
        {
            return Name(absorbing, selected, selectedClosing, author);
        }

        if(ConfinedDefaultRelays.Name(receiver, selected, selectedClosing) is { } relay)
        {
            return relay;
        }

        if(OnSelf(target) && KeptDefaultName(selected, selectedClosing, target is null ? writer : BodyEmitter.ImplicitWriter) is { } kept)
        {
            return kept;
        }

        if(selectedClosing is not null)
        {
            return SelectedQualified(receiver, selected, selectedClosing, writer)
                ?? CopyName(StructRestatement(receiver, selected, selectedClosing))
                ?? UnknownClosingRelays.Name(receiver, selected, selectedClosing)
                ?? OvertakenDefaults.Name(receiver, selected, selectedClosing);
        }

        if(AbstractDispatch.RouteName(selected as Method, target) is not null)
        {
            return null;
        }

        if(InCopy(receiver, selected, path) is { Type: StructType } copied)
        {
            return copied.Restated ?? copied.Answer switch
            {
                { Qualified: true } qualified => CallName(qualified.Member, receiver),
                { Mapping: not null, Member: Method mapped } => OverloadNames.Spelled(mapped),
                { Mapping: not null, Member: Property mapped } => IdentifierSpelling.Of(mapped.Name),
                { } => CopyName(StructRestatement(TypeNameEmitter.Closed(receiver!), selected, copied.Closing)),
                _ => OverloadNames.Of(selected is Method slot ? Plain((StructType)copied.Type, slot, copied.Substitution) : null),
            };
        }

        if(Within(receiver, selected, OnSelf(target)) is { } within)
        {
            return within switch
            {
                { Qualified: true } => CallName(within.Member, receiver),
                { Member: Method { DeclaringType: not AbstractType } } => MappedName(within),
                { Member: Property { DeclaringType: not AbstractType } mapped } => IdentifierSpelling.Of(mapped.Name),
                _ => CopyName(StructRestatement(receiver, within.Member, within.Closing)),
            };
        }

        if(BehindOverload(receiver, selected as Method, target) is not null)
        {
            return null;
        }

        if(ReachedClosing(receiver, selected, OnSelf(target)) is { } reached && QualifiedAnswers.YieldsToPlainMember(EmissionFlow.Graphs.Clones, restating!.Value.Type, reached, selected!))
        {
            return PlainName(receiver, selected);
        }

        if(CallReceiver(receiver, selected) is not { } type)
        {
            return null;
        }

        var emitted = target is ThisExpression && restating is null ? BodyEmitter.ImplicitReceiver ?? type : type;

        return QualifiedAnswers.Call(EmissionFlow.Graphs.Clones, type, selected, writer: writer) is [var only]
            ? only switch
            {
                { Qualified: true } => CallName(only.Member, type),
                { Member: Method { DeclaringType: ConcreteType } mapped } when IsDerived(type) => Written(type, writer, selected) ?? OverloadNames.Spelled(mapped),
                { Member: Property { DeclaringType: ConcreteType } mapped } when IsDerived(type) => Written(type, writer, selected) ?? IdentifierSpelling.Of(mapped.Name),
                _ => InheritedDefaultName(emitted, selected),
            }
            : InheritedDefaultName(emitted, selected) ?? PlainName(receiver, selected);
    }

    public static string? PlainName(IMistType? receiver, object? selected)
    {
        if(selected is not Method method || AbstractDispatch.Dispatched(method) || RestatedReach(receiver, selected) is not { Substitution: { } substitution })
        {
            return null;
        }

        var plain = Plain(restating!.Value.Type, method, substitution);
        return OverloadNames.Of(plain)
            ?? (plain is { DeclaringType: ConcreteType } && OverloadNames.Of(method) is not null ? OverloadNames.Spelled(plain) : null);
    }

    private static Method? Plain(ConcreteType type, Method slot, TypeSubstitution substitution)
    {
        return ConformanceAnswers.Method(EmissionFlow.Graphs.Clones, slot.SourceDeclaration ?? slot, substitution, ConformanceAnalyzer.Fillers(type).ToList(), mappings: null, interner: null)?.Member;
    }

    /// <summary>
    /// The member of the type's own that <see cref="Name"/> spells for a call on <c>this</c>, in a default restated for the
    /// closing <paramref name="through"/> or, without one, in a body of the type itself.
    /// </summary>
    public static Method? Answering(ConcreteType type, Method selected, IMistType? through)
    {
        var previous = restating;
        restating = through is null ? null : (type, through, HasCell: false);
        using var scope = new Scope(() => restating = previous);
        return Answering(type, selected);
    }

    public static Method? Answering(ConcreteType type, Method selected)
    {
        if(Within(type, selected, onSelf: true) is { } within)
        {
            return within.Member as Method;
        }

        return (ReachedClosing(type, selected, onSelf: true) is { } reached && QualifiedAnswers.YieldsToPlainMember(EmissionFlow.Graphs.Clones, type, reached, selected))
            || QualifiedAnswers.Call(EmissionFlow.Graphs.Clones, type, selected) is not [{ Qualified: true, Member: Method answer }] ? null : answer;
    }

    public static object? RestatedAnswer(object? selected, ConcreteType? type = null)
    {
        if(restating is not { } scope || (type is not null && !ReferenceEquals(type, scope.Type)) || RestatedReach(scope.Type, selected) is not { } reach)
        {
            return null;
        }

        var answer = Within(scope.Type, selected, onSelf: true) is { } within ? within.Member
            : ReachedClosing(scope.Type, selected, onSelf: true) is null && QualifiedAnswers.Call(EmissionFlow.Graphs.Clones, scope.Type, selected) is [var only] && (only.Qualified || IsDerived(scope.Type)) ? only.Member
            : selected is Method slot ? Plain(scope.Type, slot, reach.Substitution) : null;
        return answer is Method { DeclaringType: ConcreteType } or Property { DeclaringType: ConcreteType } ? answer : null;
    }

    public static bool RunsPromoted(Method? selected, Expression? target)
    {
        if(AsyncPromotion.IsPromoted(selected))
        {
            return true;
        }

        if(!RestatesOn(target) || RestatedAnswer(selected) is not Method { ImplementedClosing: null } own || !AsyncPromotion.IsPromoted(own))
        {
            return false;
        }

        var type = restating!.Value.Type;

        // A relay, a dispatcher and the closing's own slot each complete the member themselves.
        return ReferenceEquals(Callee(selected, target, selectedClosing: null), own)
            || (AbstractDispatch.RouteName(selected, target) is null && Through(type, selected, target) is null
                && Name(type, selected, target: target) is var name && (name is null || !InheritedDefaultBridges.IsRelay(name)));
    }

    /// <summary>
    /// The method whose hidden witnesses a call supplies, with the receiver that closes it. A restated default's call on
    /// <c>this</c> by name runs the type's own answer, which may require less than its slot promises.
    /// </summary>
    public static (Method Method, IMistType? Receiver) Witnessed(Method selected, Expression? target, IMistType? selectedClosing, IMistType? receiver)
    {
        return selected.TypeParametersList.Count > 0 && RestatesOn(target) && RestatedAnswer(selected) is Method own
            && !Witnesses(selected).SequenceEqual(Witnesses(own))
            && NamesAnswer(selected, target, selectedClosing) ? (own, restating!.Value.Type) : (selected, receiver);
    }

    private static IEnumerable<(bool Default, int Factories)> Witnesses(Method method)
    {
        return method.TypeParametersList.Select(parameter => (DefaultConstraintWitness.Constrains(parameter), ConstructorWitnesses.Of([parameter]).Count));
    }

    private static bool NamesAnswer(Method selected, Expression? target, IMistType? selectedClosing)
    {
        var type = restating!.Value.Type;
        return AbstractDispatch.RouteName(selected, target) is null && Through(type, selected, target) is null
            && ThroughSelectedDefault(type, selected, selectedClosing, target: target) is null
            && Name(type, selected, selectedClosing, target: target) is var name && (name is null || !InheritedDefaultBridges.IsRelay(name));
    }

    public static Method? StorageAnswer(Method? selected, IMistType? selectedClosing)
    {
        return RestatedAnswer(selected) is Method own ? (own.ImplementedClosing is not null && AsyncPromotion.IsPromoted(own) ? null : own)
            : (restating is { Type: StructType structure } && selected is not null ? StoredDefaults.Called(structure, selected, selectedClosing) : null);
    }

    public static bool Restates(IMistType closing)
    {
        return restating is { } scope && ContextKeys.Same(scope.Through, closing);
    }

    public static Method? Callee(InvocationExpression call)
    {
        return Callee(call.Method, Operands.ReceiverOf(call), call.DefaultClosing);
    }

    public static Method? Callee(Method? selected, Expression? target, IMistType? selectedClosing, IMistType? enclosing = null)
    {
        if(RestatesOn(target))
        {
            return (restating!.Value.HasCell || ReceiverSpelling.HasCell) && StorageAnswer(selected, selectedClosing) is { } own && AsyncStructReceiver.AcceptsStorage(own) ? own : selected;
        }

        if(QualifiedAnswers.SlotOwner(selected) is null
            || (target?.Type ?? enclosing ?? BodyEmitter.ImplicitReceiver) is not { } held)
        {
            return selected;
        }

        var receiver = OptionalUnion.InnerType(held) ?? held;
        var writer = target is null ? BodyEmitter.ImplicitWriter : null;
        var answer = Definition(receiver) is not StructType ? null
            : selectedClosing is not null ? QualifiedAnswers.At(EmissionFlow.Graphs.Clones, receiver, selectedClosing, selected!, writer)
            : QualifiedAnswers.Call(EmissionFlow.Graphs.Clones, receiver, selected, writer: writer) is [var only] ? only : null;
        return answer is { Qualified: true, Member: Method qualified } && AsyncStructReceiver.NeedsCell(qualified) && !AsyncPromotion.IsPromoted(qualified) ? qualified
            : answer is null or { Member: Method { DeclaringType: AbstractType } } ? StoredDefaults.Called(receiver, selected!, selectedClosing) ?? selected
            : selected;
    }

    public static bool KeepsDefault(Method selected)
    {
        return KeptDefaultName(selected, selectedClosing: null, BodyEmitter.ImplicitWriter) is not null;
    }

    private static string? KeptDefaultName(object? selected, IMistType? selectedClosing, ConcreteType? writer)
    {
        if(restating is not null || writer is not StructType || QualifiedAnswers.SlotOwner(selected) is null || selected is not Method method
            || BodyEmitter.ImplicitReceiver is not StructType { BaseType: not null } derived || ReferenceEquals(derived, writer))
        {
            return null;
        }

        var (_, _, chain) = ConformanceAnalyzer.ReceiverChain(derived).FirstOrDefault(link => ReferenceEquals(link.Type, writer));
        var slot = method.SourceDeclaration ?? method;
        var copies = chain is null ? [] : DefaultMemberDuplication.For(derived, derived.MethodsList).FindAll(entry => ReferenceEquals(entry.Method, slot)
            && entry is { Explicit: false, RoutedClosing: false, NeedsAsyncStorage: false }
            && (selectedClosing is null || ContextKeys.Same(chain.Apply(selectedClosing, interner: null), entry.Closing)));
        var kept = copies.Find(entry => entry.CalledFrom?.Contains(writer) == true)
            ?? copies.Find(entry => entry.CalledFrom is null && DefaultMemberDuplication.AnswersByDefault(writer, chain!, entry.Closing, slot));
        return kept?.GeneratedName ?? (kept is not null && InheritedDefaultName(writer, slot) is not null ? OverloadNames.Of(slot) ?? slot.Name : null);
    }

    private static string? InheritedDefaultName(IMistType receiver, object? selected)
    {
        return QualifiedAnswers.SlotOwner(selected) is not null && selected is Method method
            && (method.SourceDeclaration ?? method) is { Body: not null } slot && Definition(receiver) is StructType derived
            && DefaultMemberDuplication.For(derived, derived.MethodsList).FindAll(entry => ReferenceEquals(entry.Method, slot) && entry is { Explicit: false, YieldsByName: false }
                && (restating is null || entry.CalledFrom is null)) is { Count: > 0 } copies
            && (copies.FindAll(entry => entry.CalledFrom is null) is { Count: > 0 } answering ? answering : copies) is [var only]
            && (RestatedReach(receiver, selected) is not { Closing: { } reached } || ContextKeys.Same(only.Closing, reached))
            ? only.GeneratedName : null;
    }

    private static string? Written(IMistType receiver, ConcreteType? writer, object? selected)
    {
        return writer is null || ReferenceEquals(Definition(receiver), writer) ? null : Name(writer, selected);
    }

    private static bool IsDerived(IMistType receiver)
    {
        return Definition(receiver) is ConcreteType { BaseType: not null };
    }

    private static IMistType Definition(IMistType receiver)
    {
        var concrete = DefaultSlots.ConcreteReceiver(receiver);
        return (concrete as ConstructedType)?.Definition ?? concrete;
    }

    private static IMistType? CallReceiver(IMistType? receiver, object? selected)
    {
        if(receiver is null || (OptionalUnion.InnerType(receiver) ?? receiver) is not TypeParameter)
        {
            return receiver;
        }

        // C# dispatches through a bound that reaches the abstract, so an argument deriving from the class keeps its own answer.
        var dispatched = AbstractDispatch.Bounds(receiver).Where(bound => (bound is ConstructedType constructed ? constructed.Definition : bound) is AbstractType);

        return ConformanceAnalyzer.ReachedTypes(dispatched, interner: null, conformer: null)
            .Any(each => ReferenceEquals(each.Abstract, QualifiedAnswers.SlotOwner(selected)))
            ? null : DefaultSlots.ConcreteReceiver(receiver);
    }

    public static bool IsConstrainedInCopy(IMistType? receiver, object? selected)
    {
        return InCopy(receiver, selected) is not null;
    }

    public static IMistType? ThroughConstraint(IMistType? receiver, object? selected, IReadOnlyList<ConstructedType>? path = null)
    {
        return InCopy(receiver, selected, path) is { Type: var type, Closing: var closing } copied
            && (type is not StructType || copied.Hidden
                || (copied is { Restated: null, Answer: { Qualified: false, Mapping: null } } && StructRestatement(TypeNameEmitter.Closed(receiver!), selected, closing) is null))
            ? Spelled(closing, type, TypeNameEmitter.Closed(OptionalUnion.InnerType(receiver!) ?? receiver!)) : null;
    }

    public static string? NamedInCopy(Expression receiver, Method selected, IReadOnlyList<ConstructedType> path)
    {
        return InCopy(Receiver(receiver), selected, path) is { Type: StructType } && ThroughConstraint(Receiver(receiver), selected, path) is null
            ? Name(Receiver(receiver), selected, target: receiver, path: path) : null;
    }

    public static IMistType Spelled(IMistType closing, MemberType type, IMistType receiver)
    {
        return SlotLift.Base(closing, type) is { } filled ? TypeSubstitution.ForReceiver(receiver as ConstructedType).Apply(filled, interner: null) : closing;
    }

    public static bool AnyPropertyConstrainedInCopy()
    {
        var parameters = new List<TypeParameter>();
        for(var instance = UnionSpecialization.Current(); instance is not null; instance = instance.Enclosing)
        {
            parameters.AddRange((instance.Definition as MemberType)?.TypeParametersList ?? []);
        }

        if(UnionSpecialization.CurrentMethod() is { } copy)
        {
            parameters.AddRange(copy.Method.TypeParametersList);
            parameters.AddRange(copy.Answer?.TypeParametersList ?? []);
        }

        return parameters.Exists(parameter => ConformanceAnalyzer.ReachedTypes(ConstrainingAbstracts(parameter), interner: null, conformer: null)
            .Any(each => each.Abstract.PropertiesList.Exists(property => IsConstrainedInCopy(parameter, property))));
    }

    private static IEnumerable<IMistType> ConstrainingAbstracts(TypeParameter parameter)
    {
        return AbstractDispatch.Bounds(parameter).Where(bound => (bound is ConstructedType written ? written.Definition : bound) is AbstractType);
    }

    private static Constrained? InCopy(IMistType? receiver, object? selected, IReadOnlyList<ConstructedType>? path = null)
    {
        if(receiver is null || QualifiedAnswers.SlotOwner(selected) is not { } owner || (OptionalUnion.InnerType(receiver) ?? receiver) is not TypeParameter parameter)
        {
            return null;
        }

        var closed = TypeNameEmitter.Closed(parameter);
        var definition = closed is ConstructedType constructed ? constructed.Definition : closed;
        if(definition is not (ConcreteType or AbstractType))
        {
            return null;
        }

        if(Named(parameter, owner, path) is not { } only)
        {
            return null;
        }

        if(definition is AbstractType contract)
        {
            var inherited = ConformanceAnalyzer.ReachedTypes([closed], interner: null, conformer: null).ToList();
            var (asked, _, through) = inherited.Find(each => ContextKeys.Same(each.Type, only));
            return asked is not null && inherited.Exists(each => !ContextKeys.Same(each.Type, only) && Rivals(each.Abstract, owner, selected!))
                ? new Constrained(contract, asked, through, Answer: null) : null;
        }

        var type = (ConcreteType)definition;
        if(QualifiedAnswers.Reached(closed).FirstOrDefault(each => ContextKeys.Same(each.Closing, only)) is not { Closing: { } reached } found)
        {
            return null;
        }

        var answer = QualifiedAnswers.At(EmissionFlow.Graphs.Clones, closed, reached, selected!);
        if(answer is { Qualified: true } or { Mapping: not null } || (QualifiedAnswers.Splits(type, owner) && !(type is StructType && SlotOptionals.Copies(owner))))
        {
            return new Constrained(type, reached, found.Substitution, answer);
        }

        return RestatedInCopy(type, closed, found.Substitution, reached, answer)
            ?? (selected is Method renamed && OverloadNames.Of(renamed) is { } distinct && Plain(type, renamed, found.Substitution) is { DeclaringType: ConcreteType } own
                && OverloadNames.Of(own) != distinct ? new Constrained(type, reached, found.Substitution, answer, OverloadNames.Spelled(own)) : null)
            ?? (DefaultSlots.CompetingClosings(EmissionFlow.Graphs.Clones, closed, selected).Count > 1 ? new Constrained(type, reached, found.Substitution, answer) : null);
    }

    public static IMistType? Named(TypeParameter parameter, AbstractType owner, IReadOnlyList<ConstructedType>? path)
    {
        var named = ConformanceAnalyzer.ReachedTypes(ConstrainingAbstracts(parameter), interner: null, conformer: null).Where(each => ReferenceEquals(each.Abstract, owner))
            .Select(each => TypeNameEmitter.Closed(each.Type)).DistinctBy(closing => closing.FullyQualifiedName, StringComparer.Ordinal).ToList();

        if(named.Count > 1 && path is { Count: > 0 } && ReferenceEquals(path[^1].Definition, owner))
        {
            var taken = TypeNameEmitter.Closed(TypeSubstitution.ForPath(receiver: null, path, interner: null).Apply(path[^1], interner: null));
            _ = named.RemoveAll(closing => !ContextKeys.Same(closing, taken));
        }

        return named is [var only] ? only : null;
    }

    public static (IMistType Closing, TypeSubstitution Substitution)? ClosingInCopy(
        TypeParameter parameter, IMistType closed, AbstractType owner, IReadOnlyList<ConstructedType> path)
    {
        return Named(parameter, owner, path) is { } only
            && QualifiedAnswers.Reached(closed).FirstOrDefault(each => ContextKeys.Same(each.Closing, only)) is { Closing: { } reached } found
            ? (reached, found.Substitution) : null;
    }

    private static Constrained? RestatedInCopy(
        ConcreteType type, IMistType closed, TypeSubstitution substitution, IMistType reached, QualifiedAnswers.ClosingAnswer? answer)
    {
        if(answer is not { Member: Method { DeclaringType: AbstractType, Body: not null } slot } || AbstractDispatch.Dispatched(slot)
            || Plain(type, slot, substitution) is { DeclaringType: not AbstractType })
        {
            return null;
        }

        var restated = ConformanceAnalyzer.ReceiverChain(closed).Take(type is StructType ? 1 : int.MaxValue)
            .Select(link => Restatement(link.Type, link.Substitution, slot, reached, selfRun: true)).FirstOrDefault(entry => entry is not null);
        return restated switch
        {
            { GeneratedName: { } name } when restated.SelfName is not null || restated.AnswersClosing || ReceiverDefaults.RunOn(type, slot, restated.Closing) => new Constrained(type, reached, substitution, answer, name),
            null when type is StructType structure && AbstractDispatch.SharedRoute(structure, slot, reached) is { } route => new Constrained(type, reached, substitution, answer, route),
            null or { GeneratedName: not null } or { NeedsAsyncStorage: true } => new Constrained(type, reached, substitution, answer, Hidden: true),
            _ => null,
        };
    }

    private static bool Rivals(AbstractType inherited, AbstractType owner, object selected)
    {
        var name = selected is Method method ? method.Name : ((Property)selected).Name;

        // Every closing of a value-routed abstract is one C# interface, which cannot be its own rival.
        return ReferenceEquals(inherited, owner) ? AbstractClosingEmitter.Slots(owner).Count == 0
            : inherited.MethodsList.Exists(member => !member.Modifiers.IsStatic && member.Name == name)
                || inherited.PropertiesList.Exists(member => !member.Modifiers.IsStatic && member.Name == name);
    }

    public static IMistType? Through(IMistType? receiver, Method? selected, Expression? target = null, IReadOnlyList<ConstructedType>? path = null)
    {
        if(ThroughConstraint(receiver, selected, path) is { } constraint)
        {
            return constraint;
        }

        if(BehindOverload(receiver, selected, target) is { } hidden)
        {
            return hidden;
        }

        if(restating is null && ErasedAnswers.Closing(receiver, selected) is { } erased)
        {
            return erased;
        }

        return Within(receiver, selected, OnSelf(target), throughDefault: true) is { Qualified: false, Member: Method answering } within
            && restating is { } scope
            && (answering.DeclaringType is AbstractType || MappedName(within) is null)
            && (scope.Type is not StructType || DefaultMemberDuplication.ClosingCallName(selected, receiver) is null)
            && StructRestatement(receiver, within.Member, within.Closing) is not { NeedsAsyncStorage: false }
            ? SlotLift.Base(within.Closing, scope.Type) ?? within.Closing : null;
    }

    /// <summary>
    /// The closing a class's copy of a default calls its own slot through, where a nearer method that only its constraints
    /// set apart hides the filler. C# would bind the slot's name on the class to that method.
    /// </summary>
    private static IMistType? BehindOverload(IMistType? receiver, Method? selected, Expression? target)
    {
        if(!OnSelf(target) || restating is not { Type: ClassType type } || RestatedReach(receiver, selected) is not var (closing, substitution))
        {
            return null;
        }

        var slot = selected!.SourceDeclaration ?? selected;
        return Plain(type, slot, substitution) is { DeclaringType: ConcreteType } filler
            && (OverloadNames.Of(filler) is null || ConformanceAnswers.Mapped(type, closing, slot, substitution, filler, interner: null) is not null)
            && ConformanceAnalyzer.ReceiverChain(type).TakeWhile(link => !ReferenceEquals(link.Type, filler.DeclaringType)).Any(link =>
                link.Type.MethodsList.Exists(nearer => nearer.Name == slot.Name && InheritedConditions.SetApart(nearer, filler)
                    && SlotSignatures.Answers(EmissionFlow.Graphs.Clones, slot, nearer, substitution, link.Substitution, interner: null)))
            ? SlotLift.Base(closing, type) ?? closing : null;
    }

    private static string? MappedName(QualifiedAnswers.ClosingAnswer answer)
    {
        return restating is not { Type: StructType type } ? null
            : InheritedDefaultBridges.Relay(type, answer.Mapping) ?? (type.BaseType is null && !ReceiverSpelling.HasCell ? null : OverloadNames.Spelled((Method)answer.Member));
    }

    public static IMistType? ThroughSelectedDefault(IMistType? receiver, Method? method, IMistType? closing, ConcreteType? writer = null, Expression? target = null)
    {
        if(closing is null || receiver is null)
        {
            return closing;
        }

        return KeptDefaultName(method, closing, target is null ? writer : OnSelf(target) ? BodyEmitter.ImplicitWriter : null) is not null
            || SelectedQualified(receiver, method, closing, writer) is not null || UsesStructRestatement(receiver, method, closing)
            || UnknownClosingRelays.Name(receiver, method, closing) is not null
            ? null : closing;
    }

    private static bool UsesStructRestatement(IMistType? receiver, Method? method, IMistType closing)
    {
        var restatement = StructRestatement(receiver, method, closing);
        if(restatement is { NeedsAsyncStorage: true })
        {
            EmissionDiagnostics.RefuseStructDefault(restatement.Method);
            return false;
        }

        return restatement is not null;
    }

    private static string? CopyName(RestatedDefault? copy)
    {
        return copy is { RoutedClosing: true } ? AbstractDispatch.ClosingRestatedName(copy.Method, copy.Closing) : copy?.GeneratedName;
    }

    public static bool Restates(StructType structure, Method slot, IMistType closing)
    {
        return StructRestatement(structure, slot, closing) is { NeedsAsyncStorage: false };
    }

    private static RestatedDefault? StructRestatement(IMistType? receiver, object? selected, IMistType closing)
    {
        if(receiver is null || selected is not Method method)
        {
            return null;
        }

        var concrete = DefaultSlots.ConcreteReceiver(receiver);
        var construction = concrete as ConstructedType;
        if((construction?.Definition ?? concrete) is not StructType structure)
        {
            return null;
        }

        return Restatement(structure, TypeSubstitution.ForReceiver(construction), method, closing);
    }

    private static RestatedDefault? Restatement(ConcreteType type, TypeSubstitution substitution, Method method, IMistType closing, bool selfRun = false)
    {
        return DefaultMemberDuplication.For(type, type.MethodsList).Find(entry =>
            (!entry.Explicit || (selfRun && entry.SelfName is not null)) && entry.CalledFrom is null && ReferenceEquals(entry.Method, method) && ContextKeys.Same(substitution.Apply(entry.Closing, interner: null), closing));
    }

    private static string? SelectedQualified(IMistType? receiver, object? selected, IMistType closing, ConcreteType? writer)
    {
        return receiver is not null && selected is not null
            && QualifiedAnswers.At(EmissionFlow.Graphs.Clones, DefaultSlots.ConcreteReceiver(receiver), closing, selected, writer) is { Qualified: true } answer
            ? CallName(answer.Member, receiver) : null;
    }

    private static QualifiedAnswers.ClosingAnswer? Within(IMistType? receiver, object? selected, bool onSelf, bool throughDefault = false)
    {
        return ReachedClosing(receiver, selected, onSelf, throughDefault) is { } closing ? QualifiedAnswers.At(EmissionFlow.Graphs.Clones, restating!.Value.Type, closing, selected!) : null;
    }

    private static (IMistType Closing, TypeSubstitution Substitution)? RestatedReach(IMistType? receiver, object? selected)
    {
        var start = receiver is null ? null : OptionalUnion.InnerType(receiver) ?? receiver;

        if(restating is not { } scope || start is null || !ReferenceEquals(start is ConstructedType constructed ? constructed.Definition : start, scope.Type)
            || QualifiedAnswers.SlotOwner(selected) is not { } abstractType)
        {
            return null;
        }

        var (closing, _, substitution) = ConformanceAnalyzer.ReachedTypes([scope.Through], interner: null, scope.Type).FirstOrDefault(each => ReferenceEquals(each.Abstract, abstractType));
        return closing is null ? null : (closing, substitution);
    }

    private static IMistType? ReachedClosing(IMistType? receiver, object? selected, bool onSelf, bool throughDefault = false)
    {
        if(RestatedReach(receiver, selected) is not var (closing, substitution))
        {
            return null;
        }

        var type = restating!.Value.Type;

        // A subclass can reimplement this closing after the restated body is emitted.
        var dispatchesDefault = throughDefault && selected is Method method && (method.SourceDeclaration ?? method).Body is not null
            && (type is ClassType || (AbstractDispatch.Dispatched(method) && QualifiedAnswers.At(EmissionFlow.Graphs.Clones, type, closing, method) is { Member: Method { DeclaringType: AbstractType } }
                && Plain(type, method, substitution) is null or { DeclaringType: AbstractType }));

        return dispatchesDefault || QualifiedAnswers.Splits(type, QualifiedAnswers.SlotOwner(selected)!)
            || DefaultSlots.CompetingClosings(EmissionFlow.Graphs.Clones, OptionalUnion.InnerType(receiver!) ?? receiver!, selected).Count > 1
            || (QualifiedAnswers.At(EmissionFlow.Graphs.Clones, type, closing, selected!) is { Mapping: not null } answer
                && (QualifiedAnswers.AnsweredByWith(type, closing) || OnlyMapped(type, answer, selected, substitution, onSelf))) ? closing : null;
    }

    private static bool OnlyMapped(ConcreteType type, QualifiedAnswers.ClosingAnswer? answer, object? selected, TypeSubstitution substitution, bool onSelf)
    {
        if(answer is not { Qualified: false, Member: Method { DeclaringType: not AbstractType } or Property { DeclaringType: not AbstractType } }
            || (!onSelf && type is not StructType))
        {
            return false;
        }

        object? plain = selected is Method slot ? Plain(type, slot, substitution)
            : ConformanceAnswers.Property(EmissionFlow.Graphs.Clones, (Property)selected!, substitution, ConformanceAnalyzer.Fillers(type).ToList(), mappings: null, interner: null)?.Member;

        return plain is null || (onSelf && !ReferenceEquals(plain, answer.Member) && QualifiedAnswers.SlotOwner(selected) is { } abstractType
            && (!MapsWhatItLists(type, answer)
                || ConversionClassifier.ClosingsOf(type, abstractType).DistinctBy(closing => closing.FullyQualifiedName, StringComparer.Ordinal).Skip(1).Any()));
    }

    private static bool MapsWhatItLists(ConcreteType type, QualifiedAnswers.ClosingAnswer answer)
    {
        return type.ConformancesList.Exists(conformance => conformance.Mappings.Contains(answer.Mapping))
            && AbstractInheritance.Reached(type.BaseAbstractTypes, interner: null).Any(reached => ContextKeys.Same(reached.Type, answer.Closing));
    }

    public static string OwnName(Method member)
    {
        return member.ImplementedClosing is null ? OverloadNames.Spelled(member) : HiddenName(member);
    }

    public static bool IsHidden(string name, Method method)
    {
        return name.StartsWith($"__{method.Name}_", StringComparison.Ordinal) || InheritedDefaultBridges.IsRelay(name)
            || name.StartsWith(IdentifierSpelling.Generated("__mistDefault", ""), StringComparison.Ordinal);
    }

    /// <summary>
    /// A call by name sees the slot, whose result is no task, so where the member was promoted to async the call names a form
    /// that completes it, as the explicit implementation of the closing does.
    /// </summary>
    private static string CallName(object member, IMistType? receiver)
    {
        return ConfinedDefaultRelays.QualifiedName(receiver, member) is { } relay ? relay : member is Method method && AsyncPromotion.IsPromoted(method) ? CompletedName(method) : HiddenName(member);
    }

    public static string CompletedName(Method method)
    {
        return $"{HiddenName(method)}ǀCompleted";
    }

    public static string HiddenName(object member)
    {
        var (name, owner, index) = member switch
        {
            Method method => (method.Name, method.DeclaringType, method.DeclaringType?.MethodsList.FindAll(each => each.ImplementedClosing is not null).IndexOf(method) ?? 0),
            Property property => (property.Name, property.DeclaringType, (property.DeclaringType?.PropertiesList.FindAll(each => each.ImplementedClosing is not null).IndexOf(property) ?? 0) + MethodsBeside(property)),
            _ => throw new ArgumentException("A qualified member is a method or a property.", nameof(member)),
        };

        return $"__{name}_{MistType.StripArity(owner?.Name ?? "")}{index}";
    }

    private static int MethodsBeside(Property property)
    {
        var methods = property.DeclaringType?.MethodsList.FindAll(each => each.ImplementedClosing is not null) ?? [];
        return methods.Exists(method => method.Name == property.Name) ? methods.Count : 0;
    }

    private sealed record Constrained(MemberType Type, IMistType Closing, TypeSubstitution Substitution, QualifiedAnswers.ClosingAnswer? Answer,
        string? Restated = null, bool Hidden = false);

    private sealed class Scope(Action restore) : IDisposable
    {
        public void Dispose()
        {
            restore();
        }
    }
}