using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The properties of value-routed abstracts whose answer depends on the closing a value holds, because a `with` block
/// maps them to different members at different closings (runtime-dependent-values Requirement 11.2). A C# property
/// takes no argument, so each such property is reached through an interface indexer that takes the closing's slot values,
/// or the predicate that finds them on the object, beside a key type naming the property. An indexer stays a location, so
/// a compound assignment, a conditional access and a returned reference are written as they are for a property. Only a
/// property some type answers in two ways is keyed; every other one stays the plain interface property. A default copied
/// into a class reads the property through the interface, and one copied into a struct through the struct's own private
/// indexer, because a boxed struct would lose what the setter writes.
/// </summary>
internal static class ClosingProperties
{
    private const string Mark = "\u01C0";

    [ThreadStatic]
    private static HashSet<Property>? keyed;

    public static IDisposable Enter(ProgramModelClass model)
    {
        return Enter(Discover(SourceTypes.Of(model).OfType<ConcreteType>()));
    }

    public static IDisposable Enter(HashSet<Property> properties)
    {
        var scope = new KeyedScope(keyed);
        keyed = properties;
        return scope;
    }

    public static HashSet<Property> Discover(IEnumerable<ConcreteType> types)
    {
        var found = new HashSet<Property>(ReferenceEqualityComparer.Instance);

        foreach(var type in types)
        {
            foreach(var (_, definition, closings) in AbstractClosingEmitter.Answered(type).Where(each => each.Closings.Count > 1))
            {
                foreach(var slot in definition.PropertiesList.Where(property => !property.Modifiers.IsStatic))
                {
                    var answers = closings.ConvertAll(closing => Answer(type, closing, slot));

                    if(answers.Exists(answer => answer.Mapped) && answers.Exists(answer => !ReferenceEquals(answer.Member, answers[0].Member)))
                    {
                        _ = found.Add(slot);
                    }
                }
            }
        }

        return found;
    }

    public static IReadOnlyList<Property> Of(MemberType type)
    {
        return keyed is { Count: > 0 } ? type.PropertiesList.FindAll(keyed.Contains) : [];
    }

    public static bool IsKeyed(Property property)
    {
        return keyed is { Count: > 0 } && keyed.Contains((Property)BaseMembers.Canonical(property));
    }

    public static string Key(Property property)
    {
        return $"{Mark}{property.Name}";
    }

    public static string? Access(Property property, IMistType? held, DiagnosticBag? diagnostics)
    {
        return Closing(property, held) is { } closing ? Access(property, closing, diagnostics) : null;
    }

    public static string? AccessOnThis(Property property, IMistType? enclosing, DiagnosticBag? diagnostics)
    {
        if(Closing(property, AbstractDispatch.CopiedFrom ?? enclosing) is not { } closing)
        {
            return null;
        }

        var receiver = (enclosing is ConstructedType constructed ? constructed.Definition : enclosing) is ClassType
            ? $"(({TypeNameEmitter.Emit(closing)}){ReceiverSpelling.This})"
            : ReceiverSpelling.This;

        return $"{receiver}{Access(property, closing, diagnostics)}";
    }

    public static (Property? Member, bool Mapped) Answer(ConcreteType type, ConstructedType closing, Property slot)
    {
        var substitution = TypeSubstitution.ForReceiver(closing);

        if(QualifiedAnswers.Property(type, closing, slot, substitution, interner: null) is { } qualified)
        {
            return (qualified, false);
        }

        foreach(var (owner, _, chain) in ConformanceAnalyzer.ReceiverChain(type))
        {
            var mapping = owner.ConformancesList.SelectMany(conformance => conformance.Mappings).OfType<PropertyMapping>()
                .FirstOrDefault(mapping => mapping.TargetName == slot.Name && ContextKeys.Same(chain.Apply(mapping.Declarer, interner: null), closing));

            if(mapping is not null)
            {
                return (mapping.Source, true);
            }

            if(ConformanceAnalyzer.ReachedTypes(owner.BaseAbstractTypes.Select(root => chain.Apply(root, interner: null)), interner: null, owner, chain)
                .Any(each => ContextKeys.Same(each.Type, closing)))
            {
                break;
            }
        }

        var fillers = ConformanceAnalyzer.Fillers(type).ToList();
        return (ConformanceAnswers.Property(slot, substitution, fillers, mappings: null, interner: null)?.Member, false);
    }

    private static ConstructedType? Closing(Property property, IMistType? held)
    {
        return IsKeyed(property) && property.DeclaringType is AbstractType definition ? AbstractDispatch.Closing(definition, held) : null;
    }

    private static string Access(Property property, ConstructedType closing, DiagnosticBag? diagnostics)
    {
        var values = AbstractClosingEmitter.Slots(closing.Definition).Select(slot => AbstractClosingEmitter.OneValue(closing, slot, diagnostics)).ToList();
        var arguments = values.Contains(null) ? AbstractClosingEmitter.Admitting(closing, diagnostics) : string.Join(", ", values);

        return $"[default({TypeNameEmitter.Emit(closing)}.{Key(property)}), {arguments}]";
    }

    private sealed class KeyedScope(HashSet<Property>? outer) : IDisposable
    {
        public void Dispose()
        {
            keyed = outer;
        }
    }
}