using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Which carrier-routed declarations get a nominal base shared by all their carrier types, decided once over
/// the whole program (runtime-dependent-values design, <em>Two routes</em>, Requirement 9.7). A place typed with a
/// closing that holds <c>unknown</c> is spelled as the base, so a struct it holds is boxed there and read as a copy,
/// and a member reached through it is called statically. A test against such a closing (<c>is</c>, a switch arm,
/// <c>as</c>), or a read through one, names the base instead of value-routing the declaration: the base is an interface answering a getter for each
/// dependent parameter, so a slot written with a literal is checked through its getter and a value with no
/// nominal relation to the declaration fails the test. An object may implement an abstract at several closings, so
/// a test against an abstract's closing counts the object's closings that fit and passes on exactly one
/// (Requirement 11.6): the base answers the count, and a type reaching the abstract at more than one closing
/// answers it for all of them. A struct's binding is a copy of the tested value, as a struct is, and a binding lent
/// whole by location is held as the object its parameter's place holds. A member reached through the base is
/// reached statically, by the forwarder <see cref="BaseMembers"/> gives it, and a closing holding <c>unknown</c> that
/// such a member yields has its declaration based too, so what is reached through it is static as well. A declaration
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
    private readonly HashSet<LocalVariable> bound;
    private readonly HashSet<LocalVariable> held;
    private readonly IReadOnlyDictionary<MemberType, IReadOnlyList<Forwarded>> forwarded;
    private readonly IReadOnlyDictionary<PropertyPattern, IMistType> matched;

    private SlotBases(
        HashSet<MemberType> based,
        HashSet<MemberType> answering,
        IReadOnlyDictionary<MemberType, IReadOnlyList<Aggregate>> aggregates,
        HashSet<LocalVariable> copied,
        HashSet<LocalVariable> bound,
        HashSet<LocalVariable> held,
        IReadOnlyDictionary<MemberType, IReadOnlyList<Forwarded>> forwarded,
        IReadOnlyDictionary<PropertyPattern, IMistType> matched)
    {
        this.based = based;
        this.answering = answering;
        this.aggregates = aggregates;
        this.copied = copied;
        this.bound = bound;
        this.held = held;
        this.forwarded = forwarded;
        this.matched = matched;
    }

    public static IDisposable Enter(ProgramModelClass model)
    {
        var discovered = Discover(model);
        var entered = Enter(discovered.Based, discovered.Answering, discovered.Aggregates, discovered.Copied, discovered.Bound, discovered.Held, discovered.Forwarded, discovered.Matched);

        foreach(var (definition, forwards) in discovered.Forwarded)
        {
            SlotRoutes.Unanchor(forwards.SelectMany(forward => Signature(forward.Member)), parameter => parameter.IsDependent && ReferenceEquals(parameter.DeclaringType, definition));
        }

        return entered;
    }

    private static IEnumerable<IMistType> Signature(object member)
    {
        return member switch
        {
            Field field => [field.Type],
            Property property => [property.Type],
            Indexer indexer => [indexer.Type, .. indexer.ParametersList.Select(parameter => parameter.Type)],
            Method method => [method.ReturnType, .. method.ParametersList.Select(parameter => parameter.Type)],
            _ => [],
        };
    }

    public static IDisposable Enter(
        IEnumerable<MemberType> based,
        IEnumerable<MemberType> answering,
        IReadOnlyDictionary<MemberType, IReadOnlyList<Aggregate>>? aggregates = null,
        IEnumerable<LocalVariable>? copied = null,
        IEnumerable<LocalVariable>? bound = null,
        IEnumerable<LocalVariable>? held = null,
        IReadOnlyDictionary<MemberType, IReadOnlyList<Forwarded>>? forwarded = null,
        IReadOnlyDictionary<PropertyPattern, IMistType>? matched = null)
    {
        current = new SlotBases(
            new HashSet<MemberType>(based, ReferenceEqualityComparer.Instance),
            new HashSet<MemberType>(answering, ReferenceEqualityComparer.Instance),
            aggregates ?? new Dictionary<MemberType, IReadOnlyList<Aggregate>>(ReferenceEqualityComparer.Instance),
            new HashSet<LocalVariable>(copied ?? [], ReferenceEqualityComparer.Instance),
            new HashSet<LocalVariable>([.. bound ?? [], .. copied ?? [], .. held ?? []], ReferenceEqualityComparer.Instance),
            new HashSet<LocalVariable>(held ?? [], ReferenceEqualityComparer.Instance),
            forwarded ?? new Dictionary<MemberType, IReadOnlyList<Forwarded>>(ReferenceEqualityComparer.Instance),
            matched ?? new Dictionary<PropertyPattern, IMistType>(ReferenceEqualityComparer.Instance));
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

    /// <summary>
    /// Whether a local is read as a copy: a struct's test binding, or any local or parameter typed with a struct's
    /// closing the base answers, which holds the struct boxed as the base.
    /// </summary>
    public static bool Copies(LocalVariable local)
    {
        return current?.copied.Contains(local) == true || (Answered(local.Type) is { } based && IsCopied(based));
    }

    /// <summary>
    /// Whether a read of a local is a copy: the local is read as one, or a <c>??=</c> narrowed an optional of a
    /// struct's closing the base answers, which holds the struct boxed as the base, a reference, rather than in a
    /// Nullable whose Value would copy it.
    /// </summary>
    public static bool Copies(LocalReferenceExpression reference)
    {
        return Copies(reference.Local) || (reference.IsNarrowed && Answered(reference.Type) is { } based && IsCopied(based));
    }

    public static bool Binds(LocalVariable local)
    {
        return current?.bound.Contains(local) == true;
    }

    public static bool Holds(LocalVariable local)
    {
        return current?.held.Contains(local) == true;
    }

    public static IReadOnlyList<Forwarded> Forwards(MemberType type)
    {
        return Has(type) && current!.forwarded.TryGetValue(type, out var found) ? found : [];
    }

    public static IMistType Matched(PropertyPattern pattern)
    {
        return NarrowedSubject(pattern) ?? pattern.NarrowedType;
    }

    public static IMistType? NarrowedSubject(PropertyPattern pattern)
    {
        return current?.matched.GetValueOrDefault(pattern);
    }

    public static string Forwarder(MemberType type, object member)
    {
        var forwards = Forwards(type);
        var index = forwards.ToList().FindIndex(each => ReferenceEquals(each.Member, member));

        return member switch
        {
            Field field when index >= 0 && BaseMembers.IsSlotted(type, field.Type, forwards[index].Path) => $"ǀField_{field.Name}",
            Field field => $"ǀRef_{field.Name}",
            Property property => $"ǀProp_{property.Name}",
            Method method when forwards.Count(each => each.Member is Method other && other.Name == method.Name) > 1 => $"ǀCall_{method.Name}_{index}",
            Method method => $"ǀCall_{method.Name}",
            _ => "this",
        };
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

    public const string Fits = "ǀFits";

    public const string Copy = "ǀCopy";

    public static ConstructedType? Answered(IMistType? type)
    {
        return Asked(type) is { Definition: MemberType definition } closing && Has(definition) && !definition.TypeParametersList.Exists(SlotRoutes.IsValueRouted) ? closing : null;
    }

    /// <summary>
    /// How a value enters a place typed with an answered closing of a declaration it inherits or implements, where C#
    /// relates the two by nothing. A value typed with another declaration's answered closing is held as that
    /// declaration's base, an interface unrelated to the target's: a class or an abstract's is cast through object to
    /// the target's base, which its object implements, and a struct, unrelated in C# to the struct it inherits, is
    /// first converted to that struct by its <see cref="Slicer"/>, a copy, as a struct is. A struct's base declares a
    /// slicer for each ancestor whose closings are answered, as <see cref="Sliced"/> gives them, named by the ancestor's
    /// namespace, name and arity joined by U+01C0, so ancestors of one name in different namespaces or of different
    /// arities take distinct slicers, as each declaration's base is named by its name and arity (<see cref="Name"/>). A
    /// struct of a known closing converts to its ancestor's closing by its own operator, which C# applies on the way
    /// to no interface. A value-routed struct ancestor's closing holding <c>unknown</c> is a struct of its own, so a
    /// value enters it by the same slicer, which yields that struct at the derived struct's ordinary arguments
    /// (<see cref="Slice"/>) where an answered ancestor's yields <c>object</c>, or by its own operator and then the
    /// ancestor's to that struct, since C# chains no two user-defined conversions.
    /// </summary>
    public static Converted? Converting(IMistType? from, IMistType? to)
    {
        if(Answered(to) is not { Definition: MemberType target } closing)
        {
            return Routed(from, to);
        }

        if(Answered(from) is { Definition: MemberType source } value)
        {
            return ReferenceEquals(source, target) ? null : new Converted(closing, value, source is StructType && target is StructType ? Slicer(target) : null, Ancestor: null);
        }

        return target is StructType && Inherited(Unwrapped(from), target) is { } ancestor ? new Converted(closing, Source: null, Slicer: null, ancestor) : null;
    }

    private static Converted? Routed(IMistType? from, IMistType? to)
    {
        if(Asked(to) is not { Definition: StructType target } closing || !IsRouted(target))
        {
            return Reclosed(from, to);
        }

        if(Answered(from) is { Definition: StructType source } value)
        {
            return Sliced(source).Any(ancestor => ReferenceEquals(ancestor.Definition, target)) ? new Converted(closing, value, Slicer(target), Ancestor: null) : null;
        }

        return Inherited(Unwrapped(from), target) is { } inherited ? new Converted(closing, Source: null, Slicer: null, inherited) : null;
    }

    /// <summary>
    /// A derived struct entering a value-routed ancestor at a closing other than the one its own operator yields, such
    /// as a refinement, a literal or a method's dependent parameter: its operator yields the ancestor at the closing it
    /// inherits, which <see cref="SlotAnchors.Reencode"/> then re-closes, since C# chains no two user-defined conversions.
    /// The ancestor's anchor closing needs no re-closing, the ancestor's own operator reaching it.
    /// </summary>
    private static Converted? Reclosed(IMistType? from, IMistType? to)
    {
        return Unwrapped(to) is ConstructedType { Definition: StructType target } closing && IsRouted(target)
            && Answered(from) is null && Unwrapped(from) is { } source && !ReferenceEquals((source as ConstructedType)?.Definition ?? source, target)
            && Inherited(source, target) is { } ancestor
                ? new Converted(closing, Source: null, Slicer: null, ancestor)
                : null;
    }

    public static (string Opening, string Closing) Entering(Converted converted)
    {
        var routed = Answered(converted.Target) is null;

        if(routed && converted.Ancestor is { } reclosed && SlotAnchors.Reencoding(reclosed, converted.Target) is { } carriers
            && !carriers.SequenceEqual(SlotAnchors.Own((MemberType)converted.Target.Definition).Select(SlotAnchors.Canonical)))
        {
            return ($"(({TypeNameEmitter.Emit(reclosed)})(", $")).{SlotAnchors.Reencode}<{string.Join(", ", carriers)}>()");
        }

        var (opening, closing) = converted switch
        {
            { Slicer: { } slicer, Source: { } source } => ($"(({Spelled(source)})(object)", $").{slicer})"),
            { Ancestor: { } ancestor } => ($"{(routed ? "" : "(object)")}({TypeNameEmitter.Emit(ancestor)})(", "))"),
            _ => ("(object)", ")"),
        };

        return ($"(({(routed ? TypeNameEmitter.Emit(converted.Target) : Spelled(converted.Target))}){opening}", closing);
    }

    internal static IMistType? Inherited(IMistType? type, MemberType target)
    {
        var (derived, receiver) = type switch
        {
            ConstructedType { Definition: StructType definition } constructed => (definition, constructed),
            StructType definition => (definition, null),
            _ => (null, null),
        };

        return derived is null || StructFlattener.CollectAncestors(derived).FirstOrDefault(each => ReferenceEquals(each.Definition, target)) is not { } ancestor
            ? null
            : TypeSubstitution.ForPath(receiver, ancestor.Path, null).Apply(new ConstructedType(target, target.TypeParametersList), null);
    }

    public static string Slicer(MemberType ancestor)
    {
        return $"ǀTo_{string.Join("ǀ", [.. ancestor.NamespaceName.Split('.', StringSplitOptions.RemoveEmptyEntries), TypeEmitter.DeclaredName(ancestor), ancestor.TypeParametersList.Count])}";
    }

    public static IEnumerable<AbsorbedAncestor> Sliced(MemberType type)
    {
        return type is StructType derived && Has(type)
            ? StructFlattener.CollectAncestors(derived).Where(ancestor => IsRouted(ancestor.Definition) ? Eligible(ancestor.Definition) : Has(ancestor.Definition))
            : [];
    }

    public static IMistType? Slice(AbsorbedAncestor ancestor)
    {
        var definition = ancestor.Definition;
        var open = new ConstructedType(definition, [.. definition.TypeParametersList.Select(parameter => parameter.IsDependent ? UnknownType.Instance : (IMistType)parameter)]);

        return IsRouted(definition) ? TypeSubstitution.ForPath(null, ancestor.Path, null).Apply(open, null) : null;
    }

    private static bool IsRouted(MemberType definition)
    {
        return definition.TypeParametersList.Exists(SlotRoutes.IsValueRouted);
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
        return $"{TypeEmitter.CleanName(definition)}ǀ{definition.TypeParametersList.Count}ǀAny";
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
        return $"ǀ{parameter.Name}";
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

    public static ConstructedType? Placed(object node)
    {
        return node is Expression { Type: { } type } && Asked(type) is { Definition: MemberType definition } closing && !definition.TypeParametersList.Exists(SlotRoutes.IsValueRouted)
            ? closing
            : null;
    }

    public static Discovered Discover(ProgramModelClass model)
    {
        var asked = new HashSet<MemberType>(ReferenceEqualityComparer.Instance);
        var answering = new HashSet<MemberType>(ReferenceEqualityComparer.Instance);
        var bindings = new List<(LocalVariable Local, MemberType Definition, bool Copied)>();
        var reaches = new List<(Reach Reach, IMistType? Type)>();
        var lent = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);
        var properties = new List<PropertyPattern>();
        var matched = new Dictionary<PropertyPattern, IMistType>(ReferenceEqualityComparer.Instance);
        var subjects = new MatchedSubjects(matched, asked);

        foreach(var root in SourceBodies.Of(model))
        {
            foreach(var node in BodyWalker.DescendantsAndSelf(root.Root))
            {
                if(BaseMembers.Of(node) is { } reach)
                {
                    reaches.Add((reach, (node as Expression)?.Type));
                }

                if(node is PropertyPattern property)
                {
                    properties.Add(property);
                }
                else if(node is IsPatternExpression tested)
                {
                    subjects.Record(tested.Pattern, tested.Scrutinee.Type);
                }
                else if(node is SwitchExpression switched)
                {
                    foreach(var arm in switched.Arms)
                    {
                        subjects.Record(arm.Pattern, switched.Scrutinee.Type);
                    }
                }

                lent.UnionWith(LentWhole(node));

                if(Placed(node) is { Definition: MemberType placed })
                {
                    _ = asked.Add(placed);
                }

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

                    if(node is TypeTestPattern { Binding: { } local })
                    {
                        bindings.Add((local, definition, IsCopied(closing)));
                    }
                }
            }
        }

        foreach(var property in properties)
        {
            var subject = matched.GetValueOrDefault(property) ?? property.NarrowedType;

            foreach(var subpattern in property.Subpatterns)
            {
                if(BaseMembers.PatternRead(subject, subpattern) is { } reach)
                {
                    reaches.Add((reach, subpattern.MemberType));
                }
            }
        }

        while(reaches.Any(each => asked.Contains(each.Reach.Closing.Definition)
            && Asked(each.Type) is { Definition: MemberType next }
            && !next.TypeParametersList.Exists(SlotRoutes.IsValueRouted)
            && asked.Add(next)))
        {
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

        var forwarded = new Dictionary<MemberType, IReadOnlyList<Forwarded>>(ReferenceEqualityComparer.Instance);

        foreach(var (reach, _) in reaches.Where(each => asked.Contains(each.Reach.Closing.Definition) && BaseMembers.Owner(each.Reach) is null))
        {
            var definition = (MemberType)reach.Closing.Definition;
            var forwards = forwarded.TryGetValue(definition, out var found) ? found : [];

            if(!forwards.Any(each => ReferenceEquals(each.Member, reach.Member)))
            {
                forwarded[definition] = [.. forwards, new Forwarded(reach.Member, reach.Path)];
            }
        }

        var based = bindings.Where(binding => asked.Contains(binding.Definition)).ToList();

        return new Discovered(
            asked,
            answering,
            aggregates.Where(entry => entry.Value.Count > 0).ToDictionary(entry => entry.Key, entry => entry.Value, (IEqualityComparer<MemberType>)ReferenceEqualityComparer.Instance),
            [.. based.Where(binding => binding.Copied).Select(binding => binding.Local)],
            [.. based.Select(binding => binding.Local)],
            [.. based.Where(binding => lent.Contains(binding.Local)).Select(binding => binding.Local)],
            forwarded,
            matched);
    }

    // A binding lent whole by location is declared as the object its parameter's place holds.
    private static IEnumerable<LocalVariable> LentWhole(object node)
    {
        if(node is not InvocationExpression { Parameters: { } parameters } invocation)
        {
            yield break;
        }

        for(var i = 0; i < invocation.Arguments.Count && i < parameters.Count; i++)
        {
            if((parameters[i].Modifier.Direction is not ByRefDirection.None || LendingConvention.ByLocation(parameters[i]))
                && Peeled(invocation.Arguments[i]) is LocalReferenceExpression { Local: var local })
            {
                yield return local;
            }
        }
    }

    private static Expression Peeled(Expression argument)
    {
        while(true)
        {
            var next = argument switch
            {
                CloneExpression clone => clone.Source,
                ImplicitConversionExpression { Operator: null } or CastExpression { Operator: null } => Operands.Unwrapped(argument),
                _ => argument,
            };

            if(ReferenceEquals(next, argument))
            {
                return argument;
            }

            argument = next;
        }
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
    IReadOnlyList<LocalVariable> Copied,
    IReadOnlyList<LocalVariable> Bound,
    IReadOnlyList<LocalVariable> Held,
    IReadOnlyDictionary<MemberType, IReadOnlyList<Forwarded>> Forwarded,
    IReadOnlyDictionary<PropertyPattern, IMistType> Matched);

internal sealed record Forwarded(object Member, IReadOnlyList<ConstructedType>? Path);

internal sealed record Converted(ConstructedType Target, ConstructedType? Source, string? Slicer, IMistType? Ancestor);