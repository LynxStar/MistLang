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
/// than one value, member by member</em>), which may differ by value: it may name the abstract's dependent slot, read
/// it in a default body, or be answered by different members at different closings. There is one C# interface member
/// for every closing, so it takes the abstract's slot values as hidden leading parameters, as a value-routed method
/// does, and a caller passes the values of the closing it calls through. Each implementing type answers every such
/// member with an explicit implementation that calls, for those values, the member that answers that closing, under
/// that member's own name, so C# never takes a member for an interface member by matching its name and signature. A
/// closing the abstract's default answers is dispatched to the type's restated copy of the default where it has one,
/// and otherwise to the default's non-virtual copy, with the same slot values; a struct with several closings holds
/// its own private copy instead, spelled with the type arguments its closings share, because a call through the
/// interface runs on a boxed copy of the struct and loses whatever the default changes. Every name the backend adds
/// here, and every name it gives a member the program wrote whose C# parameters coincide with another's, holds a
/// character Mist's identifiers cannot, so it can collide with no member the program declares or inherits. For an
/// abstract whose dependent slot stays in the C# type, a member is dispatched here only where a method the type
/// declares has its C# name and parameters at a closing it does not answer.
/// </summary>
internal static class AbstractDispatch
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

    public static ConstructedType? Closing(Method method, Expression? receiver, IMistType? enclosing)
    {
        if(!Dispatched(method) || (method.SourceDeclaration ?? method).DeclaringType is not AbstractType definition)
        {
            return null;
        }

        var held = receiver?.Type ?? enclosing;

        if(held is null || ReferenceEquals(held, definition) || RouteName(method, receiver) is not null)
        {
            return new ConstructedType(definition, definition.TypeParametersList);
        }

        return Bounds(held)
            .Select(bound => AbstractClosingEmitter.Closing(bound) is { } closing && ReferenceEquals(closing.Definition, definition)
                ? closing
                : SlotReads.Closing(bound, definition))
            .FirstOrDefault(found => found is not null);
    }

    public static List<string> Values(Method method, Expression? receiver, IMistType? enclosing, DiagnosticBag? diagnostics, string? bound = null)
    {
        if(Closing(method, receiver, enclosing) is not { } closing || Answer(method, Held(receiver, enclosing)) is not null)
        {
            return [];
        }

        var read = bound ?? (receiver is null ? "this" : BodyEmitter.RenderAt(receiver, BodyEmitter.PostfixPrecedence, diagnostics ?? new DiagnosticBag()));
        var kept = RouteName(method, receiver) is null || routing is not { } routes ? [] : Kept(method, routes.Closing).ConvertAll(parameter => $"default({TypeNameEmitter.Emit(parameter)})!");
        return [.. kept, .. AbstractClosingEmitter.Slots(closing.Definition).Select(slot => AbstractClosingEmitter.Read(closing, slot, read, diagnostics))];
    }

    public static bool ReadsReceiver(Method method, Expression receiver)
    {
        return Closing(method, receiver, enclosing: null) is { } closing && Answer(method, receiver.Type) is null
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
            for(var type = Definition(bound) as ConcreteType; type is not null; type = Definition(type.BaseType) as ConcreteType)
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

    public static IMistType? Held(Expression? receiver, IMistType? enclosing)
    {
        return receiver is null or ThisExpression ? enclosing ?? receiver?.Type : receiver.Type;
    }

    public static Method? Answer(Method? method, IMistType? held)
    {
        var member = method?.SourceDeclaration ?? method;

        if(member is null || !Dispatched(member) || member.DeclaringType is not AbstractType definition
            || Bounds(held).FirstOrDefault(bound => Definition(bound) is ConcreteType) is not { } receiving
            || Definition(receiving) is not ConcreteType concrete || Restating(member, receiving) is not null)
        {
            return null;
        }

        var fillers = ConformanceAnalyzer.Fillers(concrete).ToList();
        var closings = ConversionClassifier.ClosingsOf(concrete, definition).DistinctBy(closing => closing.FullyQualifiedName, StringComparer.Ordinal).ToList();
        var answers = closings.Count == 1 && SlotReads.Closing(receiving, definition) is { } only ? [only] : closings;
        var found = answers.ConvertAll(closing => ConformanceAnswers.Method(member, TypeSubstitution.ForReceiver(closing), fillers, mappings: null, interner: null, concrete)?.Member);

        return found.Count == 0 || Defaults(member, found[0]) || found.Exists(answer => !ReferenceEquals(answer, found[0])) ? null : found[0];
    }

    public static string? AnswerName(Method? method, IMistType? held)
    {
        return Answer(method, held) is { } answer ? DistinctName(answer) ?? IdentifierSpelling.Of(answer.Name) : null;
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

    public static bool EmitDispatchers(MemberType type, HashSet<(Method Slot, string Signature)> explicitDispatchers, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(type is not ConcreteType concrete)
        {
            return false;
        }

        var written = false;
        var fillers = ConformanceAnalyzer.Fillers(concrete).ToList();

        foreach(var (spelled, definition, closings) in AbstractClosingEmitter.Answered(concrete, typeRouted: true))
        {
            var valueRouted = AbstractClosingEmitter.Slots(definition).Count > 0;
            var members = definition.MethodsList.Where(member => valueRouted ? Dispatched(member) : member is { Modifiers.IsStatic: false, TypeParametersList.Count: 0 })
                .Where(member => valueRouted || !closings.Exists(closing => QualifiedAnswers.Method(
                    concrete, closing, member, TypeSubstitution.ForReceiver(closing), interner: null) is not null))
                .Select(member => Answering.Of(member, closings.ConvertAll(closing => (closing, ConformanceAnswers.Method(
                    member, TypeSubstitution.ForReceiver(closing), fillers, valueRouted ? Mapped(concrete, closing) : null, interner: null, concrete)?.Member)), concrete, valueRouted))
                .Where(each => each.Answers.TrueForAll(answer => answer.Answer is not null || each.Member.Body is not null)).ToList();
            var hosted = valueRouted
                ? concrete is StructType && members.Exists(each => each.Member.Body is not null && each.SomeDefault && !DefaultMemberDuplication.Restates(concrete, each.Member))
                : members.Exists(each => each.Shadowed);
            var emitted = members.FindAll(each => valueRouted || each.Shadowed || (hosted && each.Member.Body is not null));
            var routes = hosted ? new Routes(spelled, emitted.ConvertAll(each => each.Member), closings[0]) : null;

            foreach(var each in emitted)
            {
                if(Emit(each, spelled, concrete, routes, explicitly: valueRouted || each.Shadowed, writer, diagnostics) is { } signature)
                {
                    _ = explicitDispatchers.Add((each.Member, signature));
                }

                written = true;
            }

            foreach(var bridge in valueRouted ? definition.PropertiesList.Select(property => Bridged(concrete, spelled, property, fillers)).OfType<string>() : [])
            {
                writer.WriteLine(bridge);
                written = true;
            }
        }

        return written;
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
        var mapped = concrete.ConformancesList.SelectMany(conformance => conformance.Mappings.OfType<MethodMapping>()).Select(mapping => mapping.Target.SourceDeclaration ?? mapping.Target).ToList();
        var written = new HashSet<string>(StringComparer.Ordinal);

        foreach(var definition in AbstractClosingEmitter.Reached(concrete).Where(definition => AbstractClosingEmitter.Slots(definition).Count == 0))
        {
            IEnumerable<IMistType> closings = definition.TypeParametersList.Count == 0 ? [definition] : ConversionClassifier.ClosingsOf(concrete, definition);
            var members = definition.MethodsList.Where(member => member is { Name: "ToString", Modifiers.IsStatic: false, ParametersList.Count: 0, TypeParametersList.Count: 0 }
                && !mapped.Exists(target => ReferenceEquals(target, member))).ToList();

            foreach(var closing in closings)
            {
                var substitution = closing is ConstructedType constructed ? TypeSubstitution.ForReceiver(constructed) : TypeSubstitution.Empty;
                var spelled = TypeNameEmitter.Emit(closing);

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
        if(slot.Modifiers.IsStatic
            || owner.ConformancesList.Exists(conformance => conformance.Mappings.OfType<PropertyMapping>().Any(mapping => ReferenceEquals(mapping.Target, slot)))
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

    private static ConformanceDeclaration? Mapped(ConcreteType type, ConstructedType closing)
    {
        foreach(var (owner, _, substitution) in ConformanceAnalyzer.ReceiverChain(type))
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

        return routing is { } routes && receiver is null or ThisExpression && routes.Members.Exists(member => ReferenceEquals(member, declared))
            ? RouteName(declared!, routes.Spelled)
            : null;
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
        var kept = hosted ? Kept(member, answers[0].Closing) : [];
        string signature;
        string route;
        List<string> keptAt;
        List<string> constraints;

        using(TypeNameEmitter.Substituting(Keeping(TypeSubstitution.ForReceiver(answers[0].Closing), [.. AbstractClosingEmitter.Slots(member.DeclaringType)]), abstractSignature: true))
        {
            signature = MethodEmitter.EmitSignature(member, diagnostics, $"{spelled}.{OverloadNames.Spelled(member)}");
            keptAt = kept.ConvertAll(TypeNameEmitter.Emit);
        }

        using(TypeNameEmitter.Substituting(Keeping(TypeSubstitution.ForReceiver(answers[0].Closing), kept), abstractSignature: true))
        {
            route = WithKept(MethodEmitter.EmitSignature(member, diagnostics, RouteName(member, spelled)), RouteName(member, spelled), kept);
            constraints = [.. MethodEmitter.ConstraintLines(member), .. ConstraintEmitter.Lines(kept, liftSlots: true)];
        }

        var returning = Returning(signature);
        var groups = answers.GroupBy(each => each.Answer, ReferenceEqualityComparer.Instance).ToList();
        var slots = AbstractClosingEmitter.Slots(member.DeclaringType);
        var copy = hosted ? $"this.{CopyName(member, spelled)}{KeptTypeArguments(kept.ConvertAll(DependentCarrierNames.Parameter), MethodEmitter.ForwardingTypeArguments(member))}"
            : RestatedName(member) is { } restated && DefaultMemberDuplication.Restates(owner, member) ? $"this.{restated}"
            : $"(({spelled})this).{DefaultName(member)}";

        if(hosted)
        {
            if(explicitly)
            {
                writer.WriteLine(signature);

                using(writer.Block())
                {
                    writer.WriteLine($"{returning}this.{RouteName(member, spelled)}{KeptTypeArguments(keptAt, MethodEmitter.ForwardingTypeArguments(member))}"
                        + $"({Joined([.. keptAt.Select(each => $"default({each})!")], DefaultArguments(member))});");
                }

                writer.WriteBlankLine();
            }

            TypeEmitter.WriteHeader($"private {route}", constraints, writer);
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
                    ? RoutedAnswer(member, answer, returning)
                    : member.Body is not null && hosted
                        ? $"{returning}{copy}({Joined(kept.ConvertAll(KeptName), DefaultArguments(member))});"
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
        var kept = Kept(member, closing);
        var types = TypeSubstitution.ForParameters(parameters, [.. parameters.Select(parameter =>
            slots.Contains(parameter) || kept.Contains(parameter) || parameter.Ordinal >= closing.TypeArguments.Count ? null : closing.TypeArguments[parameter.Ordinal])]);

        var substitution = Keeping(types, kept);
        using(TypeNameEmitter.Substituting(substitution, abstractSignature: true))
        {
            var signature = WithKept(MethodEmitter.EmitSignature(member, diagnostics, CopyName(member, routes.Spelled)), CopyName(member, routes.Spelled), kept);
            TypeEmitter.WriteHeader($"private {(member.Modifiers.IsAsync ? "async " : "")}{signature}",
                [.. MethodEmitter.ConstraintLines(member), .. ConstraintEmitter.Lines(kept, liftSlots: true)], writer);
        }

        using(TypeNameEmitter.Substituting(substitution))
        using(writer.Block())
        using(Routing(routes))
        {
            TypeEmitter.EmitDefaultBody(member, writer, diagnostics, owner);
        }
    }

    /// <summary>
    /// The abstract's type parameters that the member's constraints name, directly or through one another's, where the
    /// closing's argument is no type C# takes as a constraint: a struct, a sealed or intrinsic class, a union or a
    /// tuple. A struct's private route and copy keep each as a type parameter of their own rather than spell it at the
    /// closing, and take a hidden value of it beside the slot values so that a call inside a copy, which names no type
    /// arguments, still lets C# infer it. An argument C# does take is spelled, so the route can still call a member of
    /// the struct's own that answers the closing under a constraint naming it.
    /// </summary>
    private static List<TypeParameter> Kept(Method member, ConstructedType closing)
    {
        var declared = member.SourceDeclaration ?? member;

        if(declared.DeclaringType is not AbstractType definition)
        {
            return [];
        }

        var slots = AbstractClosingEmitter.Slots(definition);
        var named = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        var pending = new Queue<TypeParameter>(declared.TypeParametersList);

        while(pending.TryDequeue(out var parameter))
        {
            foreach(var type in parameter.ConstraintsList.SelectMany(constraint => constraint switch
            {
                TypeConstraint typed => [typed.ConstraintType],
                ConstructorConstraint constructor => constructor.ParameterTypes,
                _ => [],
            }))
            {
                foreach(var found in TypeParameterOccurrences.In(type))
                {
                    if(definition.TypeParametersList.Exists(each => ReferenceEquals(each, found)) && !slots.Contains(found)
                        && (found.Ordinal >= closing.TypeArguments.Count || !Constrains(closing.TypeArguments[found.Ordinal])) && named.Add(found))
                    {
                        pending.Enqueue(found);
                    }
                }
            }
        }

        return [.. definition.TypeParametersList.Where(named.Contains)];
    }

    internal static bool Constrains(IMistType argument)
    {
        return argument switch
        {
            TypeParameter parameter => !SlotRoutes.IsValueRouted(parameter),
            ConstructedType constructed => constructed.Definition is AbstractType or ClassType { IsSealed: false, IsIntrinsic: false },
            AbstractType or ClassType { IsSealed: false, IsIntrinsic: false } => true,
            _ => false,
        };
    }

    private static TypeSubstitution Keeping(TypeSubstitution substitution, List<TypeParameter> kept)
    {
        return kept.Aggregate(substitution, (each, parameter) => each.With(parameter, parameter));
    }

    private static string WithKept(string signature, string name, List<TypeParameter> kept)
    {
        if(kept.Count == 0)
        {
            return signature;
        }

        var at = signature.IndexOf(name, StringComparison.Ordinal) + name.Length;
        var types = string.Join(", ", kept.Select(DependentCarrierNames.Parameter));
        var spliced = signature[at] == '<' ? signature.Insert(at + 1, $"{types}, ") : signature.Insert(at, $"<{types}>");
        var open = spliced.IndexOf('(', at) + 1;
        var hidden = string.Join(", ", kept.Select(parameter => $"{DependentCarrierNames.Parameter(parameter)} {KeptName(parameter)}"));

        return spliced.Insert(open, spliced[open] == ')' ? hidden : $"{hidden}, ");
    }

    private static string KeptName(TypeParameter parameter)
    {
        return Unspellable([DependentCarrierNames.Parameter(parameter), "Kept"]);
    }

    private static string KeptTypeArguments(List<string> kept, string forwarding)
    {
        return kept.Count == 0 ? forwarding : $"<{string.Join(", ", forwarding.Length == 0 ? kept : [.. kept, forwarding[1..^1]])}>";
    }

    private static string Joined(List<string> kept, string arguments)
    {
        return string.Join(", ", kept.Append(arguments).Where(argument => argument.Length > 0));
    }

    public static string RouteTypeArguments(string? name, string written)
    {
        return written.Length > 0 && routing is { } routes && Routed(name) is { } member && Kept(member, routes.Closing) is { Count: > 0 } kept
            ? KeptTypeArguments(kept.ConvertAll(TypeNameEmitter.Emit), written)
            : written;
    }

    private static Method? Routed(string? name)
    {
        return routing is { } routes && name is not null ? routes.Members.Find(member => RouteName(member, routes.Spelled) == name) : null;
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

    private static string RoutedAnswer(Method slot, Method answer, string returning)
    {
        var name = DistinctName(answer) ?? IdentifierSpelling.Of(answer.Name);
        var call = $"this.{name}{MethodEmitter.ForwardingTypeArguments(slot, answer)}({MethodEmitter.ForwardingArguments(slot, answer)})";
        if(AsyncPromotion.IsPromoted(answer))
        {
            call += ".GetAwaiter().GetResult()";
        }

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

    private sealed record Routes(string Spelled, List<Method> Members, ConstructedType Closing);

    private sealed record Answering(Method Member, List<(ConstructedType Closing, Method? Answer)> Answers, bool Shadowed)
    {
        public bool AllDefault => Answers.TrueForAll(each => Defaults(Member, each.Answer));

        public bool SomeDefault => Answers.Exists(each => Defaults(Member, each.Answer));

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