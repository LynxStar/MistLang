using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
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
/// nominal relation to the declaration fails the test. An object may implement an abstract at several closings, so
/// a test against an abstract's closing counts the object's closings that fit and passes on exactly one
/// (Requirement 11.6): the base answers the count, and a type reaching the abstract at more than one closing
/// answers it for all of them. A struct's binding is a copy of the tested value, as a struct is. A declaration
/// value-routed for another reason has one C# type already, and the test uses it. Only a closing written at the
/// top of the test gets the base, and only of a declaration whose shape the base can answer; any other closing
/// holding <c>unknown</c> keeps the route <see cref="SlotRoutes"/> gives it.
/// </summary>
internal sealed class SlotBases : IDisposable
{
    [ThreadStatic]
    private static SlotBases? current;

    private readonly HashSet<MemberType> based;
    private readonly HashSet<MemberType> answering;
    private readonly IReadOnlyDictionary<MemberType, IReadOnlyList<Aggregate>> aggregates;
    private readonly HashSet<LocalVariable> copied;

    private SlotBases(HashSet<MemberType> based, HashSet<MemberType> answering, IReadOnlyDictionary<MemberType, IReadOnlyList<Aggregate>> aggregates, HashSet<LocalVariable> copied)
    {
        this.based = based;
        this.answering = answering;
        this.aggregates = aggregates;
        this.copied = copied;
    }

    public static IDisposable Enter(ProgramModelClass model)
    {
        var discovered = Discover(model);
        return Enter(discovered.Based, discovered.Answering, discovered.Aggregates, discovered.Copied);
    }

    public static IDisposable Enter(
        IEnumerable<MemberType> based,
        IEnumerable<MemberType> answering,
        IReadOnlyDictionary<MemberType, IReadOnlyList<Aggregate>>? aggregates = null,
        IEnumerable<LocalVariable>? copied = null)
    {
        current = new SlotBases(
            new HashSet<MemberType>(based, ReferenceEqualityComparer.Instance),
            new HashSet<MemberType>(answering, ReferenceEqualityComparer.Instance),
            aggregates ?? new Dictionary<MemberType, IReadOnlyList<Aggregate>>(ReferenceEqualityComparer.Instance),
            new HashSet<LocalVariable>(copied ?? [], ReferenceEqualityComparer.Instance));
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

    public static IReadOnlyList<Aggregate> Aggregates(MemberType type)
    {
        return current?.aggregates.TryGetValue(type, out var found) == true ? found : [];
    }

    public static bool Copies(LocalVariable local)
    {
        return current?.copied.Contains(local) == true;
    }

    public static bool IsCopied(ConstructedType based)
    {
        return based.Definition is StructType;
    }

    public static bool Counts(ConstructedType based)
    {
        return based.Definition is AbstractType definition
            && (Getters(definition).Any(slot => !IsUnknown(based.TypeArguments[slot.Ordinal]))
                || current?.aggregates.Values.Any(found => found.Any(each => ReferenceEquals(each.Abstract, definition))) == true);
    }

    public const string Fits = "__Fits";

    public const string Copy = "__Copy";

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

    public static Discovered Discover(ProgramModelClass model)
    {
        var asked = new HashSet<MemberType>(ReferenceEqualityComparer.Instance);
        var answering = new HashSet<MemberType>(ReferenceEqualityComparer.Instance);
        var bindings = new List<(LocalVariable Local, MemberType Definition)>();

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

                    if(node is TypeTestPattern { Binding: { } local } && IsCopied(closing))
                    {
                        bindings.Add((local, definition));
                    }
                }
            }
        }

        var aggregates = new Dictionary<MemberType, IReadOnlyList<Aggregate>>(ReferenceEqualityComparer.Instance);

        foreach(var type in model.TypesByFQN.Values.OfType<MemberType>())
        {
            var found = AnsweredTwice(type, asked, model.TypeInterner).ToList();

            if(found.Count > 0)
            {
                aggregates[type] = found;
            }
        }

        foreach(var unanswerable in aggregates.Values.SelectMany(found => found).Where(each => !each.Closings.All(Answerable)).Select(each => each.Abstract).ToList())
        {
            _ = asked.Remove(unanswerable);

            foreach(var type in aggregates.Keys.ToList())
            {
                aggregates[type] = [.. aggregates[type].Where(each => !ReferenceEquals(each.Abstract, unanswerable))];
            }
        }

        return new Discovered(
            asked,
            answering,
            aggregates.Where(entry => entry.Value.Count > 0).ToDictionary(entry => entry.Key, entry => entry.Value, (IEqualityComparer<MemberType>)ReferenceEqualityComparer.Instance),
            [.. bindings.Where(binding => asked.Contains(binding.Definition)).Select(binding => binding.Local)]);
    }

    public static bool NeedsGetters(object node, ConstructedType closing)
    {
        return closing.Definition is not AbstractType
            && (node is MemberAccessExpression
                || Getters((MemberType)closing.Definition).Any(slot => !IsUnknown(closing.TypeArguments[slot.Ordinal])));
    }

    public static IEnumerable<Aggregate> AnsweredTwice(MemberType type, IReadOnlySet<MemberType> asked, TypeInterner? interner)
    {
        var own = Reached(type, interner).ToList();
        var inherited = type is ConcreteType concrete
            ? ConformanceAnalyzer.ReceiverChain(concrete).Skip(1).SelectMany(step => Reached(step.Type, interner).Select(each => (each.Abstract, Closing: step.Substitution.Apply(each.Closing, interner))))
            : [];

        foreach(var group in own.Concat(inherited)
            .Where(each => asked.Contains(each.Abstract) && own.Exists(mine => ReferenceEquals(mine.Abstract, each.Abstract)))
            .Select(each => (each.Abstract, Closing: each.Closing as ConstructedType))
            .Where(each => each.Closing is not null)
            .GroupBy(each => (each.Abstract, Ordinary: string.Join(",", OrdinaryArguments(each.Closing!).Select(argument => argument.FullyQualifiedName)))))
        {
            var closings = group.Select(each => each.Closing!).DistinctBy(closing => closing.FullyQualifiedName, StringComparer.Ordinal).ToList();

            if(closings.Count > 1)
            {
                yield return new Aggregate(group.Key.Abstract, closings);
            }
        }
    }

    private static IEnumerable<(AbstractType Abstract, IMistType Closing)> Reached(MemberType type, TypeInterner? interner)
    {
        var roots = type.BaseAbstractTypes.Cast<IMistType>()
            .Concat((type as ConcreteType)?.ConformancesList.Select(conformance => conformance.AbstractType) ?? []);

        return ConformanceAnalyzer.ReachedTypes(roots, interner, type).Select(each => (each.Abstract, each.Type));
    }

    private static IEnumerable<IMistType> OrdinaryArguments(ConstructedType closing)
    {
        var definition = (MemberType)closing.Definition;
        return closing.TypeArguments.Where((_, ordinal) => ordinal < definition.TypeParametersList.Count && !definition.TypeParametersList[ordinal].IsDependent);
    }

    private static bool Answerable(ConstructedType closing)
    {
        return Getters((MemberType)closing.Definition).All(slot => slot.Ordinal < closing.TypeArguments.Count
            && TypeNameEmitter.Closed(closing.TypeArguments[slot.Ordinal]) is LiftedType or TypeParameter { IsDependent: true, IsPack: false });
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

internal sealed record Aggregate(AbstractType Abstract, IReadOnlyList<ConstructedType> Closings);

internal sealed record Discovered(
    HashSet<MemberType> Based,
    HashSet<MemberType> Answering,
    IReadOnlyDictionary<MemberType, IReadOnlyList<Aggregate>> Aggregates,
    IReadOnlyList<LocalVariable> Copied);