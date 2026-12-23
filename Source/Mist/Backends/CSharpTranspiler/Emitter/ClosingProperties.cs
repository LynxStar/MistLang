using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A property of a value-routed abstract that some type reaching two of its closings answers with a qualified member
/// (explicit-closing-implementations Requirement 7.1), or maps in a `with` block to different members at different closings
/// (runtime-dependent-values Requirement 11.2). One C# interface serves every closing and a C# property takes no
/// hidden parameter, so <see cref="AbstractDispatch"/>'s form is closed to it. The interface declares a C# indexer in the
/// property's place, whose one parameter, a key type of the property's own, holds the predicate of the closing the access
/// goes through, as <see cref="AbstractClosingEmitter"/>'s hidden reads take it. An indexer rather than a pair of methods,
/// because it stays a C# location: an assignment, a compound assignment and a reference are written on it as on the
/// property. No C# construct that looks for a count by name finds one declared so: a list pattern and an index from the end
/// read it through the key.
/// </summary>
internal sealed class ClosingProperties : IDisposable
{
    private const string Key = "\u01C0At";

    private const string At = "__at";

    [ThreadStatic]
    private static ClosingProperties? current;

    private readonly HashSet<Property> keyed;

    private ClosingProperties(IEnumerable<Property> keyed)
    {
        this.keyed = new HashSet<Property>(keyed, ReferenceEqualityComparer.Instance);
    }

    public static IDisposable Enter(ProgramModelClass model)
    {
        return Enter(model.TypesByFQN.Values.OfType<ConcreteType>());
    }

    public static IDisposable Enter(IEnumerable<ConcreteType> types)
    {
        current = new ClosingProperties(types.SelectMany(Discover));
        return current;
    }

    public void Dispose()
    {
        current = null;
    }

    public static bool Any => current?.keyed.Count > 0;

    public static bool IsKeyed(Property? property)
    {
        return property is not null && current?.keyed.Contains((Property)BaseMembers.Canonical(property)) == true;
    }

    public static bool IsKeyed(PropertyResult? member, IMistType? held)
    {
        return IsKeyed(member?.Property) && AbstractDispatch.Closing((AbstractType)member!.Property.DeclaringType!, held) is not null;
    }

    public static Property? Slot(Property member)
    {
        return member.ImplementedClosing is ConstructedType { Definition: AbstractType definition }
            ? definition.PropertiesList.Find(property => property.Name == member.Name)
            : null;
    }

    private static IEnumerable<Property> Discover(ConcreteType type)
    {
        foreach(var (closing, definition, substitution, _) in QualifiedAnswers.Reached(type))
        {
            if(AbstractClosingEmitter.Slots(definition).Count == 0 || !QualifiedAnswers.Splits(type, definition))
            {
                continue;
            }

            foreach(var property in definition.PropertiesList)
            {
                if(QualifiedAnswers.Property(type, closing, property, substitution, interner: null) is not null)
                {
                    yield return property;
                }
            }
        }

        var split = AbstractClosingEmitter.Answered(type).Where(each => each.Closings.Count > 1).ToList();

        if(split.Count == 0)
        {
            yield break;
        }

        var fillers = ConformanceAnalyzer.Fillers(type).ToList();

        foreach(var (_, definition, closings) in split)
        {
            foreach(var property in definition.PropertiesList.Where(property => !property.Modifiers.IsStatic))
            {
                var answers = closings.ConvertAll(closing => Answer(type, property, closing, fillers));

                if(answers.Exists(answer => answer.Mapped) && answers.Exists(answer => !ReferenceEquals(answer.Member, answers[0].Member)))
                {
                    yield return property;
                }
            }
        }
    }

    public static string? Access(Property? property, Expression? receiver, IMistType? enclosing, DiagnosticBag diagnostics)
    {
        if(!IsKeyed(property) || property!.DeclaringType is not AbstractType definition)
        {
            return null;
        }

        var hosted = receiver is null or ThisExpression ? AbstractDispatch.HostedClosing : null;
        var held = AbstractDispatch.Held(receiver, enclosing);

        if((hosted is null && AbstractDispatch.Bounds(held).Any(bound => (bound is ConstructedType constructed ? constructed.Definition : bound) is ConcreteType))
            || (hosted is null ? AbstractDispatch.Closing(definition, held) : new ConstructedType(definition, definition.TypeParametersList)) is not { } closing)
        {
            return null;
        }

        return $"[{Named(property, hosted ?? Spelled(closing, held), closing, diagnostics)}]";
    }

    public static string? Through(PropertyResult? member, IMistType? held, string bound, DiagnosticBag diagnostics)
    {
        return IsKeyed(member?.Property) && AbstractDispatch.Closing((AbstractType)member!.Property.DeclaringType!, held) is { } closing
            ? $"{bound}[{Named(member.Property, Spelled(closing, held), closing, diagnostics)}]"
            : null;
    }

    private static string Spelled(ConstructedType closing, IMistType? held)
    {
        return TypeNameEmitter.Emit(held switch
        {
            TypeParameter receiver => SlotLift.Constraint(closing, receiver),
            null => closing,
            _ => SlotLift.Definition(held) is MemberType member ? SlotLift.Base(closing, member) ?? closing : closing,
        });
    }

    private static string Named(Property property, string spelled, ConstructedType closing, DiagnosticBag diagnostics)
    {
        var values = AbstractClosingEmitter.Slots(closing.Definition).Select(slot => AbstractClosingEmitter.OneValue(closing, slot, diagnostics)).ToList();
        var chosen = values.Contains(null) ? AbstractClosingEmitter.Admitting(closing, diagnostics) : string.Join(", ", values);
        return $"new {spelled}.{property.Name}{Key}({chosen})";
    }

    public static void EmitDeclaration(Property property, CSharpWriter writer)
    {
        var definition = (AbstractType)property.DeclaringType!;
        var slots = AbstractClosingEmitter.Slots(definition);
        var predicate = AbstractClosingEmitter.Predicate(definition);
        var names = slots.Select(slot => $"__v{slot.Name}").ToList();
        var key = $"{property.Name}{Key}";

        writer.WriteLine($"public readonly struct {key}");

        using(writer.Block())
        {
            writer.WriteLine($"public readonly {predicate} Admits;");
            writer.WriteLine($"public {key}({predicate} admits) {{ this.Admits = admits; }}");
            writer.WriteLine($"public {key}({string.Join(", ", SlotRoutes.HiddenParameters(slots))}) : this(({string.Join(", ", names)}) => "
                + $"{string.Join(" && ", slots.Select((slot, i) => $"{names[i]} == {SlotRoutes.Hidden(slot)}"))}) {{ }}");
        }

        writer.WriteBlankLine();
        EmitMetadataName(definition, writer);
        writer.WriteLine($"{Spelled(property)} this[{key} {At}] {{ {(property.Getter is null ? "" : "get; ")}{(property.Setter is null ? "" : $"{Setter(property)}; ")}}}");
    }

    public static bool EmitAnswers(
        ConcreteType type, string spelled, AbstractType definition, List<ConstructedType> closings, IReadOnlyList<ConformanceAnalyzer.Filler> fillers,
        CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var slots = AbstractClosingEmitter.Slots(definition);
        var written = false;

        foreach(var property in definition.PropertiesList.Where(IsKeyed))
        {
            var answers = closings.ConvertAll(closing => (
                Admitted: $"{At}.Admits({string.Join(", ", slots.Select(slot => AbstractClosingEmitter.Value(closing, slot, diagnostics)))})",
                Answer(type, property, closing, fillers).Member));
            var key = $"{spelled}.{property.Name}{Key} {At}";
            string declared;

            using(TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(closings[0]), abstractSignature: true))
            {
                declared = Spelled(property);
            }

            var reference = property.Modifiers.IsRef ? "ref " : "";
            writer.WriteLine($"{declared} {spelled}.this[{key}]");

            using(writer.Block())
            {
                EmitEach(property.Getter is null ? null : "get", $"{{ return {reference}this[{At}]; }}", writer);
                EmitEach(property.Setter is null ? null : Setter(property), $"{{ this[{At}] = value; }}", writer);
            }

            EmitMetadataName(type, writer);
            writer.WriteLine($"private {declared} this[{key}]");

            using(writer.Block())
            {
                EmitEach(property.Getter is null ? null : "get", Chosen(property, answers, (source, access) =>
                    ConstructionLowering.ForwardedRead(property, source, access) ?? $"return {reference}{access};"), writer);
                EmitEach(property.Setter is null ? null : Setter(property), Chosen(property, answers, (source, access) =>
                    $"{ConstructionLowering.ForwardedWrite(property, source, access)}; return;"), writer);
            }

            written = true;
        }

        return written;
    }

    private static (Property? Member, bool Mapped) Answer(
        ConcreteType type, Property property, ConstructedType closing, IReadOnlyList<ConformanceAnalyzer.Filler> fillers)
    {
        var substitution = TypeSubstitution.ForReceiver(closing);

        return QualifiedAnswers.Property(type, closing, property, substitution, interner: null) is null && Mapping(type, property, closing) is { } mapping
            ? (mapping.Source, true)
            : (ConformanceAnswers.Property(property, substitution, fillers, mappings: null, interner: null, type, closing)?.Member, false);
    }

    private static PropertyMapping? Mapping(ConcreteType type, Property property, ConstructedType closing)
    {
        foreach(var (owner, _, chain) in ConformanceAnalyzer.ReceiverChain(type))
        {
            var mapping = owner.ConformancesList.SelectMany(conformance => conformance.Mappings).OfType<PropertyMapping>()
                .FirstOrDefault(mapping => mapping.TargetName == property.Name && ContextKeys.Same(chain.Apply(mapping.Declarer, interner: null), closing));
            var named = owner.BaseAbstractTypes.Concat(owner.ConformancesList.Select(conformance => conformance.AbstractType));

            if(mapping is not null || ConformanceAnalyzer.ReachedTypes(named.Select(root => chain.Apply(root, interner: null)), interner: null, owner, chain)
                .Any(each => ContextKeys.Same(each.Type, closing)))
            {
                return mapping;
            }
        }

        return null;
    }

    private static string Chosen(Property property, List<(string Admitted, Property? Member)> answers, Func<Property, string, string> use)
    {
        var tests = answers.SkipLast(1).Select(answer => $"if({answer.Admitted}) {{ {used(answer.Member)} }} ");
        return $"{{ {string.Concat(tests)}{used(answers[^1].Member)} }}";

        string used(Property? member)
        {
            return use(member ?? property, "this." + member switch
            {
                { ImplementedClosing: not null } => QualifiedCall.HiddenName(member),
                not null => IdentifierSpelling.Of(member.Name),
                null => EmissionDiagnostics.Fallback("answer to a property", property.Name, IdentifierSpelling.Of(property.Name)),
            });
        }
    }

    private static void EmitEach(string? accessor, string body, CSharpWriter writer)
    {
        if(accessor is not null)
        {
            writer.WriteLine($"{accessor} {body}");
        }
    }

    private static void EmitMetadataName(MemberType type, CSharpWriter writer)
    {
        if(IndexerMetadataName.Of(type) is var name && name != "Item")
        {
            writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.IndexerName")}(\"{name}\")]");
        }
    }

    private static string Spelled(Property property)
    {
        return $"{RefKeywords.For(property.Modifiers.IsRef, property.Modifiers.ReturnsReadonlyRef)}{TypeNameEmitter.Emit(property.Type)}";
    }

    private static string Setter(Property property)
    {
        return property.Setter!.IsInit ? "init" : "set";
    }
}