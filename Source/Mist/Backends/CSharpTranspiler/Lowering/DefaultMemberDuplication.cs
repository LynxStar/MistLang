using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The defaults a conformer has to restate as its own members, so a default is callable on a
/// concrete receiver and not only through an abstract-typed one.
/// <para>
/// RESTATED RATHER THAN FORWARDED, which is forced rather than chosen. A stub reading
/// <c>((IShape)this).Summary()</c> would not terminate: the public method it sits in IS the implicit
/// implementation of <c>IShape.Summary</c>, so the cast dispatches straight back into it. Nothing
/// else in C# reaches an interface's default body from outside the interface, so the body is emitted
/// twice -- which is also what Mist means, a default being monomorphized into each conformer the way
/// Rust does it rather than inherited.
/// </para>
/// <para>
/// A public restatement exposes one default on the concrete type. When the type reaches competing
/// defaults, interface dispatch ordinarily uses each interface body directly. A public restatement
/// inherited from a base class would implicitly implement a newly listed C# interface, so that
/// closing needs an explicit body to protect its own default. It would also answer a closing the class maps again in a
/// <c>with</c> block, calling the base's members, so the class restates that default too. C# also puts the member every type inherits from
/// <c>object</c> ahead of a default with its signature, so a closing that no public restatement answers forwards
/// such a default explicitly to the body its interface keeps (<see cref="KeepsBody"/>).
/// </para>
/// <para>
/// A default a struct reaches only through its base has a generated name, which a call on the struct uses. The struct may
/// declare any member of the default's own name, and through the abstract C# runs the interface's body. For a default with
/// the signature of a member of <c>object</c>, C# would take the member the struct inherits instead, so that one answers
/// its closing explicitly, as does one <see cref="ReceiverDefaults"/> runs on the struct. A call Mist resolved to the default
/// keeps the generated name beside an overload the struct declares, since C# would choose between the two again.
/// </para>
/// <para>
/// C# never runs an interface's body for a ref struct, so each default one takes answers its closing. No Mist value holds a
/// ref struct as an abstract, so a default taken through a with block, or an async one that the struct's own member hides,
/// is never run and answers with a throw.
/// </para>
/// <para>
/// A default that only its constraints separate from its rivals is copied into a struct under a generated name. A default it
/// calls on <c>this</c> may tie with a rival, and a cast to the closing would write to a boxed copy, so that one is copied
/// too (<see cref="CalledOnThis"/>). A call that would need an async receiver's storage leaves the first default uncopied.
/// </para>
/// </summary>
internal static class DefaultMemberDuplication
{
    [ThreadStatic]
    private static (ConcreteType Type, RestatedDefault Entry)? writing;

    public static (ConcreteType Type, RestatedDefault Entry)? Written => writing;

    public static List<RestatedDefault> For(ConcreteType type, IReadOnlyList<Method> declared)
    {
        return Select(type, declared, includeExplicit: true).FindAll(entry => !entry.Explicit || InheritedAbstracts.Holds(type, entry.Closing));
    }

    /// <summary>
    /// The defaults a class answers again because it lists their interface again only for C#
    /// (<see cref="InheritedDefaultConformances"/>), where C# would take a member of its own that does not answer them.
    /// </summary>
    public static IEnumerable<RestatedDefault> Reimplemented(ClassType type, IReadOnlyList<IMistType> closings)
    {
        var copies = closings.Count == 0 ? [] : For(type, type.MethodsList).FindAll(IsPublicCopy);
        return AbstractInheritance.ReachedWithPath(closings, interner: null).SelectMany(reached => reached.Definition.MethodsList
            .Where(method => method is { Body: not null, Modifiers.IsStatic: false }
                && (ErasedAnswers.TakeOver(type, method, reached.Substitution)
                    || copies.Exists(entry => ErasedAnswers.Takes(method, reached.Substitution, entry.Method, Closing(type, entry))))
                && QualifiedAnswers.At(EmissionFlow.Graphs.Clones, type, reached.Type, method) is { Mapping: null, Qualified: false }
                && ConformanceAnswers.Method(EmissionFlow.Graphs.Clones, method, reached.Substitution, [.. ConformanceAnalyzer.Fillers(type)], mappings: null, interner: null, type) is null)
            .Select(method => new RestatedDefault(method, reached.Path, reached.Type, Explicit: true)));
    }

    private static List<RestatedDefault> Select(ConcreteType type, IReadOnlyList<Method> declared, bool includeExplicit)
    {
        var restated = new List<RestatedDefault>();
        var decided = new List<RestatedDefault>();
        var tied = new List<RestatedDefault>();
        var mapped = new List<RestatedDefault>();
        var unheld = new List<RestatedDefault>();
        var displaced = new List<RestatedDefault>();
        var splitDefaultIndex = 0;
        var isRefStruct = type is StructType { IsRef: true };
        List<(RestatedDefault Default, TypeSubstitution Substitution)>? inherited = null;
        var fillers = ConformanceAnalyzer.Fillers(type).ToList();
        var inheritedMethods = type is ClassType
            ? fillers.Where(filler => filler.Method is { ImplementedClosing: null } method && !ReferenceEquals(method.DeclaringType, type)).ToList()
            : [];
        var seen = new List<IMistType>();
        var reached = AbstractInheritance.ReachedWithPath(AbsorbedAbstracts.WithWithheld(type), interner: null)
            .Select(entry => (entry, ThroughWith: false));
        var seenDefinitions = new HashSet<AbstractType>();
        var mappings = AbsorbedAbstracts.Mappings(type);
        var listed = type is StructType { BaseType: not null }
            ? AbstractInheritance.Reached(type.BaseAbstractTypes, interner: null).Select(entry => entry.Type).ToList() : null;

        if(includeExplicit)
        {
            reached = reached.Concat(AbstractInheritance.ReachedWithPath(AbsorbedAbstracts.Conformed(type), interner: null)
                .Select(entry => (entry, ThroughWith: true)));
        }

        bool boxed(Method method, IMistType closing)
        {
            return isRefStruct && RefStructDefaults.Boxed(EmissionFlow.Graphs.Clones, type, closing, method) is not null;
        }

        foreach(var ((closing, abstractType, written, path), throughWith) in reached)
        {
            if(seen.Exists(other => ContextKeys.Same(other, closing)))
            {
                continue;
            }

            seen.Add(closing);
            var substitution = written.Extend(TypeSlots.Closing(type, [abstractType]));
            var split = QualifiedAnswers.Splits(type, abstractType);
            var first = seenDefinitions.Add(abstractType);

            foreach(var method in abstractType.MethodsList)
            {
                if(method is not { Body: not null, Modifiers.IsStatic: false })
                {
                    continue;
                }

                var answeredByMember = AnsweredByMember(type, closing, method, substitution, fillers);
                if(answeredByMember || AnsweredByMapping(mappings, closing, method, substitution))
                {
                    if(!throughWith && listed is not null && (answeredByMember || !boxed(method, closing)))
                    {
                        var callers = AncestorsCalling((StructType)type, closing, method);
                        var byName = !answeredByMember && !split && !listed.Exists(each => ContextKeys.Same(each, closing));
                        var plainly = AnsweredPlainly(type, method, substitution, fillers);
                        var maps = (byName || (plainly && !split && callers is not null && !AbstractDispatch.Dispatched(method)
                                && !boxed(method, closing) && !KeptDefaults.Refused((StructType)type, method, closing)))
                            && mappings.OfType<MethodMapping>().Any(mapping => ReferenceEquals(mapping.Source.SourceDeclaration ?? mapping.Source, method));
                        var named = maps || (byName && callers is not null && NamedDefaults.Includes((StructType)type, method));
                        var yields = plainly || (!answeredByMember && HidesObjectMember(method, substitution));

                        if(byName && AbstractDispatch.Dispatched(method))
                        {
                            if(first && (callers is { Count: > 0 } || named)
                                && ConversionClassifier.ClosingsOf(type, abstractType).DistinctBy(each => each.FullyQualifiedName, StringComparer.Ordinal).Count() <= 1)
                            {
                                restated.Add(new RestatedDefault(method, path, closing, CalledFrom: callers ?? []));
                            }
                        }
                        else if(callers is { Count: > 0 }
                            ? !((split || plainly) && (boxed(method, closing) || KeptDefaults.Refused((StructType)type, method, closing)))
                            : named && (maps || !yields))
                        {
                            restated.Add(new RestatedDefault(method, path, closing,
                                GeneratedName: IdentifierSpelling.Generated("__mistDefault", $"{splitDefaultIndex++}"), CalledFrom: callers ?? [], YieldsByName: yields));
                        }
                    }

                    continue;
                }

                var closes = SlotOptionals.Closes(method) && !AbstractDispatch.Dispatched(method);
                if(closes && type is StructType && !isRefStruct)
                {
                    unheld.Add(new RestatedDefault(method, path, closing, Explicit: true, Forwarded: true));
                }

                var takenOver = ErasedAnswers.TakeOver(type, method, substitution)
                    || restated.Exists(entry => IsPublicCopy(entry) && ErasedAnswers.Takes(method, substitution, entry.Method, Closing(type, entry)));
                if((isRefStruct && throughWith) || boxed(method, closing))
                {
                    if(!AnswersInterface(type, closing, method, substitution, restated))
                    {
                        restated.Add(new RestatedDefault(method, path, closing, Explicit: true, Unreached: true));
                    }

                    continue;
                }

                if(throughWith && type is StructType && !YieldsToObject(method, substitution))
                {
                    mapped.Add(new RestatedDefault(method, path, closing, Explicit: true));
                    if(takenOver)
                    {
                        displaced.Add(mapped[^1]);
                    }

                    continue;
                }

                // The generated name preserves each interface's own dispatch and keeps direct struct calls unboxed.
                if(type is StructType && !throughWith && split && !AbstractDispatch.Dispatched(method))
                {
                    var needsStorage = !isRefStruct && method.Modifiers.IsAsync && AsyncStructReceiver.RequiresLocation(method, type);
                    var name = needsStorage ? null : IdentifierSpelling.Generated("__mistDefault", $"{splitDefaultIndex++}");
                    restated.Add(new RestatedDefault(method, path, closing, GeneratedName: name, NeedsAsyncStorage: needsStorage,
                        AnswersClosing: (isRefStruct || takenOver || HidesObjectMember(method, substitution) || ReceiverDefaults.RunOn(type, method, closing)) && !AnswersInterface(type, closing, method, substitution, restated)));
                    continue;
                }

                if(AbstractDispatch.Dispatched(method))
                {
                    if(first && !split && (!throughWith || reimplements(method, closing))
                        && ConversionClassifier.ClosingsOf(type, abstractType).DistinctBy(each => each.FullyQualifiedName, StringComparer.Ordinal).Count() <= 1
                        && !Filled(type, abstractType, method))
                    {
                        restated.Add(new RestatedDefault(method, path, closing));
                    }

                    continue;
                }

                if(!split && (Contested(type, method) || (first && Releases(method, path)))
                    && (!throughWith || reimplements(method, closing)))
                {
                    restated.Add(new RestatedDefault(method, path, closing, RoutedClosing: true));
                    continue;
                }

                // A cast to the closing would box a struct and lose mutations of its receiver.
                var selectedClosing = type is StructType ? closing : null;
                if(split || (throughWith && !reimplements(method, closing)) || DefaultSlots.CompetingClosings(EmissionFlow.Graphs.Clones, type, method, selectedClosing).Count > 1)
                {
                    if(type is StructType && !throughWith && (isRefStruct || takenOver || HidesObjectMember(method, substitution)
                            || (!DefaultSlots.IsDecidedByConstraints(EmissionFlow.Graphs.Clones, type, method, closing) && ReceiverDefaults.RunOn(type, method, closing)))
                        && !QualifiedAnswers.AnsweredByWith(type, closing))
                    {
                        restated.Add(new RestatedDefault(method, path, closing,
                            GeneratedName: IdentifierSpelling.Generated("__mistDefault", $"{splitDefaultIndex++}"),
                            AnswersClosing: !AnswersInterface(type, closing, method, substitution, restated)));
                        continue;
                    }

                    if(selectedClosing is not null && !throughWith)
                    {
                        var needsStorage = method.Modifiers.IsAsync && AsyncStructReceiver.RequiresLocation(method, type);
                        if(!DefaultSlots.IsDecidedByConstraints(EmissionFlow.Graphs.Clones, type, method, closing))
                        {
                            tied.Add(new RestatedDefault(method, path, closing, NeedsAsyncStorage: needsStorage));
                        }
                        else if(needsStorage)
                        {
                            restated.Add(new RestatedDefault(method, path, closing, NeedsAsyncStorage: true));
                        }
                        else
                        {
                            decided.Add(new RestatedDefault(method, path, closing,
                                GeneratedName: IdentifierSpelling.Generated("__mistDefault", $"{splitDefaultIndex++}"),
                                AnswersClosing: !QualifiedAnswers.AnsweredByWith(type, closing) && !AnswersInterface(type, closing, method, substitution, restated)));
                            restated.Add(decided[^1]);
                            continue;
                        }
                    }

                    if(includeExplicit)
                    {
                        var inheritedConflict = type is ClassType && (inherited ??= InheritedDefaults(type)).Exists(each =>
                            !each.Default.RoutedClosing && !AbstractDispatch.Dispatched(each.Default.Method)
                            && !ContextKeys.Same(each.Substitution.Apply(each.Default.Closing, interner: null), closing)
                            && each.Default.Method.Name == method.Name
                            && SlotSignatures.Answers(EmissionFlow.Graphs.Clones, method, each.Default.Method, substitution, each.Substitution, interner: null));
                        if(inheritedConflict || takenOver || (type is ClassType && SlotOptionals.Closes(method)) || (split && reimplements(method, closing)) || (!(throughWith && type is StructType) && BodyEmitter.NeedsClosedConstruction(method, substitution)))
                        {
                            restated.Add(new RestatedDefault(method, path, closing, Explicit: true));
                        }
                        else if(YieldsToObject(method, substitution) && type is not StructType { IsRef: true }
                            && !AnswersInterface(type, closing, method, substitution, restated))
                        {
                            restated.Add(new RestatedDefault(method, path, closing, Explicit: true, Forwarded: true));
                        }
                    }

                    continue;
                }

                var inheritsClosing = listed?.Exists(each => ContextKeys.Same(each, closing)) == false;
                var hidesObjectMember = inheritsClosing && HidesObjectMember(method, substitution);
                if(hidesObjectMember && !YieldsToObject(method, substitution) && QualifiedAnswers.AnsweredByWith(type, closing))
                {
                    continue;
                }

                var rechosen = type is StructType overloading && ErasedAnswers.Rechosen(overloading, method, restated.Where(IsPublicCopy).Select(entry => entry.Method));
                if(inheritsClosing)
                {
                    restated.Add(new RestatedDefault(method, path, closing,
                        GeneratedName: IdentifierSpelling.Generated("__mistDefault", $"{splitDefaultIndex++}"),
                        AnswersClosing: hidesObjectMember || isRefStruct || ((takenOver || ReceiverDefaults.RunOn(type, method, closing)) && !QualifiedAnswers.AnsweredByWith(type, closing)
                            && !AnswersInterface(type, closing, method, substitution, restated))));
                }
                else if(takenOver && type is ClassType)
                {
                    restated.Add(new RestatedDefault(method, path, closing, Explicit: true));
                }
                else if(takenOver || rechosen || ClaimsRestatement(type, method, substitution, declared, restated))
                {
                    if((isRefStruct || takenOver || rechosen) && !AnswersInterface(type, closing, method, substitution, restated))
                    {
                        restated.Add(isRefStruct && method.Modifiers.IsAsync && IsUnreached(type, method, substitution, declared)
                            ? new RestatedDefault(method, path, closing, Explicit: true, Unreached: true)
                            : new RestatedDefault(method, path, closing,
                                GeneratedName: IdentifierSpelling.Generated("__mistDefault", $"{splitDefaultIndex++}"), AnswersClosing: true));
                    }
                    else if(includeExplicit && closes && type is ClassType && !AnswersInterface(type, closing, method, substitution, restated))
                    {
                        restated.Add(new RestatedDefault(method, path, closing, Explicit: true));
                    }
                }
                else if(!inheritedMethods.Exists(filler => InterfaceHiding.SameMethodSignature(method, substitution, filler.Method!, filler.Substitution)
                        && ConformanceAnswers.FillsSlot(EmissionFlow.Graphs.Clones, type, filler.Method!, fillers)))
                {
                    restated.Add(new RestatedDefault(method, path, closing));
                }
            }
        }

        var called = new List<RestatedDefault>();
        foreach(var root in decided)
        {
            var reachable = CalledOnThis(type, root, [.. tied, .. restated]);
            if(reachable.Exists(entry => entry.NeedsAsyncStorage))
            {
                restated[restated.IndexOf(root)] = new RestatedDefault(root.Method, root.Path, root.Closing, NeedsAsyncStorage: true);
                if(includeExplicit && BodyEmitter.NeedsClosedConstruction(root.Method, Closing(type, root)))
                {
                    restated.Add(new RestatedDefault(root.Method, root.Path, root.Closing, Explicit: true));
                }

                continue;
            }

            called.AddRange(reachable.Where(entry => tied.Contains(entry) && !called.Contains(entry)));
        }

        var ancestral = new List<RestatedDefault>();
        foreach(var entry in type is StructType { BaseType: not null } ? tied : [])
        {
            if(AncestorsCalling((StructType)type, entry.Closing, entry.Method) is { Count: > 0 } callers)
            {
                ancestral.Add(entry with { CalledFrom = callers, NeedsAsyncStorage = false });
                called.AddRange(CalledOnThis(type, entry, tied).Where(each => each != entry && !each.NeedsAsyncStorage && !called.Contains(each)));
            }
        }

        restated.AddRange(called.Select(entry => entry with { GeneratedName = IdentifierSpelling.Generated("__mistDefault", $"{splitDefaultIndex++}") }));
        restated.AddRange(ancestral.Where(entry => !called.Exists(each => ReferenceEquals(each.Method, entry.Method) && ContextKeys.Same(each.Closing, entry.Closing)))
            .Select(entry => entry with { GeneratedName = IdentifierSpelling.Generated("__mistDefault", $"{splitDefaultIndex++}") }).ToList());
        if(type is StructType receiving && (tied.Count > 0 || mapped.Count > 0))
        {
            List<RestatedDefault> kept = [.. tied, .. mapped];
            var running = SelfRunDefaults.Among(receiving, kept).FindAll(entry => !called.Contains(entry));
            var roots = running.FindAll(mapped.Contains).Concat(tied.Count == 0 ? [] : restated.FindAll(entry => entry is { Explicit: false, NeedsAsyncStorage: false }));
            foreach(var entry in roots.SelectMany(root => CalledOnThis(type, root, [.. kept, .. restated])).Distinct().Where(running.Contains).ToList())
            {
                var answered = AnswersInterface(type, entry.Closing, entry.Method, Closing(type, entry), restated);
                if(entry.Explicit && answered)
                {
                    continue;
                }

                var self = IdentifierSpelling.Generated("__mistSelf", $"{splitDefaultIndex}");
                restated.Add(entry with
                {
                    SelfName = self,
                    GeneratedName = IdentifierSpelling.Generated("__mistDefault", $"{splitDefaultIndex}"),
                    AnswersClosing = !entry.Explicit && !answered,
                });
                splitDefaultIndex++;
            }
        }

        restated.AddRange(displaced.Where(entry => !AnswersInterface(type, entry.Closing, entry.Method, Closing(type, entry), restated)));
        restated.AddRange(!includeExplicit ? [] : unheld.Where(entry => !restated.Exists(each => ReferenceEquals(each.Method, entry.Method) && ContextKeys.Same(each.Closing, entry.Closing)
                && each is { Explicit: false, GeneratedName: null, NeedsAsyncStorage: false, RoutedClosing: false })
            && !AnswersInterface(type, entry.Closing, entry.Method, Closing(type, entry), restated)).ToList());

        if(type is StructType { BaseType: not null } absorbing)
        {
            foreach(var entry in restated.FindAll(IsPublicCopy))
            {
                var rivalled = KeptDefaults.Rivalled(absorbing, entry.Method, restated);
                if(rivalled.Count > 0 && AncestorsCalling(absorbing, entry.Closing, entry.Method)?.FindAll(rivalled.Contains) is { Count: > 0 } callers)
                {
                    restated.Add(entry with { GeneratedName = IdentifierSpelling.Generated("__mistDefault", $"{splitDefaultIndex++}"), CalledFrom = callers });
                }
            }
        }

        return restated;

        bool reimplements(Method method, IMistType closing)
        {
            return type is ClassType && includeExplicit && (inherited ??= InheritedDefaults(type)).Exists(each =>
                ReferenceEquals(each.Default.Method, method) && ContextKeys.Same(each.Substitution.Apply(each.Default.Closing, interner: null), closing));
        }
    }

    internal static List<RestatedDefault> CalledOnThis(ConcreteType type, RestatedDefault root, List<RestatedDefault> candidates)
    {
        var called = new List<RestatedDefault> { root };
        for(var i = 0; i < called.Count; i++)
        {
            var closings = ConformanceAnalyzer.ReachedTypes([called[i].Closing], interner: null, type).ToList();
            foreach(var slot in BodyWalker.DescendantsAndSelf(called[i].Method.Body!).Select(NamedOnThis).OfType<Method>().Distinct())
            {
                var closing = closings.Find(each => ReferenceEquals(each.Abstract, slot.DeclaringType)).Type;
                if(closing is not null
                    && candidates.Find(entry => ReferenceEquals(entry.Method, slot) && ContextKeys.Same(entry.Closing, closing)) is { } next && !called.Contains(next))
                {
                    called.Add(next);
                }
            }
        }

        return called;
    }

    internal static Method? NamedOnThis(object node)
    {
        var named = node switch
        {
            InvocationExpression call when QualifiedCall.OnSelf(Operands.ReceiverOf(call)) => call.Method,
            FunctionReferenceExpression group when QualifiedCall.OnSelf(group.Receiver) => group.Method,
            _ => null,
        };
        return named?.SourceDeclaration ?? named;
    }

    public static TypeSubstitution Closing(ConcreteType type, RestatedDefault entry)
    {
        var reached = AbstractInheritance.Reached([entry.Closing], interner: null).Select(each => each.Definition);
        return TypeSubstitution.ForPath(receiver: null, entry.Path, interner: null).Extend(TypeSlots.Closing(type, reached));
    }

    /// <summary>
    /// The ancestors whose bodies call the slot's default on themselves, or null where it is no ancestor's own answer.
    /// Struct inheritance overrides nothing, so those bodies, and a call by name on a struct whose <c>with</c> block maps
    /// the slot, keep the default where the struct's closing runs another member.
    /// </summary>
    private static List<StructType>? AncestorsCalling(StructType derived, IMistType closing, Method slot)
    {
        var answering = ConformanceAnalyzer.ReceiverChain(derived).Skip(1)
            .Where(link => link.Type is StructType && AnswersByDefault(link.Type, link.Substitution, closing, slot)).ToList();

        return answering.Count == 0 ? null : [.. answering
            .Where(link => SourceBodies.OfMembers(link.Type)
                .Any(body => BodyWalker.DescendantsAndSelf(body.Root).Any(node => CallsOnSelf(node, slot, link.Substitution, closing))))
            .Select(link => (StructType)link.Type)];
    }

    public static bool AnswersByDefault(ConcreteType ancestor, TypeSubstitution chain, IMistType closing, Method slot)
    {
        var reached = ConformanceAnalyzer.ReachedTypes(AbsorbedAbstracts.WithWithheld(ancestor), interner: null, ancestor)
            .FirstOrDefault(each => ReferenceEquals(each.Abstract, slot.DeclaringType) && ContextKeys.Same(chain.Apply(each.Type, interner: null), closing));

        return reached.Type is not null
            && !AnsweredByMember(ancestor, reached.Type, slot, reached.Substitution, [.. ConformanceAnalyzer.Fillers(ancestor)])
            && !AnsweredByMapping(AbsorbedAbstracts.Mappings(ancestor), reached.Type, slot, reached.Substitution);
    }

    private static bool AnsweredByMember(
        ConcreteType type, IMistType closing, Method slot, TypeSubstitution substitution, IReadOnlyList<ConformanceAnalyzer.Filler> fillers)
    {
        return AnsweredPlainly(type, slot, substitution, fillers) || QualifiedAnswers.Method(EmissionFlow.Graphs.Clones, type, closing, slot, substitution, interner: null) is not null;
    }

    private static bool AnsweredPlainly(ConcreteType type, Method slot, TypeSubstitution substitution, IReadOnlyList<ConformanceAnalyzer.Filler> fillers)
    {
        return ConformanceAnswers.Method(EmissionFlow.Graphs.Clones, slot, substitution, fillers, mappings: null, interner: null, type) is { Member: var answer }
            && !ReferenceEquals(answer.SourceDeclaration ?? answer, slot);
    }

    private static bool AnsweredByMapping(IEnumerable<MemberMapping> mappings, IMistType closing, Method slot, TypeSubstitution substitution)
    {
        return mappings.OfType<MethodMapping>().Any(mapping => mapping.TargetName == slot.Name && ContextKeys.Same(mapping.Declarer, closing)
            && SlotSignatures.Answers(EmissionFlow.Graphs.Clones, slot, mapping.Target, substitution, TypeSubstitution.Empty, interner: null));
    }

    private static bool CallsOnSelf(object node, Method slot, TypeSubstitution chain, IMistType closing)
    {
        return NamedDefaults.Call(node) is var (called, receiver, selected)
            && QualifiedCall.OnSelf(receiver) && ReferenceEquals(called.SourceDeclaration ?? called, slot)
            && (selected is null || ContextKeys.Same(chain.Apply(selected, interner: null), closing));
    }

    public static bool KeepsBody(Method method)
    {
        return method is { Body: not null, Modifiers: { IsStatic: false, IsAsync: false }, DeclaringType: AbstractType }
            && (YieldsToObject(method, TypeSubstitution.Empty)
                || method is { Name: "Equals", ParametersList: [{ Type: TypeParameter }], TypeParametersList.Count: 0 });
    }

    private static bool YieldsToObject(Method method, TypeSubstitution substitution)
    {
        return HidesObjectMember(method, substitution) && !method.Modifiers.IsAsync
            && TypeNameEmitter.EmitUnannotated(substitution.Apply(method.ReturnType, interner: null)) == method.Name switch
            {
                "ToString" => "string",
                "GetHashCode" => "int",
                "Equals" => "bool",
                _ => TypeNames.Of("System.Type"),
            };
    }

    private static bool HidesObjectMember(Method method, TypeSubstitution substitution)
    {
        return method.TypeParametersList.Count == 0 && ((method.Name, method.ParametersList.Count) is ("ToString" or "GetHashCode" or "GetType", 0)
            || ((method.Name, method.ParametersList.Count) is ("Equals", 1)
                && TypeNameEmitter.EmitUnannotated(substitution.Apply(method.ParametersList[0].Type, interner: null)) == "object"));
    }

    /// <summary>
    /// Closings that differ only in reference nullability are one C# interface, which takes one explicit answer to a member.
    /// Only an answer written on the type counts: a derived struct writes none for a closing it withholds or answers otherwise.
    /// </summary>
    private static bool AnswersInterface(ConcreteType type, IMistType closing, Method method, TypeSubstitution substitution, List<RestatedDefault> restated)
    {
        var mappings = ConformanceEmitter.Written(type).OfType<MethodMapping>().ToList();
        using var unannotated = TypeNameEmitter.Oblivious();
        var spelled = spell(closing);

        return restated.Exists(entry => (entry.AnswersClosing || entry.Explicit) && ReferenceEquals(entry.Method, method)
                && spell(entry.Closing) == spelled && InheritedAbstracts.Holds(type, entry.Closing))
            || mappings.Exists(mapping =>
                ReferenceEquals(mapping.DeclaredSlot.SourceDeclaration ?? mapping.DeclaredSlot, method) && spell(mapping.Declarer) == spelled)
            || ConformanceAnalyzer.ReceiverChain(type).Take(type is StructType ? int.MaxValue : 1).Any(link => link.Type.MethodsList.Exists(member =>
                member.Name == method.Name && member.ImplementedClosing is { } named && link.Substitution.Apply(named, interner: null) is var reached
                && spell(reached) == spelled && InterfaceHiding.SameMethodSignature(method, substitution, member, link.Substitution)
                && AbsorbedAbstracts.Implements(type, reached, member)));

        string spell(IMistType each)
        {
            return TypeNameEmitter.Emit(SlotLift.Base(each, type) ?? each);
        }
    }

    private static bool IsUnreached(ConcreteType type, Method method, TypeSubstitution substitution, IReadOnlyList<Method> declared)
    {
        return ClaimsRestatement(type, method, substitution, declared, [])
            && !AbstractInheritance.Reached(type.BaseAbstractTypes, interner: null)
                .Select(entry => (entry.Type as ConstructedType)?.Definition ?? entry.Type).OfType<AbstractType>()
                .SelectMany(reached => reached.MethodsList).Where(other => other.Body is not null && !ReferenceEquals(other, method))
                .SelectMany(other => BodyWalker.DescendantsAndSelf(other.Body!))
                .Any(node => (node is InvocationExpression { Method: { } called } && ReferenceEquals(called.SourceDeclaration ?? called, method))
                    || (node is FunctionReferenceExpression { Method: { } named } && ReferenceEquals(named.SourceDeclaration ?? named, method)));
    }

    private static bool ClaimsRestatement(
        ConcreteType type, Method method, TypeSubstitution substitution, IReadOnlyList<Method> declared, List<RestatedDefault> restated)
    {
        var publicDefaults = restated.Where(IsPublicCopy);
        return type is StructType
            ? publicDefaults.Any(entry => InterfaceHiding.SameOverload(method, substitution, entry.Method, Closing(type, entry)))
                || declared.Any(candidate => candidate.ImplementedClosing is null
                    && InterfaceHiding.SameOverload(method, substitution, candidate, TypeSubstitution.Empty))
            : publicDefaults.Any(entry => InterfaceHiding.SameOverload(method, substitution, entry.Method, Closing(type, entry)))
                || Claims(declared, method.Name, ValuePack.Expand(method.ParametersList, substitution, interner: null).Count);
    }

    private static bool IsPublicCopy(RestatedDefault entry)
    {
        return KeptDefaults.IsPublic(entry) && !AbstractDispatch.Dispatched(entry.Method);
    }

    public static string? ClosingCallName(Method? method, IMistType? held)
    {
        var member = method?.SourceDeclaration ?? method;

        if(member is not { Body: not null, Modifiers.IsStatic: false, DeclaringType: AbstractType definition } || AbstractDispatch.Dispatched(member))
        {
            return null;
        }

        foreach(var bound in AbstractDispatch.Bounds(held))
        {
            for(var type = Definition(bound) as ConcreteType; type is not null; type = Definition(type.BaseType) as ConcreteType)
            {
                var copies = For(type, Emitted(type)).FindAll(entry => entry.RoutedClosing && ReferenceEquals(entry.Method, member));

                if(copies.Count == 0)
                {
                    continue;
                }

                var wanted = ReachedByWritten(definition)?.FullyQualifiedName;
                var copy = copies.Find(entry => entry.Closing.FullyQualifiedName == wanted) ?? (copies.Count == 1 ? copies[0] : null);

                return copy is null ? null : AbstractDispatch.ClosingRestatedName(member, copy.Closing);
            }
        }

        return null;
    }

    public static IMistType? ReachedByWritten(AbstractType definition)
    {
        return writing is { } current ? Reaching(current.Entry, definition) : null;
    }

    public static IDisposable Writing(ConcreteType type, RestatedDefault entry)
    {
        var outer = writing;
        writing = (type, entry);
        return new WritingScope(outer);
    }

    public static bool Restates(ConcreteType type, Method member)
    {
        return For(type, Emitted(type)).Exists(entry => (entry.CalledFrom is null || entry.GeneratedName is null) && ReferenceEquals(entry.Method, member));
    }

    internal static IReadOnlyList<Method> Emitted(ConcreteType type)
    {
        return type is StructType structure
            ? new StructFlattener(new DiagnosticBag()).Flatten(structure).Methods
            : type.MethodsList;
    }

    private static bool Filled(ConcreteType type, AbstractType abstractType, Method method)
    {
        var fillers = ConformanceAnalyzer.Fillers(type).ToList();

        return ConversionClassifier.ClosingsOf(type, abstractType).Any(closing => ConformanceAnswers.Method(EmissionFlow.Graphs.Clones,
            method, TypeSubstitution.ForReceiver(closing), fillers, mappings: null, interner: null, type)?.Member is { } answer
            && !ReferenceEquals(answer.SourceDeclaration ?? answer, method));
    }

    private static bool Contested(ConcreteType type, Method method)
    {
        return AbstractDefaultCallAnalyzer.Ambiguous(EmissionFlow.Graphs.Clones, method, type).Count > 0 || AbstractDefaultCallAnalyzer.Rivals(EmissionFlow.Graphs.Clones, method, type).Count > 0;
    }

    private static bool Releases(Method method, IReadOnlyList<ConstructedType> path)
    {
        var closing = TypeSubstitution.ForPath(receiver: null, path, interner: null);

        return method.TypeParametersList.Exists(parameter => parameter.ConstraintsList.OfType<TypeConstraint>().Any(
            constraint => ConstraintEmitter.Refused(constraint.ConstraintType, closing.Apply(constraint.ConstraintType, interner: null))));
    }

    private static IMistType ClosingOf(AbstractType abstractType, IReadOnlyList<ConstructedType> path)
    {
        return abstractType.TypeParametersList.Count == 0
            ? abstractType
            : TypeSubstitution.ForPath(receiver: null, path, interner: null).Apply(new ConstructedType(abstractType, abstractType.TypeParametersList), interner: null);
    }

    private static IMistType? Reaching(RestatedDefault from, AbstractType target)
    {
        var start = (AbstractType)from.Method.DeclaringType!;
        var pending = new Queue<(AbstractType Type, IReadOnlyList<ConstructedType> Path)>([(start, from.Path)]);
        var seen = new HashSet<AbstractType>();

        while(pending.TryDequeue(out var current))
        {
            if(ReferenceEquals(current.Type, target))
            {
                return ClosingOf(target, current.Path);
            }

            if(!seen.Add(current.Type))
            {
                continue;
            }

            foreach(var inherited in current.Type.BaseAbstractTypes)
            {
                if(Definition(inherited) is AbstractType parent)
                {
                    pending.Enqueue((parent, inherited is ConstructedType constructed ? [.. current.Path, constructed] : current.Path));
                }
            }
        }

        return null;
    }

    private static IMistType? Definition(IMistType? type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }

    private static bool Claims(IEnumerable<Method> methods, string name, int parameterCount)
    {
        foreach(var candidate in methods)
        {
            if(candidate.ImplementedClosing is null && candidate.Name == name && candidate.ParametersList.Count == parameterCount)
            {
                return true;
            }
        }

        return false;
    }

    private static List<(RestatedDefault, TypeSubstitution)> InheritedDefaults(ConcreteType type)
    {
        return ConformanceAnalyzer.ReceiverChain(type).Skip(1).SelectMany(link =>
            Select(link.Type, link.Type.MethodsList, includeExplicit: false).Select(entry =>
                (entry, link.Substitution.ThroughPath(entry.Path, interner: null)))).ToList();
    }
    private sealed class WritingScope((ConcreteType, RestatedDefault)? outer) : IDisposable
    {
        public void Dispose()
        {
            writing = outer;
        }
    }
}

/// <summary>
/// A default restated into a conformer, with the constructed abstracts it was reached through --
/// the substitution its signature and body are spelled under, since the abstract's own parameters
/// are not in scope in the conformer and its arguments are.
/// </summary>
internal sealed record RestatedDefault(
    Method Method, IReadOnlyList<ConstructedType> Path, IMistType Closing,
    bool Explicit = false, string? GeneratedName = null, bool NeedsAsyncStorage = false, bool RoutedClosing = false,
    bool AnswersClosing = false, bool Forwarded = false, bool Unreached = false, string? SelfName = null,
    IReadOnlyList<StructType>? CalledFrom = null, bool YieldsByName = false, bool OnCell = false);