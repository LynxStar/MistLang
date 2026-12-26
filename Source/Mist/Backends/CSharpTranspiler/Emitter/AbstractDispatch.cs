using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A member of a value-routed abstract (runtime-dependent-values design, <em>Identity by value: an abstract at more
/// than one value, member by member</em>). One C# interface member serves every closing, so it takes the abstract's
/// slot values as hidden leading parameters. Each implementing type answers it with an explicit implementation that
/// calls, for those values, the member that answers that closing, so C# never takes a member for an interface member by
/// matching its name and signature. A closing the abstract's default answers is dispatched to the type's restated copy
/// of the default where it has one, and otherwise to the default's non-virtual copy, with the same slot values. A
/// conformer keeps a private copy when the default needs closed constructor inputs or must keep mutations on the
/// original struct. Every name the backend adds here, and every name it gives a member the program wrote whose C#
/// parameters coincide with another's, holds a character Mist's identifiers cannot, so it can collide with no member
/// the program declares or inherits. For an abstract whose dependent slot stays in the C# type, a member is dispatched
/// here only where a method the type declares has its C# name and parameters at a closing it does not answer.
/// </summary>
internal static partial class AbstractDispatch
{
    private const string Mark = "\u01C0";

    [ThreadStatic]
    private static Routes? routing;

    public static bool Dispatched(Method? method)
    {
        var declared = method?.SourceDeclaration ?? method;

        return declared is { Modifiers.IsStatic: false, DeclaringType: AbstractType definition }
            && AbstractClosingEmitter.Slots(definition).Count > 0;
    }

    public static IReadOnlyList<TypeParameter> HiddenSlots(Method method)
    {
        return Dispatched(method) ? AbstractClosingEmitter.Slots((method.SourceDeclaration ?? method).DeclaringType) : [];
    }

    public static ConstructedType? Closing(Method method, Expression? receiver, IMistType? enclosing, IMistType? selected)
    {
        if(!Dispatched(method) || (method.SourceDeclaration ?? method).DeclaringType is not AbstractType definition)
        {
            return null;
        }

        if(RouteName(method, receiver) is not null)
        {
            return StructRoute(method, receiver)?.Reached ?? new ConstructedType(definition, definition.TypeParametersList);
        }

        if(AbstractClosingEmitter.Closing(selected) is { } chosen)
        {
            return chosen;
        }

        return receiver is null && enclosing is not null && !ReferenceEquals(enclosing, definition)
            && AbstractClosingEmitter.Closing(DefaultMemberDuplication.ReachedByWritten(definition)) is { } reached
            ? reached
            : Closing(definition, receiver?.Type ?? enclosing);
    }

    public static ConstructedType? Closing(AbstractType definition, IMistType? held)
    {
        if(held is null || ReferenceEquals(held, definition))
        {
            return new ConstructedType(definition, definition.TypeParametersList);
        }

        return Bounds(held)
            .Select(bound => AbstractClosingEmitter.Closing(bound) is { } closing && ReferenceEquals(closing.Definition, definition)
                ? closing
                : SlotReads.Closing(bound, definition))
            .FirstOrDefault(found => found is not null);
    }

    public static string? HostedClosing => routing?.Spelled;

    public static List<string> Values(
        Method method, Expression? receiver, IMistType? enclosing, DiagnosticBag? diagnostics, string? bound = null, IMistType? selected = null)
    {
        var route = RouteName(method, receiver);
        if(Closing(method, receiver, enclosing, selected) is not { } closing || (route is null && Answer(method, Held(receiver, enclosing), receiver) is not null))
        {
            return [];
        }

        var read = bound ?? (receiver is null ? "this" : BodyEmitter.RenderAt(receiver, BodyEmitter.PostfixPrecedence, diagnostics ?? new DiagnosticBag()));
        var routes = route is null ? null : StructRoute(method, receiver)?.Routes ?? routing;
        var kept = routes?.Kept[method.SourceDeclaration ?? method] ?? [];
        var factories = routes is null ? [] : KeptFactories(kept, routes.Closing);
        return [.. kept.Select(parameter => $"default({TypeNameEmitter.Emit(SlotRoutes.Argument(closing, parameter) ?? parameter)})!"), .. ConstructorWitnesses.Arguments(factories, closing),
            .. AbstractClosingEmitter.Slots(closing.Definition).Select(slot => ReadSlot(closing, slot, Held(receiver, enclosing), read, diagnostics))];
    }

    public static bool ReadsReceiver(Method method, Expression receiver, IMistType? selected)
    {
        return Closing(method, receiver, enclosing: null, selected) is { } closing && Answer(method, receiver.Type, receiver) is null
            && AbstractClosingEmitter.Slots(closing.Definition).Any(slot => AbstractClosingEmitter.OneValue(closing, slot, diagnostics: null) is null);
    }

    public static string? DistinctName(Method? method)
    {
        if(ValueRouteEmitter.RenamesToString(method))
        {
            return $"{method!.Name}{SlotAnchors.Stored}";
        }

        return OverloadNames.Of(method);
    }

    public static string? RestatedName(Method member)
    {
        return Dispatched(member) && (member.SourceDeclaration ?? member).DeclaringType is AbstractType definition
            ? Unspellable([Own(member), "Restated", Mangled(definition.FullyQualifiedName)])
            : null;
    }

    public static string ClosingRestatedName(Method member, IMistType closing)
    {
        var definition = closing is ConstructedType constructed ? constructed.Definition : closing;
        var arguments = closing is ConstructedType { TypeArguments: var written }
            ? written.Select(argument => argument is LiftedType lifted ? DependentCarrierNames.Carrier(lifted.Value) ?? argument.FullyQualifiedName : argument.FullyQualifiedName)
            : [];

        return Unspellable([Own(member), "Restated", Mangled(string.Join("_", [definition.FullyQualifiedName, .. arguments]))]);
    }

    public static ConcreteType? Restating(Method? method, IMistType? receiver)
    {
        var member = method?.SourceDeclaration ?? method;

        if(member is null || !Dispatched(member))
        {
            return null;
        }

        foreach(var bound in Bounds(receiver))
        {
            // A struct is emitted with every default it restates, its base struct's included, so what it leaves out is not there to call.
            for(var type = Definition(bound) as ConcreteType; type is not null; type = type is ClassType ? Definition(type.BaseType) as ConcreteType : null)
            {
                if(DefaultMemberDuplication.Restates(type, member))
                {
                    return type;
                }
            }
        }

        return null;
    }

    public static string? RestatedCallName(Method? method, IMistType? receiver)
    {
        return Restating(method, receiver) is not null ? RestatedName((method?.SourceDeclaration ?? method)!) : null;
    }

    public static bool NamesConformersMember(Method method, ConcreteType conformer, Expression self)
    {
        return (AnswerName(method, conformer, self) ?? RestatedCallName(method, conformer) ?? DefaultMemberDuplication.ClosingCallName(method, conformer)) is not null;
    }

    public static IMistType? Held(Expression? receiver, IMistType? enclosing)
    {
        return QualifiedCall.OnSelf(receiver) ? enclosing ?? receiver?.Type : receiver!.Type;
    }

    public static Method? Answer(Method? method, IMistType? held, Expression? receiver)
    {
        var member = method?.SourceDeclaration ?? method;

        if(member is null || !Dispatched(member) || member.DeclaringType is not AbstractType definition
            || Bounds(held).FirstOrDefault(bound => Definition(bound) is ConcreteType) is not { } receiving
            || Definition(receiving) is not ConcreteType concrete || Restating(member, receiving) is not null)
        {
            return null;
        }

        var onSelf = QualifiedCall.OnSelf(receiver);
        if(onSelf && (QualifiedCall.KeepsDefault(member) || QualifiedCall.Through(held, member, receiver) is not null))
        {
            return null;
        }

        var fillers = ConformanceAnalyzer.Fillers(concrete).ToList();
        var closings = ConversionClassifier.ClosingsOf(concrete, definition).DistinctBy(closing => closing.FullyQualifiedName, StringComparer.Ordinal).ToList();
        var only = closings.Count == 1 ? SlotReads.Closing(receiving, definition) : null;
        var reached = only ?? (onSelf ? AbstractClosingEmitter.Closing(DefaultMemberDuplication.ReachedByWritten(definition)) : null);
        var answers = reached is not null ? [reached] : closings;
        var qualifying = only is not null ? receiving : concrete;
        var found = answers.ConvertAll(closing => ConformanceAnswers.Method(member, TypeSubstitution.ForReceiver(closing), fillers, mappings: null, interner: null, qualifying, closing)?.Member);

        return found.Count == 0 || Defaults(member, found[0]) || found.Exists(answer => !ReferenceEquals(answer, found[0]))
            || (onSelf && closings.Count > 1 && answers.Exists(closing => MappedAnswer(member, closing, fillers, concrete) is { } mapped && !ReferenceEquals(mapped, found[0]))) ? null : found[0];
    }

    private static Method? MappedAnswer(Method member, ConstructedType closing, List<ConformanceAnalyzer.Filler> fillers, ConcreteType concrete)
    {
        return Mapped(concrete, closing, member) is { } mappings
            ? ConformanceAnswers.Method(member, TypeSubstitution.ForReceiver(closing), fillers, mappings, interner: null, concrete, closing)?.Member
            : null;
    }

    public static string? AnswerName(Method? method, IMistType? held, Expression? receiver)
    {
        return Answer(method, held, receiver) is { } answer ? AnsweringName(answer) : null;
    }

    private static string AnsweringReceiver(ConcreteType owner, Method answer)
    {
        if(owner is not ClassType || answer.ImplementedClosing is not null)
        {
            return "this";
        }

        var links = ConformanceAnalyzer.ReceiverChain(owner).ToList();
        var declaring = links.FindIndex(link => ReferenceEquals(link.Type, answer.DeclaringType));
        if(declaring <= 0)
        {
            return "this";
        }

        var called = spelled(answer, links[declaring].Substitution);
        return links.Take(declaring).Any(link => link.Type.MethodsList.Exists(own => own.ImplementedClosing is null && own.Name == answer.Name && spelled(own, link.Substitution) == called))
            ? $"(({TypeNameEmitter.Emit(TypeNameEmitter.Closed(links[declaring].Reached))})this)"
            : "this";

        static string spelled(Method method, TypeSubstitution chain)
        {
            using var closed = TypeNameEmitter.Substituting(chain);
            return $"{AnsweringName(method)}({ValueRouteEmitter.Spelled(method)})";
        }
    }

    private static string AnsweringName(Method answer)
    {
        return answer.ImplementedClosing is not null ? QualifiedCall.HiddenName(answer) : DistinctName(answer) ?? IdentifierSpelling.Of(answer.Name);
    }

    /// <summary>
    /// A call to an abstract's <c>ToString()</c> on a struct whose own <c>ToString()</c> answers it and is declared under
    /// the backend's name (<see cref="ValueRouteEmitter.RenamesToString"/>), such as a default restated into the struct,
    /// goes to that method by its name; C# would otherwise bind the bare name to the override that prints the old type name.
    /// </summary>
    public static string? RenamedAnswerName(Method? method, IMistType? held)
    {
        var member = method?.SourceDeclaration ?? method;

        if(member is not { Name: "ToString", Modifiers.IsStatic: false, ParametersList.Count: 0, TypeParametersList.Count: 0, DeclaringType: AbstractType definition }
            || AbstractClosingEmitter.Slots(definition).Count > 0
            || Bounds(held).Select(Definition).OfType<ConcreteType>().FirstOrDefault() is not { } concrete
            || concrete.MethodsList.Find(ValueRouteEmitter.RenamesToString) is not { } renamed)
        {
            return null;
        }

        var fillers = ConformanceAnalyzer.Fillers(concrete).ToList();
        IEnumerable<IMistType> closings = definition.TypeParametersList.Count == 0 ? [definition] : ConversionClassifier.ClosingsOf(concrete, definition);

        return closings.Any(closing => AnsweredBy(member, closing, fillers, concrete, renamed)) ? DistinctName(renamed) : null;
    }

    private static bool AnsweredBy(Method member, IMistType closing, List<ConformanceAnalyzer.Filler> fillers, ConcreteType concrete, Method renamed)
    {
        var substitution = closing is ConstructedType constructed ? TypeSubstitution.ForReceiver(constructed) : TypeSubstitution.Empty;
        return ReferenceEquals(ConformanceAnswers.Method(member, substitution, fillers, mappings: null, interner: null, concrete)?.Member, renamed);
    }

    public static IEnumerable<IMistType> Bounds(IMistType? type)
    {
        if(type is null)
        {
            yield break;
        }

        var receiving = SlotReads.Receiving(type);
        yield return receiving;

        foreach(var constraint in (receiving as TypeParameter)?.ConstraintsList.OfType<TypeConstraint>() ?? [])
        {
            foreach(var bound in Bounds(constraint.ConstraintType))
            {
                yield return bound;
            }
        }
    }

    private static IMistType? Definition(IMistType? type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }

    public static bool EmitDispatchers(MemberType type, HashSet<(Method Slot, string Signature)> explicitDispatchers, CSharpWriter writer, DiagnosticBag diagnostics,
        VariadicUseRegistry? uses = null)
    {
        if(type is not ConcreteType concrete)
        {
            return false;
        }

        var written = false;
        var fillers = ConformanceAnalyzer.Fillers(concrete).ToList();

        foreach(var (spelled, definition, closings) in AbstractClosingEmitter.Answered(concrete, typeRouted: true))
        {
            using var filled = SlotLift.Filling(definition, concrete) is { } fill ? TypeNameEmitter.Substituting(fill) : null;
            var valueRouted = AbstractClosingEmitter.Slots(definition).Count > 0;
            var members = Members(concrete, definition, closings, fillers);
            var hosted = valueRouted ? members.Exists(each => each.NeedsHostedDefault(concrete)) || DispatchedFromCopy(concrete, members) : members.Exists(each => each.Shadowed);
            var emitted = members.FindAll(each => valueRouted || each.Shadowed || (hosted && each.Member.Body is not null));
            var routes = hosted ? new Routes(concrete, spelled, closings[0], KeptByRoute(emitted, closings[0])) : null;

            foreach(var each in emitted)
            {
                foreach(var width in TypeEmitter.RestatedWidths(each.Member, uses, concrete))
                {
                    using var specialized = width?.Enter();
                    foreach(var arguments in Copies(each.Member, definition, closings[0]))
                    {
                        using var copy = TypeEmitter.Copying(each.Member, answer: null, arguments);
                        if(Emit(each, spelled, concrete, routes, explicitly: valueRouted || each.Shadowed, writer, diagnostics) is { } signature)
                        {
                            _ = explicitDispatchers.Add((each.Member, signature));
                        }

                        written = true;
                    }
                }
            }

            written |= valueRouted && ClosingProperties.EmitAnswers(concrete, spelled, definition, closings, fillers, writer, diagnostics);

            foreach(var bridge in valueRouted ? definition.PropertiesList.Select(property => Bridged(concrete, spelled, property, fillers)).OfType<string>() : [])
            {
                writer.WriteLine(bridge);
                written = true;
            }
        }

        return written;
    }

    private static List<IReadOnlyList<IMistType>?> Copies(Method member, AbstractType definition, IMistType closing)
    {
        if(!UnionSpecialization.SpecializeAll)
        {
            return [null];
        }

        using var receiver = TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(closing as ConstructedType));
        return [.. UnionSpecialization.RestatedCopies(member, definition)];
    }

    /// <summary>
    /// A struct's own <c>ToString()</c> is declared under the backend's name (<see cref="ValueRouteEmitter.RenamesToString"/>),
    /// so the override that prints the struct's old name would answer an abstract's <c>ToString()</c> implicitly. Each such
    /// member it answers is implemented explicitly instead, forwarding to it; a value-routed abstract's already are, and a
    /// mapped one is <see cref="ConformanceEmitter"/>'s.
    /// </summary>
    public static void EmitRenamedAnswers(MemberType type, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(type is not ConcreteType concrete || concrete.MethodsList.Find(ValueRouteEmitter.RenamesToString) is not { } renamed)
        {
            return;
        }

        var fillers = ConformanceAnalyzer.Fillers(concrete).ToList();
        var mapped = AbsorbedAbstracts.Mappings(concrete).OfType<MethodMapping>().Select(mapping => mapping.Target.SourceDeclaration ?? mapping.Target).ToList();
        var written = new HashSet<string>(StringComparer.Ordinal);

        foreach(var definition in AbstractClosingEmitter.Reached(concrete).Where(definition => AbstractClosingEmitter.Slots(definition).Count == 0))
        {
            IEnumerable<IMistType> closings = definition.TypeParametersList.Count == 0 ? [definition] : ConversionClassifier.ClosingsOf(concrete, definition);
            var members = definition.MethodsList.Where(member => member is { Name: "ToString", Modifiers.IsStatic: false, ParametersList.Count: 0, TypeParametersList.Count: 0 }
                && !mapped.Exists(target => ReferenceEquals(target, member))).ToList();

            foreach(var closing in closings)
            {
                var substitution = closing is ConstructedType constructed ? TypeSubstitution.ForReceiver(constructed) : TypeSubstitution.Empty;
                var spelled = TypeNameEmitter.Emit(SlotLift.Base(closing, concrete) ?? closing);

                foreach(var member in members.Where(member => AnsweredBy(member, closing, fillers, concrete, renamed)))
                {
                    if(written.Add(spelled))
                    {
                        using(TypeNameEmitter.Substituting(substitution))
                        {
                            writer.WriteLine($"{MethodEmitter.EmitSignature(member, diagnostics, $"{spelled}.{IdentifierSpelling.Of(member.Name)}")} => this.{DistinctName(renamed)}();");
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// A property whose type the interface spells at the abstract's own slot, where the answering property spells it at
    /// the type's: a struct closing is a C# type per refinement, so the two differ, and the explicit implementation
    /// converts between them.
    /// </summary>
    private static string? Bridged(ConcreteType owner, string spelled, Property slot, List<ConformanceAnalyzer.Filler> fillers)
    {
        if(slot.Modifiers.IsStatic || ClosingProperties.IsKeyed(slot)
            || AbsorbedAbstracts.Mappings(owner).OfType<PropertyMapping>().Any(mapping => ReferenceEquals(mapping.Target, slot))
            || fillers.Find(filler => filler.Property is { } property && property.Name == slot.Name) is not { Property: { } answer } found)
        {
            return null;
        }

        var declared = TypeNameEmitter.Emit(slot.Type);
        string held;

        using(TypeNameEmitter.Substituting(found.Substitution))
        {
            held = TypeNameEmitter.Emit(answer.Type);
        }

        if(declared == held)
        {
            return null;
        }

        var name = IdentifierSpelling.Of(slot.Name);
        var accessors = new List<string>(2);

        if(slot.Getter is not null)
        {
            accessors.Add($"get => this.{name};");
        }

        if(slot.Setter is not null)
        {
            accessors.Add($"set => this.{name} = value;");
        }

        return $"{declared} {spelled}.{name} {{ {string.Join(" ", accessors)} }}";
    }

    public static bool Dispatches(ConcreteType type, MethodMapping mapping)
    {
        return Dispatched(mapping.Target) && AbstractClosingEmitter.Answered(type).Any(each => ReferenceEquals(each.Definition, Definition(mapping.Declarer)));
    }

    private static ConformanceDeclaration? Mapped(ConcreteType type, ConstructedType closing, Method slot)
    {
        foreach(var (owner, substitution) in QualifiedAnswers.Qualifying(type, closing, slot, TypeSubstitution.ForReceiver(closing), interner: null, writer: null))
        {
            foreach(var conformance in owner.ConformancesList)
            {
                if(ConformanceAnalyzer.ReachedTypes([substitution.Apply(conformance.AbstractType, interner: null)], interner: null, owner, substitution)
                    .Any(each => each.Type.FullyQualifiedName == closing.FullyQualifiedName))
                {
                    return conformance;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Only a call on the struct itself, inside its private copy of a default, takes the route of the closings that copy
    /// serves; a call on any other value goes through the interface, at the closing that value holds.
    /// </summary>
    public static string? RouteName(Method? method, Expression? receiver)
    {
        var declared = method?.SourceDeclaration ?? method;

        return routing is { } routes && receiver is null or ThisExpression && declared is not null && routes.Kept.ContainsKey(declared)
            ? RouteName(declared, routes.Spelled)
            : StructRoute(method, receiver) is { } sibling ? RouteName(declared!, sibling.Routes.Spelled) : null;
    }

    public static string? CopiedSlot(IMistType type, DiagnosticBag diagnostics)
    {
        return routing is not null && type is TypeParameter { IsDependent: true } slot && !SlotRoutes.IsValueRouted(slot)
            && TypeNameEmitter.Closed(slot) is var closed && !ReferenceEquals(closed, slot)
            ? BodyEmitter.SlotValue(closed, diagnostics)
            : null;
    }

    private static string? Emit(Answering answering, string spelled, ConcreteType owner, Routes? routes, bool explicitly, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var (member, answers) = (answering.Member, answering.Answers);
        var hosted = routes is not null;
        var kept = routes?.Kept[member] ?? [];
        var factories = KeptFactories(kept, answers[0].Closing);
        string signature;
        string route;
        var routeName = TypeEmitter.AtWidths(member, RouteName(member, spelled));
        List<string> keptAt;
        List<string> constraints;

        using(TypeNameEmitter.Substituting(Keeping(TypeSubstitution.ForReceiver(answers[0].Closing), [.. AbstractClosingEmitter.Slots(member.DeclaringType)]), abstractSignature: true))
        {
            signature = MethodEmitter.EmitSignature(member, diagnostics, $"{spelled}.{TypeEmitter.AtWidths(member, OverloadNames.Spelled(member))}");
            keptAt = kept.ConvertAll(TypeNameEmitter.Emit);
        }

        using(TypeNameEmitter.Substituting(Keeping(TypeSubstitution.ForReceiver(answers[0].Closing), kept), abstractSignature: true))
        {
            route = WithKept(MethodEmitter.EmitSignature(member, diagnostics, routeName), routeName, kept, factories);
            constraints = [.. MethodEmitter.ConstraintLines(member), .. ConstraintEmitter.Lines(kept, liftSlots: true)];
        }

        var returning = Returning(signature);
        var groups = answers.GroupBy(each => each.Answer, ReferenceEqualityComparer.Instance).ToList();
        var slots = AbstractClosingEmitter.Slots(member.DeclaringType);
        var copy = hosted ? $"this.{TypeEmitter.AtWidths(member, CopyName(member, spelled))}{KeptTypeArguments(kept.ConvertAll(DependentCarrierNames.Parameter), MethodEmitter.ForwardingTypeArguments(member))}"
            : RestatedName(member) is { } restated && DefaultMemberDuplication.Restates(owner, member) ? $"this.{TypeEmitter.AtWidths(member, restated)}"
            : $"(({spelled})this).{DefaultName(member)}";

        if(hosted)
        {
            if(explicitly)
            {
                writer.WriteLine(signature);

                using(writer.Block())
                {
                    writer.WriteLine($"{returning}this.{routeName}{KeptTypeArguments(keptAt, MethodEmitter.ForwardingTypeArguments(member))}"
                        + $"({Joined([.. keptAt.Select(each => $"default({each})!"), .. ConstructorWitnesses.Arguments(factories, answers[0].Closing)], DefaultArguments(member))});");
                }

                writer.WriteBlankLine();
            }

            TypeEmitter.WriteHeader($"{(SharesRoute(owner, answering) ? "internal" : "private")} {route}", constraints, writer);
        }
        else
        {
            writer.WriteLine(signature);
        }

        using(writer.Block())
        {
            for(var i = 0; i < groups.Count; i++)
            {
                var call = groups[i].Key is Method answer && !Defaults(member, answer)
                    ? RoutedAnswer(owner, member, answer, returning, groups[i].First().Closing, kept)
                    : member.Body is not null && hosted
                        ? $"{returning}{copy}({Joined([.. kept.Select(KeptName), .. ConstructorWitnesses.Names(factories)], DefaultArguments(member))});"
                    : member.Body is not null
                        ? $"{returning}{copy}{MethodEmitter.ForwardingTypeArguments(member)}({DefaultArguments(member)});"
                        : Fallback(member, returning, diagnostics);

                if(i == groups.Count - 1)
                {
                    writer.WriteLine(call);
                    break;
                }

                var tests = groups[i].Select(each => string.Join(" && ", slots.Select(slot => $"{SlotRoutes.Hidden(slot)} == {AbstractClosingEmitter.Value(each.Closing, slot, diagnostics)}")));
                writer.WriteLine($"if({string.Join(" || ", tests.Select(test => slots.Count > 1 ? $"({test})" : test))})");

                using(writer.Block())
                {
                    writer.WriteLine(call);

                    if(returning.Length == 0)
                    {
                        writer.WriteLine("return;");
                    }
                }
            }
        }

        if(hosted && member.Body is not null && answering.SomeDefault)
        {
            writer.WriteBlankLine();
            EmitCopy(member, owner, routes!, answers[0].Closing, writer, diagnostics);
        }

        return explicitly ? signature : null;
    }

    private static bool Defaults(Method member, Method? answer)
    {
        return answer is null || ReferenceEquals(answer.SourceDeclaration ?? answer, member);
    }

    private static void EmitCopy(Method member, ConcreteType owner, Routes routes, ConstructedType closing, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var parameters = closing.Definition is AbstractType definition ? definition.TypeParametersList : [];
        var slots = AbstractClosingEmitter.Slots(member.DeclaringType);
        var kept = routes.Kept[member];
        var factories = KeptFactories(kept, closing);
        var types = TypeSubstitution.ForParameters(parameters, [.. parameters.Select(parameter =>
            slots.Contains(parameter) || kept.Contains(parameter) || parameter.Ordinal >= closing.TypeArguments.Count ? null : closing.TypeArguments[parameter.Ordinal])]);

        var substitution = Keeping(types, kept);
        using(TypeNameEmitter.Substituting(substitution, abstractSignature: true))
        {
            var name = TypeEmitter.AtWidths(member, CopyName(member, routes.Spelled));
            var signature = WithKept(MethodEmitter.EmitSignature(member, diagnostics, name), name, kept, factories);
            TypeEmitter.WriteHeader($"private {(member.Modifiers.IsAsync ? "async " : "")}{signature}",
                [.. MethodEmitter.ConstraintLines(member), .. ConstraintEmitter.Lines(kept, liftSlots: true)], writer);
        }

        using(TypeNameEmitter.Substituting(substitution))
        using(writer.Block())
        using(Routing(routes))
        using(ConstructorWitnesses.SupplyingAbstractFactories(factories))
        {
            TypeEmitter.EmitDefaultBody(member, writer, diagnostics, owner);
        }
    }

    public static string DefaultName(Method member)
    {
        return Unspellable([Own(member), "Default"]);
    }

    private static string CopyName(Method member, string spelled)
    {
        return Unspellable([Own(member), "Default", Mangled(spelled)]);
    }

    private static string RouteName(Method member, string spelled)
    {
        return Unspellable([Own(member), "Dispatch", Mangled(spelled)]);
    }

    private static string Own(Method member)
    {
        return OverloadNames.Of(member) ?? member.Name;
    }

    private static string Unspellable(IEnumerable<string> parts)
    {
        return string.Join(Mark, parts);
    }

    private static IDisposable Routing(Routes routes)
    {
        var outer = routing;
        routing = routes;
        return new RoutingScope(outer);
    }

    public static string DefaultArguments(Method member, Func<Parameter, string?>? spell = null)
    {
        var forwarded = MethodEmitter.ForwardingArguments(member, member, spell: spell);
        return string.Join(", ", HiddenSlots(member).Select(SlotRoutes.Hidden).Append(forwarded).Where(argument => argument.Length > 0));
    }

    public static string Returning(string signature)
    {
        return signature.StartsWith("void ", StringComparison.Ordinal) ? "" : signature.StartsWith("ref ", StringComparison.Ordinal) ? "return ref " : "return ";
    }

    private static string RoutedAnswer(ConcreteType owner, Method slot, Method answer, string returning, ConstructedType closing, List<TypeParameter> kept)
    {
        var call = ForwardAnswer(owner, slot, answer, closing, kept);
        var lead = returning.Length == 0 ? "" : "return ";
        return $"{lead}{GenericReadonlyLoan.ForwardedResult(slot, answer, call)};";
    }

    private static string Fallback(Method member, string returning, DiagnosticBag diagnostics)
    {
        EmissionDiagnostics.Report(diagnostics, "dispatch to a default", member.Name, member.DeclarationNode);
        return returning.Length == 0 ? "return;" : $"{returning}default!;";
    }

    private static string Mangled(string spelled)
    {
        var letters = spelled.Select(character => char.IsLetterOrDigit(character) ? character : '_').ToArray();
        return string.Join("_", new string(letters).Split('_', StringSplitOptions.RemoveEmptyEntries));
    }

    private sealed record Routes(ConcreteType Owner, string Spelled, ConstructedType Closing, Dictionary<Method, List<TypeParameter>> Kept);

    private sealed record Answering(Method Member, List<(ConstructedType Closing, Method? Answer)> Answers, bool Shadowed)
    {
        public bool AllDefault => Answers.TrueForAll(each => Defaults(Member, each.Answer));

        public bool SomeDefault => Answers.Exists(each => Defaults(Member, each.Answer));

        public bool Uniform => !SomeDefault && Answers.TrueForAll(each => ReferenceEquals(each.Answer, Answers[0].Answer));

        public bool NeedsHostedDefault(ConcreteType owner)
        {
            return Member.Body is not null && SomeDefault && !DefaultMemberDuplication.Restates(owner, Member)
                && (owner is StructType || Answers.Exists(each => Defaults(Member, each.Answer)
                    && BodyEmitter.NeedsClosedConstruction(Member, TypeSubstitution.ForReceiver(each.Closing))));
        }

        public static Answering Of(Method member, List<(ConstructedType Closing, Method? Answer)> answers, ConcreteType owner, bool valueRouted)
        {
            var declared = valueRouted ? [] : Declared(owner, member.Name);

            return new Answering(member, answers, (!valueRouted && (OverloadNames.Of(member) is not null || answers.Exists(each => OverloadNames.Of(each.Answer) is not null)))
                || (declared.Count > 0 && answers.Exists(each => Collides(member, each.Closing, each.Answer, declared))));
        }

        private static bool Collides(Method member, ConstructedType closing, Method? answer, List<(Method Method, string Spelled)> declared)
        {
            string spelled;

            using(TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(closing)))
            {
                spelled = ValueRouteEmitter.Spelled(member);
            }

            return declared.Exists(other => !ReferenceEquals(other.Method.SourceDeclaration ?? other.Method, answer?.SourceDeclaration ?? answer)
                && other.Spelled == spelled);
        }

        private static List<(Method Method, string Spelled)> Declared(ConcreteType owner, string name)
        {
            var declared = new List<(Method, string)>();
            var bases = new Stack<IDisposable>();

            try
            {
                for(IMistType? type = owner; (type is ConstructedType constructed ? constructed.Definition : type) is ConcreteType each; type = each.BaseType)
                {
                    if(type is ConstructedType reached)
                    {
                        bases.Push(TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(reached)));
                    }

                    declared.AddRange(each.MethodsList.Where(other => other is { Modifiers.IsStatic: false, ImplementedClosing: null } && other.Name == name && DistinctName(other) is null)
                        .Select(other => (other, ValueRouteEmitter.Spelled(other))));
                }
            }
            finally
            {
                while(bases.Count > 0)
                {
                    bases.Pop().Dispose();
                }
            }

            return declared;
        }
    }

    private sealed class RoutingScope(Routes? outer) : IDisposable
    {
        public void Dispose()
        {
            routing = outer;
        }
    }
}