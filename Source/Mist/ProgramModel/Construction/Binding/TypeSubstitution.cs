using System.Diagnostics.CodeAnalysis;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// A map rather than an ordinal index: each declaration numbers its own type parameters from zero, so
/// a generic method's first shares an ordinal with its enclosing type's first, and an index would
/// answer for the method's parameter out of the receiver's arguments.
/// </summary>
internal sealed partial class TypeSubstitution
{
    public static readonly TypeSubstitution Empty = new([]);

    private readonly Dictionary<TypeParameter, IMistType> bindings;

    private readonly Dictionary<TypeParameter, IMistType?> wholePacks;

    public bool IsSettled { get; private init; }

    public IReadOnlyDictionary<TypeParameter, IMistType> Bindings => bindings;

    private TypeSubstitution(
        Dictionary<TypeParameter, IMistType> bindings, Dictionary<TypeParameter, IMistType?>? wholePacks = null)
    {
        this.bindings = bindings;
        this.wholePacks = wholePacks ?? [];
    }

    public static TypeSubstitution ForReceiver(ConstructedType? receiver)
    {
        if(receiver is null)
        {
            return Empty;
        }

        var enclosing = ForReceiver(receiver.Enclosing);

        return receiver.Definition is IHasTypeParameters definition
            ? enclosing.Extend(ByOrdinal(definition.TypeParametersList, receiver.TypeArguments))
            : enclosing
            ;
    }

    public static TypeSubstitution ForMember(
        ConstructedType? receiver, LookupResult found, TypeInterner? interner, IMistType? source = null)
    {
        return ForPath(SpreadProjection.IsClosed(found) ? null : receiver, ReachedThrough(found), interner).WithAssociatedTypes(source, interner);
    }

    /// <summary>
    /// The receiver's own mapping composed with one per constructed base the member was reached
    /// through, which is what an INHERITED member of a generic base needs: <c>Container.T</c> is bound
    /// to <c>ExtendedContainer.T</c> by the base clause and only then to <c>int</c> by the receiver, so
    /// neither step alone answers. Each base's arguments are resolved through the map built so far
    /// before becoming bindings themselves, so the composition works to any depth and does not assume a
    /// base reuses its deriver's parameter names or order.
    /// </summary>
    public static TypeSubstitution ForPath(
        ConstructedType? receiver, IReadOnlyList<ConstructedType>? path, TypeInterner? interner)
    {
        var closing = ForReceiver(receiver).ThroughPath(path, interner);
        return interner is null ? closing.Settled() : closing;
    }

    public TypeSubstitution ThroughPath(IReadOnlyList<ConstructedType>? path, TypeInterner? interner)
    {
        var substitution = this;

        foreach(var construction in path ?? [])
        {
            var closed = (ConstructedType)substitution.Apply(construction, interner);
            substitution = substitution.Extend(ForReceiver(closed));
        }

        return substitution;
    }

    private static IReadOnlyList<ConstructedType> ReachedThrough(LookupResult found)
    {
        return found switch
        {
            FieldResult field => field.BaseConstructions,
            PropertyResult property => property.BaseConstructions,
            _ => [],
        };
    }

    /// <param name="typeArguments">
    /// A null entry is skipped rather than bound, leaving its parameter for <see cref="Unbound"/>.
    /// </param>
    public static TypeSubstitution ForMethod(IOverload method, IReadOnlyList<IMistType?> typeArguments)
    {
        return ByPosition(method.TypeParametersList, typeArguments);
    }

    public static TypeSubstitution ForParameters(
        IReadOnlyList<TypeParameter> parameters, IReadOnlyList<IMistType?> typeArguments)
    {
        return ByPosition(parameters, typeArguments);
    }

    /// <summary>
    /// Arguments follow this declaration's parameter list. A projected extension preserves CLR ordinals
    /// across its block and method, so an ordinal is not an index into either declaration's arguments.
    /// </summary>
    private static TypeSubstitution ByPosition(
        IReadOnlyList<TypeParameter> parameters, IReadOnlyList<IMistType?> arguments)
    {
        var bindings = new Dictionary<TypeParameter, IMistType>();

        for(var i = 0; i < parameters.Count && i < arguments.Count; i++)
        {
            if(arguments[i] is { } argument)
            {
                bindings[parameters[i]] = argument;
            }
        }

        return bindings.Count == 0 ? Empty : new TypeSubstitution(bindings);
    }

    private static TypeSubstitution ByOrdinal(
        IReadOnlyList<TypeParameter> parameters, IReadOnlyList<IMistType?> arguments)
    {
        var bindings = new Dictionary<TypeParameter, IMistType>();

        foreach(var parameter in parameters)
        {
            if(parameter.Ordinal < arguments.Count && arguments[parameter.Ordinal] is { } argument)
            {
                bindings[parameter] = argument;
            }
        }

        return bindings.Count == 0 ? Empty : new TypeSubstitution(bindings);
    }

    /// <summary>
    /// <see cref="ForReceiver"/> and <see cref="ForMethod"/> bind parameters of different
    /// declarations, so no key is in both maps and the last write below never loses a binding.
    /// </summary>
    public TypeSubstitution Extend(TypeSubstitution other)
    {
        if(other.bindings.Count == 0)
        {
            return this;
        }

        if(bindings.Count == 0)
        {
            return other;
        }

        var combined = new Dictionary<TypeParameter, IMistType>(bindings);
        var packs = new Dictionary<TypeParameter, IMistType?>(wholePacks);

        foreach(var (parameter, argument) in other.bindings)
        {
            combined[parameter] = argument;
            _ = packs.Remove(parameter);
        }

        foreach(var (parameter, whole) in other.wholePacks)
        {
            packs[parameter] = whole;
        }

        return new TypeSubstitution(combined, packs) { IsSettled = IsSettled || other.IsSettled };
    }

    public TypeSubstitution CloseArguments(TypeSubstitution enclosing, TypeInterner interner)
    {
        Dictionary<TypeParameter, IMistType>? closed = null;
        foreach(var (parameter, argument) in bindings)
        {
            var substituted = enclosing.Apply(argument, interner);
            if(!ReferenceEquals(argument, substituted))
            {
                closed ??= new(bindings);
                closed[parameter] = substituted;
            }
        }

        if(closed is null && wholePacks.Count == 0)
        {
            return this;
        }

        return new TypeSubstitution(closed ?? bindings, wholePacks.ToDictionary(
            pair => pair.Key, pair => pair.Value is { } pack ? enclosing.Apply(pack, interner) : null));
    }

    /// <summary>
    /// A whole-pack constraint holds of each element on its own (variadics Requirement 11.1), so a
    /// constraint that names its pack is judged with the pack rebound to the one element under judgment
    /// rather than to the pack the closing bound it to. Only the BARE name is rebound to an element: a
    /// spread of the pack, or an index into it, still reads the pack the closing bound -- an element has
    /// nothing to spread -- and stays as written where nothing bound one. A pack bound to a whole pack is
    /// bound outright.
    /// </summary>
    public TypeSubstitution With(TypeParameter parameter, IMistType argument)
    {
        var packs = new Dictionary<TypeParameter, IMistType?>(wholePacks);

        if(!parameter.IsPack || argument is LiftedType { Value: TypePackValue } or TypeParameter { IsPack: true })
        {
            _ = packs.Remove(parameter);
        }
        else if(!packs.ContainsKey(parameter))
        {
            packs[parameter] = bindings.GetValueOrDefault(parameter);
        }

        return new TypeSubstitution(new Dictionary<TypeParameter, IMistType>(bindings) { [parameter] = argument }, packs);
    }

    public TypeSubstitution Settled()
    {
        if(IsSettled)
        {
            return this;
        }

        var closed = bindings.Where(pair => !ReferenceEquals(pair.Key, pair.Value)).ToList();
        var mentioned = closed.SelectMany(pair => TypeParameterOccurrences.In(pair.Value)).Distinct()
            .Where(parameter => !parameter.IsPack && closed.Exists(pair => ReferenceEquals(pair.Key, parameter is SettledParameter standIn ? standIn.Written : parameter)))
            .ToList();

        if(mentioned.Count == 0)
        {
            return this;
        }

        var standing = new TypeSubstitution(mentioned.Where(parameter => parameter is not SettledParameter)
            .ToDictionary(parameter => parameter, parameter => (IMistType)parameter.Settled));
        return new TypeSubstitution(bindings.ToDictionary(pair => pair.Key, pair => standing.Apply(pair.Value, interner: null)), wholePacks) { IsSettled = true };
    }

    private bool TryGetPack(TypeParameter parameter, [NotNullWhen(true)] out IMistType? whole)
    {
        if(wholePacks.TryGetValue(parameter, out whole))
        {
            return whole is not null;
        }

        return bindings.TryGetValue(parameter, out whole);
    }

    /// <summary>
    /// An array needs no arm of its own, being a construction of <c>Standard.Array</c>.
    /// </summary>
    /// <param name="interner">
    /// Null from the emitter's struct flattening, which has none: the interner belongs to construction
    /// and nothing hands it across. Without one the construction built here is equal to the interned
    /// one but not the same object, which the conversion relation does not mind, since it compares
    /// types by qualified name.
    /// </param>
    public IMistType Apply(IMistType type, TypeInterner? interner)
    {
        if(bindings.Count == 0)
        {
            return type;
        }

        if(type is PackElementType element)
        {
            if(element.Projection is { } projection)
            {
                var closed = (TupleType)Apply(projection, interner);
                return ReferenceEquals(closed, projection) || closed.ElementTypes.Count == 0 ? element : SpreadProjection.OneOf(closed, 0, interner);
            }

            return TryGetPack(element.Pack, out var bound) && bound is LiftedType { Value: TypePackValue closing }
                ? ElementAt(closing, element) ?? type
                : type;
        }

        if(type is QualifiedType qualified)
        {
            var referent = Apply(qualified.ReferentType, interner);
            return ReferenceEquals(referent, qualified.ReferentType) ? qualified
                : interner?.GetOrCreateQualifiedType(referent, qualified.Ownership)
                    ?? QualifiedType.Create(referent, qualified.Ownership);
        }

        if(ApplyAssociatedType(type, interner) is { } associated)
        {
            return associated;
        }

        if(type is TypeParameter parameter)
        {
            if(parameter is SettledParameter { Written: var written })
            {
                return IsSettled || !bindings.TryGetValue(written, out var rebound) ? type : rebound;
            }

            if(!bindings.TryGetValue(parameter, out var argument)
                && (parameter.EnclosingParameter is not { } original || !bindings.TryGetValue(original, out argument)))
            {
                return type;
            }

            return argument is UnknownType && parameter is { IsDependent: true, Domain: { } domain }
                ? interner?.GetOrCreateUnknownValue(domain) ?? new UnknownValueType(domain)
                : argument;
        }

        if(type is SpreadType spread)
        {
            // A spread standing alone rather than inside a pack slot has nowhere to expand INTO, so
            // it substitutes its operand and stays a spread; the slot it lands in does the rest.
            var operand = spread.Operand is TypeParameter rebound && wholePacks.TryGetValue(rebound, out var whole)
                ? whole ?? rebound
                : Apply(spread.Operand, interner);
            return ReferenceEquals(operand, spread.Operand) ? spread : new SpreadType(operand);
        }

        if(type is LiftedType { Value: TypePackValue pack } lifted)
        {
            return ApplyToPack(lifted, pack, interner);
        }

        if(type is UnionType union)
        {
            return ApplyToUnion(union, interner);
        }

        if(type is AnonymousType anonymous)
        {
            var fields = anonymous.Fields.Select(field => Apply(field.Type, interner)).ToArray();
            if(fields.SequenceEqual(anonymous.Fields.Select(field => field.Type), ReferenceEqualityComparer.Instance))
            {
                return anonymous;
            }

            return interner?.GetOrCreateAnonymousType(anonymous.MemberNames, fields) ?? new AnonymousType(anonymous.MemberNames, fields);
        }

        if(type is RefinedType refined)
        {
            var refinedBase = Apply(refined.BaseType, interner);
            var closing = Close(refined, interner);

            return closing is not null ? refined.Close(refinedBase, closing)
                : ReferenceEquals(refinedBase, refined.BaseType) ? refined : new RefinedType(refined, refinedBase);
        }

        if(type is FunctionType function)
        {
            return ApplyToFunction(function, interner);
        }

        if(type is TupleType tuple)
        {
            return ApplyToTuple(tuple, named: null, interner);
        }

        if(type is NamedTupleType namedTuple)
        {
            return ApplyToTuple(namedTuple.Underlying, namedTuple, interner);
        }

        if(type is MemberType or EnumType && EnclosingInstantiation(((MistType)type).DeclaringType, interner) is { } carried)
        {
            return Construct(type, [], carried, interner);
        }

        if(type is not ConstructedType constructed)
        {
            return type;
        }

        var substituted = new IMistType[constructed.TypeArguments.Count];
        var parameters = (constructed.Definition as IHasTypeParameters)?.TypeParametersList;
        var changed = false;

        for(var i = 0; i < substituted.Length; i++)
        {
            var argument = constructed.TypeArguments[i];
            // A forwarded unknown takes the destination slot's domain. A scalar use still needs the source parameter's domain.
            substituted[i] = parameters is not null && i < parameters.Count && parameters[i] is { IsDependent: true, IsPack: false }
                && argument is TypeParameter { IsDependent: true, IsPack: false } slot && bindings.GetValueOrDefault(slot) is UnknownType unknown
                    ? unknown
                    : Apply(argument, interner);
            changed |= !ReferenceEquals(substituted[i], argument);
        }

        var enclosing = constructed.Enclosing is { } reached
            ? (ConstructedType)Apply(reached, interner)
            : EnclosingInstantiation((constructed.Definition as MistType)?.DeclaringType, interner);
        changed |= !ReferenceEquals(enclosing, constructed.Enclosing);

        if(!changed)
        {
            return type;
        }

        return Construct(constructed.Definition, substituted, enclosing, interner, constructed.ClrNonVectorArrayRank);
    }

    /// <summary>
    /// What this use supplies for the dependent parameters a refinement's bounds name. The predicate is
    /// shared with its declaration and never rewritten, so the values travel beside it; null where this
    /// substitution supplies none of them.
    /// </summary>
    private Dictionary<TypeParameter, IMistType>? Close(RefinedType refined, TypeInterner? interner)
    {
        Dictionary<TypeParameter, IMistType>? closed = null;

        foreach(var parameter in (refined.Predicate is { } bound ? NamedDependents(bound) : refined.ComparedParameters).Distinct())
        {
            var current = refined.Closing.TryGetValue(parameter, out var held) ? held : parameter;
            var applied = Apply(current, interner);

            if(!ReferenceEquals(applied, current))
            {
                closed ??= new Dictionary<TypeParameter, IMistType>(refined.Closing);
                closed[parameter] = applied;
            }
        }

        return closed;
    }

    internal static IEnumerable<TypeParameter> NamedDependents(Pattern? predicate)
    {
        return predicate switch
        {
            ComparisonPattern { Bound: TypeReferenceExpression { ReferencedType: TypeParameter { IsDependent: true, IsPack: false } named } } => [named],
            ConjunctionPattern conjunction => conjunction.Operands.SelectMany(NamedDependents),
            DisjunctionPattern disjunction => disjunction.Operands.SelectMany(NamedDependents),
            NegatedPattern negated => NamedDependents(negated.Operand),
            TypeTestPattern { Refinement: var refinement } => NamedDependents(refinement),
            _ => [],
        };
    }

    /// <summary>
    /// The type <paramref name="element"/> is once its pack is closed with <paramref name="closing"/>: the
    /// type written there, or the element of a pack spread across that position. No index can be counted
    /// past a spread of no fixed size, and only a pack of no fixed size either can end in one. Null
    /// where the element cannot be counted to.
    /// </summary>
    private static IMistType? ElementAt(TypePackValue closing, PackElementType element)
    {
        var index = element.Index;

        foreach(var written in closing.Elements)
        {
            if(written is not SpreadType spread)
            {
                if(index == 0)
                {
                    return written;
                }

                index--;
                continue;
            }

            if(spread.Operand is not TypeParameter { PackLength: { } length } spliced)
            {
                return element.Pack.PackLength is null && spread.Operand is TypeParameter { IsPack: true } open && ReferenceEquals(written, closing.Elements[^1])
                    ? open.ElementAt(index)
                    : null;
            }

            if(index < length)
            {
                return spliced.ElementAt(index);
            }

            index -= length;
        }

        return null;
    }

    /// <summary>
    /// The instantiation a nested DEFINITION is carried under when this map binds its enclosing generic:
    /// Span's GetEnumerator is declared to return Enumerator, and on a Span of int it returns the
    /// Enumerator of Span of int, which is how C# reads the bare name inside the enclosing body too. Null
    /// when the map binds nothing along the chain, so inside its own body a definition stays itself. An
    /// unbound parameter stands for itself, and a non-generic on the chain contributes a construction
    /// only when something further out did.
    /// </summary>
    public ConstructedType? EnclosingInstantiation(MistType? declaring, TypeInterner? interner)
    {
        if(declaring is not (MemberType or EnumType))
        {
            return null;
        }

        var outer = EnclosingInstantiation(declaring.DeclaringType, interner);
        var parameters = declaring is IHasTypeParameters generic ? generic.TypeParametersList : [];
        var arguments = new IMistType[parameters.Count];
        var bound = false;

        for(var i = 0; i < arguments.Length; i++)
        {
            arguments[i] = bindings.TryGetValue(parameters[i], out var argument) ? argument : parameters[i];
            bound |= !ReferenceEquals(arguments[i], parameters[i]);
        }

        if(!bound && outer is null)
        {
            return null;
        }

        return Construct(declaring, arguments, outer, interner);
    }

    internal static ConstructedType Construct(
        IMistType definition, IReadOnlyList<IMistType> arguments, ConstructedType? enclosing, TypeInterner? interner, int? clrNonVectorArrayRank = null)
    {
        if(interner is not null)
        {
            return interner.GetOrCreateConstructedType(definition, arguments, enclosing, clrNonVectorArrayRank);
        }

        (definition, arguments) = ClassType.Project(definition, arguments);
        return new ConstructedType(definition, arguments, enclosing, clrNonVectorArrayRank);
    }

    /// <summary>
    /// A pack's elements substituted, with a spread among them replaced by the elements of the pack
    /// it names rather than by that pack. That splice is the whole of what a spread means, and it is
    /// why a pack cannot be substituted element-for-element: one element becomes many, or none.
    /// </summary>
    private IMistType ApplyToPack(LiftedType lifted, TypePackValue pack, TypeInterner? interner)
    {
        var elements = new List<IMistType>(pack.Elements.Length);
        var changed = false;

        foreach(var element in pack.Elements)
        {
            if(element is SpreadType spread
                && spread.Operand is TypeParameter parameter
                && TryGetPack(parameter, out var bound)
                && bound is LiftedType { Value: TypePackValue spliced })
            {
                elements.AddRange(spliced.Elements);
                changed = true;
                continue;
            }

            var substituted = Apply(element, interner);
            changed |= !ReferenceEquals(substituted, element);
            elements.Add(substituted);
        }

        if(!changed)
        {
            return lifted;
        }

        var value = new TypePackValue(elements);

        return interner is null ? new LiftedType(lifted.Type, value) : interner.LiftPack(lifted.Type, value);
    }

    private IMistType ApplyToFunction(FunctionType function, TypeInterner? interner)
    {
        // A spread among the parameters splices, as it does in a pack slot and in a tuple. It gets
        // here because a Func construction collapses to this type BEFORE its pack is bound, so
        // `type Action<params TArgs> = Func<TArgs..., void>` leaves the spread sitting in a
        // parameter list rather than in the argument list it was written in.
        var parameters = new List<IMistType>(function.ParameterTypes.Count);
        var changed = false;

        foreach(var parameter in function.ParameterTypes)
        {
            if(parameter is SpreadType spread
                && spread.Operand is TypeParameter packParameter
                && TryGetPack(packParameter, out var bound)
                && bound is LiftedType { Value: TypePackValue spliced })
            {
                parameters.AddRange(spliced.Elements);
                changed = true;
                continue;
            }

            var substituted = Apply(parameter, interner);
            changed |= !ReferenceEquals(substituted, parameter);
            parameters.Add(substituted);
        }

        var returnType = Apply(function.ReturnType, interner);
        var clrDelegate = function.ClrDelegateType is { } nominal ? Apply(nominal, interner) : null;
        changed |= !ReferenceEquals(returnType, function.ReturnType) || !ReferenceEquals(clrDelegate, function.ClrDelegateType);

        if(!changed)
        {
            return function;
        }

        return interner is null
            ? new FunctionType(parameters, returnType, function.IsPure, clrDelegate)
            : interner.GetOrCreateFunctionType(parameters, returnType, function.IsPure, clrDelegate)
            ;
    }

    /// <summary>
    /// Splices a spread as <see cref="ApplyToPack"/> does: `(TArgs...)` is one element standing for
    /// however many the pack holds.
    /// </summary>
    private IMistType ApplyToTuple(TupleType tuple, NamedTupleType? named, TypeInterner? interner)
    {
        var elements = new List<IMistType>(tuple.ElementTypes.Count);
        var names = named is null ? null : new List<string?>(tuple.ElementTypes.Count);
        var changed = false;

        for(var index = 0; index < tuple.ElementTypes.Count; index++)
        {
            var element = tuple.ElementTypes[index];
            if(element is SpreadType { Operand: TypeParameter parameter }
                && TryGetPack(parameter, out var bound)
                && bound is LiftedType { Value: TypePackValue spliced })
            {
                elements.AddRange(spliced.Elements);
                names?.AddRange(Enumerable.Repeat<string?>(null, spliced.Elements.Length));
                changed = true;
                continue;
            }

            var substituted = Apply(element, interner);
            changed |= !ReferenceEquals(substituted, element);
            elements.Add(substituted);
            names?.Add(index < named!.ElementNames.Count ? named.ElementNames[index] : null);
        }

        if(!changed)
        {
            return (ITupleType?)named ?? tuple;
        }

        var structural = interner?.GetOrCreateTupleType(elements) ?? new TupleType(elements);
        return names is null ? structural : new NamedTupleType(structural, names);
    }

    private IMistType ApplyToUnion(UnionType union, TypeInterner? interner)
    {
        var substituted = new IMistType[union.Constituents.Count];
        var changed = false;

        for(var i = 0; i < substituted.Length; i++)
        {
            substituted[i] = Apply(union.Constituents[i], interner);
            changed |= !ReferenceEquals(substituted[i], union.Constituents[i]);
        }

        if(!changed)
        {
            return union;
        }

        if(interner is not null)
        {
            return interner.GetOrCreateUnionType(substituted);
        }

        var normalized = UnionType.NormalizeConstituents(substituted);

        return normalized.Count == 1 ? normalized[0] : new UnionType(normalized);
    }

    public IReadOnlyList<TypeParameter> Unbound(IReadOnlyList<TypeParameter> parameters)
    {
        List<TypeParameter>? unbound = null;

        foreach(var parameter in parameters)
        {
            if(!bindings.ContainsKey(parameter))
            {
                unbound ??= [];
                unbound.Add(parameter);
            }
        }

        return unbound ?? [];
    }
}