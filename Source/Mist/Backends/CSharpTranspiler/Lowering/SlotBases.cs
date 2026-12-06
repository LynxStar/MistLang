using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Which carrier-routed declarations get a nominal base shared by all their carrier types, decided once over
/// the whole program (runtime-dependent-values design, <em>Two routes</em>, Requirement 9.7). A test against
/// a closing that holds <c>unknown</c> (<c>is</c>, a switch arm, <c>as</c>), or a read through one, names the
/// base instead of value-routing the declaration: the base is an interface answering a getter for each
/// dependent parameter, so a slot written with a literal is checked through its getter and a value with no
/// nominal relation to the declaration fails the test. A declaration value-routed for another reason has one C# type
/// already, and the test uses it. Only a closing written at the top of the test gets the base, and only of a
/// declaration whose shape the base can answer; any other closing holding <c>unknown</c> keeps the route
/// <see cref="SlotRoutes"/> gives it.
/// </summary>
internal sealed class SlotBases : IDisposable
{
    [ThreadStatic]
    private static SlotBases? current;

    private readonly HashSet<MemberType> based;
    private readonly HashSet<MemberType> answering;

    private SlotBases(HashSet<MemberType> based, HashSet<MemberType> answering)
    {
        this.based = based;
        this.answering = answering;
    }

    public static IDisposable Enter(ProgramModelClass model)
    {
        var (based, answering) = Discover(model);
        return Enter(based, answering);
    }

    public static IDisposable Enter(IEnumerable<MemberType> based, IEnumerable<MemberType> answering)
    {
        current = new SlotBases(
            new HashSet<MemberType>(based, ReferenceEqualityComparer.Instance),
            new HashSet<MemberType>(answering, ReferenceEqualityComparer.Instance));
        return current;
    }

    public void Dispose()
    {
        current = null;
    }

    public static bool Has(MemberType type)
    {
        return current?.based.Contains(type) == true;
    }

    public static bool AnswersGetters(MemberType type)
    {
        return current?.answering.Contains(type) == true;
    }

    public static ConstructedType? Answered(IMistType? type)
    {
        return Asked(type) is { Definition: MemberType definition } closing && Has(definition) ? closing : null;
    }

    public static ConstructedType? Asked(IMistType? type)
    {
        return Unwrapped(type) is ConstructedType { Definition: MemberType definition } closing
            && Eligible(definition)
            && closing.TypeArguments.Count == definition.TypeParametersList.Count
            && closing.TypeArguments.Where((_, ordinal) => definition.TypeParametersList[ordinal].IsDependent).Any(IsUnknown)
            && !closing.TypeArguments.Where((_, ordinal) => !definition.TypeParametersList[ordinal].IsDependent).Any(HoldsUnknown)
                ? closing
                : null;
    }

    public static bool Eligible(MemberType definition)
    {
        return definition is ClassType or AbstractType or StructType { IsRef: false }
            && definition is { DeclaringType: null, Modifiers.IsIntrinsic: false }
            && !ClrProjection.Projects(definition)
            && !LengthErasure.IsLengthIndexed(new ConstructedType(definition, definition.TypeParametersList))
            && SlotLift.Lifted(definition).Count == 0
            && definition.TypeParametersList.Exists(parameter => parameter.IsDependent)
            && definition.TypeParametersList.TrueForAll(parameter => !parameter.IsPack
                && (!parameter.IsDependent || (parameter.Domain is { } domain && DependentCarrierNames.Keyword(domain) is not null)));
    }

    public static string Name(MemberType definition)
    {
        return $"{TypeEmitter.CleanName(definition)}__Any";
    }

    public static string Declared(MemberType definition)
    {
        var ordinary = definition.TypeParametersList.Where(parameter => !parameter.IsDependent).Select(DependentCarrierNames.Parameter).ToList();
        return ordinary.Count == 0 ? Name(definition) : $"{Name(definition)}<{string.Join(", ", ordinary)}>";
    }

    public static string Spelled(ConstructedType closing)
    {
        var definition = (MemberType)closing.Definition;
        var ordinary = closing.TypeArguments.Where((_, ordinal) => !definition.TypeParametersList[ordinal].IsDependent).Select(TypeNameEmitter.Emit).ToList();
        var name = ordinary.Count == 0 ? Name(definition) : $"{Name(definition)}<{string.Join(", ", ordinary)}>";

        return string.IsNullOrEmpty(definition.NamespaceName) ? name : $"{IdentifierSpelling.Qualified(definition.NamespaceName)}.{name}";
    }

    public static IEnumerable<TypeParameter> Getters(MemberType definition)
    {
        return definition.TypeParametersList.Where(parameter => parameter.IsDependent);
    }

    public static string Getter(TypeParameter parameter)
    {
        return SlotRoutes.Hidden(parameter);
    }

    public static IEnumerable<IMistType> Named(object node)
    {
        var named = node switch
        {
            TypeTestPattern test => test.NarrowedType,
            AsExpression cast => cast.TargetType,
            MemberAccessExpression access when InstanceSlotReads.Through(access) is var (closing, _) => closing,
            _ => null,
        };

        return named is null ? [] : [named];
    }

    public static (HashSet<MemberType> Based, HashSet<MemberType> Answering) Discover(ProgramModelClass model)
    {
        var asked = new HashSet<MemberType>(ReferenceEqualityComparer.Instance);
        var answering = new HashSet<MemberType>(ReferenceEqualityComparer.Instance);

        foreach(var root in SourceBodies.Of(model))
        {
            foreach(var node in BodyWalker.DescendantsAndSelf(root.Root))
            {
                foreach(var named in Named(node))
                {
                    if(Asked(named) is not { Definition: MemberType definition } closing || definition.TypeParametersList.Exists(SlotRoutes.IsValueRouted))
                    {
                        continue;
                    }

                    _ = asked.Add(definition);

                    if(NeedsGetters(node, closing))
                    {
                        _ = answering.Add(definition);
                    }
                }
            }
        }

        foreach(var twice in AnsweredTwice(model, answering))
        {
            _ = asked.Remove(twice);
            _ = answering.Remove(twice);
        }

        return (asked, answering);
    }

    public static bool NeedsGetters(object node, ConstructedType closing)
    {
        return node is MemberAccessExpression
            || Getters((MemberType)closing.Definition).Any(slot => !IsUnknown(closing.TypeArguments[slot.Ordinal]));
    }

    public static IEnumerable<AbstractType> AnsweredTwice(ProgramModelClass model, IReadOnlySet<MemberType> answering)
    {
        var twice = new HashSet<AbstractType>(ReferenceEqualityComparer.Instance);

        if(!answering.Any(type => type is AbstractType))
        {
            return twice;
        }

        foreach(var type in model.TypesByFQN.Values.OfType<MemberType>())
        {
            var reached = ConformanceAnalyzer.Reached(type.BaseAbstractTypes, model.TypeInterner, type).Select(each => each.Abstract)
                .Concat((type as ConcreteType)?.ConformancesList.SelectMany(conformance => ConformanceAnalyzer.Reached([conformance.AbstractType], model.TypeInterner, type).Select(each => each.Abstract)) ?? []);

            foreach(var group in reached.Where(answering.Contains).GroupBy(each => each).Where(group => group.Count() > 1))
            {
                _ = twice.Add(group.Key);
            }
        }

        return twice;
    }

    private static bool IsUnknown(IMistType argument)
    {
        return argument is UnknownType or UnknownValueType;
    }

    private static bool HoldsUnknown(IMistType argument)
    {
        return IsUnknown(argument)
            || (TypeNameEmitter.Closed(argument) is ConstructedType constructed && constructed.TypeArguments.Any(HoldsUnknown));
    }

    private static IMistType? Unwrapped(IMistType? type)
    {
        return type is null ? null : TypeNameEmitter.Closed(type) switch
        {
            TypeAlias { AliasedType: { } aliased } => Unwrapped(aliased),
            RefinedType refined => Unwrapped(refined.BaseType),
            var closed => closed,
        };
    }
}