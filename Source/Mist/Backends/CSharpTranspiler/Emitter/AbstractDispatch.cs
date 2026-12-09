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
/// A member of a value-routed abstract that may differ by value (runtime-dependent-values design, <em>Identity by
/// value: unions and abstracts</em>): a method whose parameters name the abstract's dependent slot, or one with a
/// default body, which reads the slot of the closing it is called through. There is one C# interface member for
/// every closing, so it takes the abstract's slot values as hidden leading parameters, as a value-routed method
/// does, and a caller passes the values of the closing it calls through. Each implementing type answers it with a
/// dispatcher that calls its implementation for those values; implementations that coincide in C# take distinct
/// names derived from their own Mist signatures, so a call that names one directly spells that name. A closing
/// the abstract's default answers is dispatched to the default's non-virtual copy, with the same slot values; a
/// struct holds its own private copy instead, spelled with the type arguments its closings share, because a call
/// through the interface runs on a boxed copy of the struct and loses whatever the default changes. A method the type
/// declares that has the C# name and parameters of an interface member at a closing it does not answer would be taken
/// by C# as that member's implementation, so the member is implemented explicitly; for an abstract whose dependent slot
/// stays in the C# type, that is the one case it is dispatched here, through the type's own copy of the default.
/// The same coincidence would let a type's public restated copy of the default hide, or collide with, a method the
/// type declares or inherits, so that copy takes its own name too, and a call on a concrete receiver spells it.
/// </summary>
internal static class AbstractDispatch
{
    [ThreadStatic]
    private static Routes? routing;

    public static bool Dispatched(Method? method)
    {
        var declared = method?.SourceDeclaration ?? method;

        if(declared is not { Modifiers.IsStatic: false, TypeParametersList.Count: 0, DeclaringType: AbstractType definition })
        {
            return false;
        }

        var slots = AbstractClosingEmitter.Slots(definition);
        return slots.Count > 0
            && (declared.Body is not null || declared.ParametersList.Exists(parameter => slots.Any(slot => TypeParameterOccurrences.Mentions(parameter.Type, slot))));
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

    public static List<string> Values(Method method, Expression? receiver, IMistType? enclosing, DiagnosticBag? diagnostics, string? bound = null)
    {
        if(Closing(method, receiver, enclosing) is not { } closing || Answer(method, Held(receiver, enclosing)) is not null)
        {
            return [];
        }

        var read = bound ?? (receiver is null ? "this" : BodyEmitter.RenderAt(receiver, BodyEmitter.PostfixPrecedence, diagnostics ?? new DiagnosticBag()));
        return [.. AbstractClosingEmitter.Slots(closing.Definition).Select(slot => AbstractClosingEmitter.Read(closing, slot, read, diagnostics))];
    }

    public static bool ReadsReceiver(Method method, Expression receiver)
    {
        return Closing(method, receiver, enclosing: null) is { } closing && Answer(method, receiver.Type) is null
            && AbstractClosingEmitter.Slots(closing.Definition).Any(slot => AbstractClosingEmitter.OneValue(closing, slot, diagnostics: null) is null);
    }

    public static string? DistinctName(Method? method)
    {
        if(method is not { Modifiers.IsStatic: false, DeclaringType: ConcreteType owner } || !Answers(owner, method))
        {
            return null;
        }

        var spelled = ValueRouteEmitter.Spelled(method);
        var coinciding = owner.MethodsList.Exists(other => !ReferenceEquals(other, method) && other.Name == method.Name && ValueRouteEmitter.Spelled(other) == spelled);

        return coinciding ? $"{IdentifierSpelling.Of(method.Name)}__{string.Join("__", method.ParametersList.Select(parameter => Mangled(TypeDisplay.Mist(parameter.Type))))}" : null;
    }

    public static string? RestatedName(Method member, ConcreteType owner)
    {
        if(!Dispatched(member) || (member.SourceDeclaration ?? member).DeclaringType is not AbstractType definition)
        {
            return null;
        }

        var declared = Answering.Occupied(owner, member);

        if(declared.Count == 0 || !ConversionClassifier.ClosingsOf(owner, definition).Any(closing => Answering.Collides(member, closing, answer: null, declared)))
        {
            return null;
        }

        var renamed = DefaultMemberDuplication.Rivals(owner, member, own: true).Any(rival => Dispatched(rival.Method) && RestatedName(rival.Method, owner) is not null);
        return renamed ? $"{DefaultName(member)}__Restated__{Mangled(definition.Name)}" : $"{DefaultName(member)}__Restated";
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
        return Restating(method, receiver) is { } owner ? RestatedName((method?.SourceDeclaration ?? method)!, owner) : null;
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
            || Definition(receiving) is not ConcreteType concrete || Restating(member, receiving) is not null
            || ConversionClassifier.ClosingsOf(concrete, definition).DistinctBy(closing => closing.FullyQualifiedName, StringComparer.Ordinal).Count() != 1
            || SlotReads.Closing(receiving, definition) is not { } closing)
        {
            return null;
        }

        var answer = ConformanceAnswers.Method(member, TypeSubstitution.ForReceiver(closing), ConformanceAnalyzer.Fillers(concrete).ToList(), mappings: null, interner: null, concrete)?.Member;
        return Defaults(member, answer) ? null : answer;
    }

    public static string? AnswerName(Method? method, IMistType? held)
    {
        return Answer(method, held) is { } answer ? DistinctName(answer) ?? IdentifierSpelling.Of(answer.Name) : null;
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

    public static bool EmitDispatchers(MemberType type, CSharpWriter writer, DiagnosticBag diagnostics)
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
                .Select(member => Answering.Of(member, closings.ConvertAll(closing => (closing, ConformanceAnswers.Method(
                    member, TypeSubstitution.ForReceiver(closing), fillers, mappings: null, interner: null, concrete)?.Member)), concrete))
                .Where(each => valueRouted || each.Answers.TrueForAll(answer => answer.Answer is not null || each.Member.Body is not null)).ToList();
            var hosted = valueRouted
                ? concrete is StructType && members.Exists(each => each.Member.Body is not null && each.SomeDefault && (!each.AllDefault || each.Shadowed))
                : members.Exists(each => each.Shadowed);
            var emitted = members.FindAll(each => each.Shadowed || (valueRouted && !each.AllDefault) || (hosted && each.Member.Body is not null));
            var routes = hosted ? new Routes(spelled, emitted.ConvertAll(each => each.Member)) : null;

            foreach(var each in emitted)
            {
                Emit(each, spelled, routes, explicitly: each.Shadowed || (valueRouted && !each.AllDefault), writer, diagnostics);
                written = true;
            }
        }

        return written;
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

    private static void Emit(Answering answering, string spelled, Routes? routes, bool explicitly, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var (member, answers) = (answering.Member, answering.Answers);
        var hosted = routes is not null;
        string signature;
        string route;

        using(TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(answers[0].Closing)))
        {
            signature = MethodEmitter.EmitSignature(member, diagnostics, $"{spelled}.{IdentifierSpelling.Of(member.Name)}");
            route = MethodEmitter.EmitSignature(member, diagnostics, RouteName(member, spelled));
        }

        var returning = Returning(signature);
        var groups = answers.GroupBy(each => each.Answer, ReferenceEqualityComparer.Instance).ToList();
        var slots = AbstractClosingEmitter.Slots(member.DeclaringType);

        if(hosted)
        {
            if(explicitly)
            {
                writer.WriteLine(signature);

                using(writer.Block())
                {
                    writer.WriteLine($"{returning}this.{RouteName(member, spelled)}({DefaultArguments(member)});");
                }

                writer.WriteBlankLine();
            }

            writer.WriteLine($"private {route}");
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
                    ? $"{returning}this.{DistinctName(answer) ?? IdentifierSpelling.Of(answer.Name)}({MethodEmitter.ForwardingArguments(member, answer)});"
                    : member.Body is not null
                        ? $"{returning}{(hosted ? $"this.{CopyName(member, spelled)}" : $"(({spelled})this).{DefaultName(member)}")}({DefaultArguments(member)});"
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
            EmitCopy(member, routes!, answers[0].Closing, writer, diagnostics);
        }
    }

    private static bool Defaults(Method member, Method? answer)
    {
        return answer is null || ReferenceEquals(answer.SourceDeclaration ?? answer, member);
    }

    private static void EmitCopy(Method member, Routes routes, ConstructedType closing, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var parameters = closing.Definition is AbstractType definition ? definition.TypeParametersList : [];
        var slots = AbstractClosingEmitter.Slots(member.DeclaringType);
        var types = TypeSubstitution.ForParameters(parameters, [.. parameters.Select(parameter =>
            slots.Contains(parameter) || parameter.Ordinal >= closing.TypeArguments.Count ? null : closing.TypeArguments[parameter.Ordinal])]);

        using(TypeNameEmitter.Substituting(types))
        {
            var signature = MethodEmitter.EmitSignature(member, diagnostics, CopyName(member, routes.Spelled));
            writer.WriteLine($"private {(member.Modifiers.IsAsync ? "async " : "")}{signature}");

            using(writer.Block())
            using(Routing(routes))
            {
                TypeEmitter.EmitDefaultBody(member, writer, diagnostics);
            }
        }
    }

    public static string DefaultName(Method member)
    {
        return $"{IdentifierSpelling.Of(member.Name)}__Default";
    }

    private static string CopyName(Method member, string spelled)
    {
        return $"{DefaultName(member)}__{Mangled(spelled)}";
    }

    private static string RouteName(Method member, string spelled)
    {
        return $"{IdentifierSpelling.Of(member.Name)}__Dispatch__{Mangled(spelled)}";
    }

    private static IDisposable Routing(Routes routes)
    {
        var outer = routing;
        routing = routes;
        return new RoutingScope(outer);
    }

    public static string DefaultArguments(Method member)
    {
        var forwarded = MethodEmitter.ForwardingArguments(member, member);
        return string.Join(", ", HiddenSlots(member).Select(SlotRoutes.Hidden).Append(forwarded).Where(argument => argument.Length > 0));
    }

    public static string Returning(string signature)
    {
        return signature.StartsWith("void ", StringComparison.Ordinal) ? "" : signature.StartsWith("ref ", StringComparison.Ordinal) ? "return ref " : "return ";
    }

    private static string Fallback(Method member, string returning, DiagnosticBag diagnostics)
    {
        EmissionDiagnostics.Report(diagnostics, "dispatch to a default", member.Name, member.DeclarationNode);
        return returning.Length == 0 ? "return;" : $"{returning}default!;";
    }

    private static bool Answers(ConcreteType owner, Method method)
    {
        return SlotFillers.Answers(owner).Any(each => ReferenceEquals(each.Filler, method) && Dispatched(each.Slot));
    }

    private static string Mangled(string spelled)
    {
        var letters = spelled.Select(character => char.IsLetterOrDigit(character) ? character : '_').ToArray();
        return string.Join("_", new string(letters).Split('_', StringSplitOptions.RemoveEmptyEntries));
    }

    private sealed record Routes(string Spelled, List<Method> Members);

    private sealed record Answering(Method Member, List<(ConstructedType Closing, Method? Answer)> Answers, bool Shadowed)
    {
        public bool AllDefault => Answers.TrueForAll(each => Defaults(Member, each.Answer));

        public bool SomeDefault => Answers.Exists(each => Defaults(Member, each.Answer));

        public static Answering Of(Method member, List<(ConstructedType Closing, Method? Answer)> answers, ConcreteType owner)
        {
            var declared = Dispatched(member) ? Occupied(owner, member) : Declared(owner, member.Name);

            return new Answering(member, answers, declared.Count > 0 && answers.Exists(each => Collides(member, each.Closing, each.Answer, declared)));
        }

        public static bool Collides(Method member, ConstructedType closing, Method? answer, List<(Method Method, string Spelled)> declared)
        {
            string spelled;

            using(TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(closing)))
            {
                spelled = InterfaceSpelling(member);
            }

            return declared.Exists(other => !ReferenceEquals(other.Method.SourceDeclaration ?? other.Method, answer?.SourceDeclaration ?? answer)
                && other.Spelled == spelled);
        }

        public static List<(Method Method, string Spelled)> Occupied(ConcreteType owner, Method member)
        {
            var occupied = Declared(owner, member.Name);
            var bases = new Stack<IDisposable>();

            try
            {
                for(IMistType? type = owner; (type is ConstructedType constructed ? constructed.Definition : type) is ConcreteType each; type = each.BaseType)
                {
                    if(type is ConstructedType reached)
                    {
                        bases.Push(TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(reached)));
                    }

                    foreach(var rival in DefaultMemberDuplication.Rivals(each, member, own: ReferenceEquals(each, owner)))
                    {
                        if(Dispatched(rival.Method) && RestatedName(rival.Method, each) is not null)
                        {
                            continue;
                        }

                        using(TypeEmitter.Substituting(rival.Path))
                        {
                            occupied.Add((rival.Method, Dispatched(rival.Method) ? InterfaceSpelling(rival.Method) : ValueRouteEmitter.Spelled(rival.Method)));
                        }
                    }
                }
            }
            finally
            {
                while(bases.Count > 0)
                {
                    bases.Pop().Dispose();
                }
            }

            return occupied;
        }

        public static List<(Method Method, string Spelled)> Declared(ConcreteType owner, string name)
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

                    declared.AddRange(each.MethodsList.Where(other => other is { Modifiers.IsStatic: false } && other.Name == name && DistinctName(other) is null)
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

        private static string InterfaceSpelling(Method member)
        {
            var spelled = ValueRouteEmitter.Spelled(member);
            var hidden = HiddenSlots(member).Select(SlotRoutes.Keyword).ToList();
            var colon = spelled.IndexOf(':', StringComparison.Ordinal);
            var rest = spelled[(colon + 1)..];

            return hidden.Count == 0 ? spelled : $"{spelled[..colon]}:{string.Join(",", rest.Length == 0 ? hidden : [.. hidden, rest])}";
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