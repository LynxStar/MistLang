using System.Runtime.CompilerServices;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Resolution;

internal sealed class TypeInterner(IEmittedConversions? conversions = null)
{
    private readonly Dictionary<(TypeParameter Receiver, TypeSlot Slot, IMistType Closing, TypeListKey Arguments), AssociatedType> associatedTypes = [];
    private readonly Dictionary<ConstructedTypeKey, ConstructedType> constructedTypes = [];
    private readonly Dictionary<UnionTypeKey, UnionType> unionTypes = [];
    private readonly Dictionary<TypeListKey, TupleType> tupleTypes = [];
    private readonly Dictionary<(TypeListKey Shape, bool IsPure, IMistType? ClrDelegateType), FunctionType> functionTypes = [];
    private readonly Dictionary<AnonymousTypeKey, AnonymousType> anonymousTypes = [];
    private readonly Dictionary<LiftedTypeKey, LiftedType> liftedTypes = [];
    private readonly Dictionary<IMistType, UnknownValueType> unknownValueTypes = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(IMistType Domain, IMistType Refinement, IMistType? Contract, TypeParameter? Slot), RefinementArgument> refinementArguments = [];
    private readonly Dictionary<(IMistType Referent, OwnershipKind Ownership), QualifiedType> qualifiedTypes = [];
    private readonly InternedSequence<ConstructedType> constructedSequence = new();
    private readonly InternedSequence<UnionType> unionSequence = new();
    private readonly InternedSequence<LiftedType> liftedSequence = new();
    private readonly HashSet<SlotCapture> pending = new(ReferenceEqualityComparer.Instance);
    private readonly Stack<List<SlotCapture>> attempts = new();

    private IEmittedConversions? emitted = conversions;

    public IEmittedConversions Emitted => emitted ?? throw new InvalidOperationException("The ambient provider has not registered emitted conversions.");

    public void RegisterConversions(IEmittedConversions conversions)
    {
        if(emitted is not null)
        {
            throw new InvalidOperationException("Emitted conversions are already registered.");
        }

        emitted = conversions;
    }

    public TypeInterner Isolated()
    {
        return new TypeInterner(emitted);
    }

    public IEmittedArgument Describe(Expression value)
    {
        return Emitted.Describe(value, this);
    }

    internal T Collect<T>(List<SlotCapture> captures, Func<T> bind)
    {
        attempts.Push(captures);
        try
        {
            return bind();
        }
        finally
        {
            _ = attempts.Pop();
        }
    }

    public void Made(SlotCapture capture)
    {
        if(attempts.TryPeek(out var captures))
        {
            captures.Add(capture);
            _ = pending.Add(capture);
        }
    }

    // Intern even the types of discarded trees. List a type only once every capture it names belongs to a retained tree.
    internal void Retain(List<SlotCapture> captures)
    {
        if(attempts.TryPeek(out var enclosing))
        {
            enclosing.AddRange(captures);
        }
        else
        {
            pending.ExceptWith(captures);
        }
    }

    private bool IsListed(IMistType type)
    {
        return pending.Count == 0 || !TypeParameterOccurrences.BearsCapture(type, pending.Contains);
    }

    public IMistType GetOrCreateQualifiedType(IMistType type, OwnershipKind ownership)
    {
        if(type is ErrorType || ownership == OwnershipKind.Unrestricted)
        {
            return type;
        }

        var referent = type is QualifiedType qualified ? qualified.ReferentType : type;
        var key = (referent, ownership);

        if(!qualifiedTypes.TryGetValue(key, out var result))
        {
            result = new QualifiedType(referent, ownership);
            qualifiedTypes[key] = result;
        }

        return result;
    }

    /// <summary>
    /// The overloads exist so a caller cannot choose the CLR box. Identity is keyed on
    /// the boxed value, so a boxed <c>int</c> and a boxed <c>long</c> of equal numeric
    /// value would be different keys. Widening every integral value to
    /// <see cref="long"/> at the signature removes the choice, and
    /// <paramref name="type"/> is what distinguishes an <c>int</c> from a <c>byte</c>.
    /// </summary>
    public LiftedType LiftLiteral(IMistType type, long value)
    {
        return GetOrCreateLifted(type, value);
    }

    /// <summary>
    /// The one overload whose box depends on the value: a <see cref="ulong"/> that a long holds
    /// is boxed as that long, so <c>5UL</c> and <c>5</c> stay one key, and only ulong's upper half,
    /// which no long holds, keeps its own box.
    /// </summary>
    public LiftedType LiftLiteral(IMistType type, ulong value)
    {
        return value <= long.MaxValue ? GetOrCreateLifted(type, (long)value) : GetOrCreateLifted(type, value);
    }

    /// <inheritdoc cref="LiftLiteral(IMistType, long)"/>
    public LiftedType LiftLiteral(IMistType type, bool value)
    {
        return GetOrCreateLifted(type, value);
    }

    /// <inheritdoc cref="LiftLiteral(IMistType, long)"/>
    public LiftedType LiftLiteral(IMistType type, char value)
    {
        return GetOrCreateLifted(type, value);
    }

    /// <summary>
    /// The canonical lifted type for a bound PACK -- a comptime <c>Type[]</c> filling one slot.
    /// Interned exactly as a lifted integer is, which is what makes two constructions of a variadic
    /// family the same type when and only when their packs hold the same types in the same order.
    /// </summary>
    public LiftedType LiftPack(IMistType domain, TypePackValue value)
    {
        return GetOrCreateLifted(domain, value);
    }

    /// <summary>
    /// What reading a dependent slot closed by <paramref name="argument"/> yields: the value lifted in the
    /// slot's own primitive, not the literal's. An integral literal lifts as an int whatever it closes, and a
    /// long slot's read is still a long; the closing itself keeps the literal's lift, which is its identity.
    /// </summary>
    public IMistType ReadOf(TypeParameter slot, IMistType argument)
    {
        return slot is { IsDependent: true, IsPack: false, Domain: { } domain }
            && argument is LiftedType lifted
            && DependentDomains.Primitive(domain) is { } primitive
            && DependentDomains.Holds(primitive, lifted.Value)
                ? GetOrCreateLifted(primitive, lifted.Value)
                : argument;
    }

    public LiftedType Relift(LiftedType lifted, IMistType domain)
    {
        return GetOrCreateLifted(domain, lifted.Value);
    }

    private LiftedType GetOrCreateLifted(IMistType type, object value)
    {
        var key = new LiftedTypeKey(type, value);

        if(liftedTypes.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var lifted = new LiftedType(type, value);
        liftedTypes[key] = lifted;
        liftedSequence.Add(lifted);
        return lifted;
    }

    /// <summary>
    /// Returns the canonical <see cref="UnknownValueType"/> for a domain — a dependent argument
    /// whose value is not statically known.
    /// <para>
    /// Keyed on the domain alone, since there is no value to distinguish two of them. One
    /// unknown-of-int is therefore shared by every unsized array, which is what keeps
    /// <c>int[]</c> a single interned type however many times it is written.
    /// </para>
    /// </summary>
    public UnknownValueType GetOrCreateUnknownValue(IMistType domain)
    {
        if(unknownValueTypes.TryGetValue(domain, out var existing))
        {
            return existing;
        }

        var unknownValue = new UnknownValueType(domain);
        unknownValueTypes[domain] = unknownValue;
        return unknownValue;
    }

    public RefinementArgument GetOrCreateRefinement(IMistType domain, IMistType refinement, IMistType? contract, TypeParameter? slot = null)
    {
        var key = (domain, refinement, contract, slot);

        if(refinementArguments.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var argument = new RefinementArgument(domain, refinement, contract, slot);
        refinementArguments[key] = argument;
        return argument;
    }

    public AssociatedType GetOrCreateAssociatedType(
        TypeParameter receiver, TypeSlot slot, IMistType closing, IReadOnlyList<IMistType> arguments)
    {
        var key = (receiver, slot, closing, new TypeListKey(arguments));
        if(!associatedTypes.TryGetValue(key, out var type))
        {
            type = new AssociatedType(receiver, slot, closing, arguments);
            associatedTypes.Add(key, type);
        }

        return type;
    }

    /// <summary>
    /// Arguments are keyed by reference, so ones that differ only by decoration, such as named and
    /// unnamed tuples, give distinct instances; <see cref="TypeIdentity.Same"/> reads through that.
    /// </summary>
    public ConstructedType GetOrCreateConstructedType(
        IMistType definition, IReadOnlyList<IMistType> typeArguments, ConstructedType? enclosing = null, int? clrNonVectorArrayRank = null)
    {
        (definition, typeArguments) = ClassType.Project(definition, typeArguments);
        var key = new ConstructedTypeKey(definition, typeArguments, enclosing, clrNonVectorArrayRank);

        if(constructedTypes.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var constructed = new ConstructedType(definition, typeArguments, enclosing, clrNonVectorArrayRank);
        constructedTypes[key] = constructed;

        constructedSequence.Add(constructed, IsListed(constructed) ? null : IsListed);

        return constructed;
    }

    /// <summary>
    /// Returns the canonical union for the given constituents: nested unions are flattened,
    /// duplicates dropped, and the rest sorted by qualified name, so <c>int | string</c>,
    /// <c>string | int</c> and <c>(int | string) | string</c> are one interned type. A single
    /// surviving constituent is returned bare rather than wrapped, which is why the result is
    /// not typed <see cref="UnionType"/>.
    /// </summary>
    public IMistType GetOrCreateUnionType(IReadOnlyList<IMistType> constituents)
    {
        var normalized = UnionType.NormalizeConstituents(constituents);

        if(normalized.Count == 1)
        {
            return normalized[0];
        }

        var key = new UnionTypeKey(normalized);

        if(unionTypes.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var union = new UnionType(normalized);
        unionTypes[key] = union;

        unionSequence.Add(union, IsListed(union) ? null : IsListed);

        return union;
    }

    /// <summary>
    /// Every distinct union interned so far; the backend reads this to synthesize the
    /// carrier structs program-wide.
    /// </summary>
    public IReadOnlyCollection<UnionType> UnionTypes => unionSequence;

    /// <summary>
    /// Every distinct dependent VALUE the program mentions, which is what the backend needs to
    /// carry one: interning is already keyed on the domain and the value together, so this set is
    /// exactly the (domain, value) pairs a carrier has to exist for.
    /// </summary>
    public IReadOnlyCollection<LiftedType> LiftedTypes => liftedSequence;

    public IReadOnlyCollection<ConstructedType> ConstructedTypes => constructedSequence;

    public TupleType GetOrCreateTupleType(IReadOnlyList<IMistType> elementTypes)
    {
        var key = new TypeListKey(elementTypes);

        if(tupleTypes.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var tuple = new TupleType(elementTypes);
        tupleTypes[key] = tuple;
        return tuple;
    }

    public FunctionType GetOrCreateFunctionType(
        IReadOnlyList<IMistType> parameterTypes, IMistType returnType, bool isPure = false, IMistType? clrDelegateType = null)
    {
        var function = new FunctionType(parameterTypes, returnType, isPure, clrDelegateType);
        var key = (new TypeListKey(function.TypeArgumentsInSourceOrder()), isPure, clrDelegateType);

        if(functionTypes.TryGetValue(key, out var existing))
        {
            return existing;
        }

        functionTypes[key] = function;
        return function;
    }

    public AnonymousType GetOrCreateAnonymousType(
        IReadOnlyList<string> memberNames, IReadOnlyList<IMistType> memberTypes)
    {
        var key = new AnonymousTypeKey(memberNames, memberTypes);

        if(anonymousTypes.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var anonymous = new AnonymousType(memberNames, memberTypes);
        anonymousTypes[key] = anonymous;
        return anonymous;
    }

    /// <summary>
    /// Refined types are not interned — each declaration site
    /// produces a distinct type instance even if the predicate is textually identical.
    /// </summary>
    public static RefinedType CreateRefinedType(
        IMistType baseType, SyntaxNode predicateNode, string? name = null, IReadOnlyList<TypeParameter>? compared = null)
    {
        return new RefinedType(baseType, predicateNode, name) { ComparedParameters = compared ?? [] };
    }

    /// <summary>
    /// Key for lifted types: the Mist type's identity plus the value. Mirrors the other
    /// keys in using reference identity for types, and adds value equality for the
    /// constant, so equal numbers of the same Mist type collapse regardless of spelling.
    /// </summary>
    private readonly struct LiftedTypeKey : IEquatable<LiftedTypeKey>
    {
        private readonly IMistType type;
        private readonly object value;
        private readonly int hashCode;

        public LiftedTypeKey(IMistType type, object value)
        {
            this.type = type;
            this.value = value;
            hashCode = HashCode.Combine(RuntimeHelpers.GetHashCode(type), value);
        }

        public bool Equals(LiftedTypeKey other)
        {
            return ReferenceEquals(type, other.type) && value.Equals(other.value);
        }

        public override bool Equals(object? obj)
        {
            return obj is LiftedTypeKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            return hashCode;
        }
    }

    private readonly struct ConstructedTypeKey : IEquatable<ConstructedTypeKey>
    {
        private readonly IMistType definition;
        private readonly IMistType[] typeArguments;
        private readonly ConstructedType? enclosing;
        private readonly int? clrNonVectorArrayRank;
        private readonly int hashCode;

        public ConstructedTypeKey(
            IMistType definition, IReadOnlyList<IMistType> typeArguments, ConstructedType? enclosing, int? clrNonVectorArrayRank)
        {
            this.definition = definition;
            this.typeArguments = typeArguments.ToArray();
            this.enclosing = enclosing;
            this.clrNonVectorArrayRank = clrNonVectorArrayRank;

            var hash = new HashCode();
            hash.Add(RuntimeHelpers.GetHashCode(definition));
            hash.Add(enclosing is null ? 0 : RuntimeHelpers.GetHashCode(enclosing));
            hash.Add(clrNonVectorArrayRank);

            foreach(var arg in this.typeArguments)
            {
                hash.Add(RuntimeHelpers.GetHashCode(arg));
            }

            hashCode = hash.ToHashCode();
        }

        public bool Equals(ConstructedTypeKey other)
        {
            if(!ReferenceEquals(definition, other.definition) || !ReferenceEquals(enclosing, other.enclosing)
                || clrNonVectorArrayRank != other.clrNonVectorArrayRank)
            {
                return false;
            }

            if(typeArguments.Length != other.typeArguments.Length)
            {
                return false;
            }

            for(var i = 0; i < typeArguments.Length; i++)
            {
                if(!ReferenceEquals(typeArguments[i], other.typeArguments[i]))
                {
                    return false;
                }
            }

            return true;
        }

        public override bool Equals(object? obj)
        {
            return obj is ConstructedTypeKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            return hashCode;
        }
    }

    /// <summary>
    /// Key for union types: the normalized constituent list, compared positionally by
    /// reference. Order-independence is the normalization's doing, not the key's.
    /// </summary>
    private readonly struct UnionTypeKey : IEquatable<UnionTypeKey>
    {
        private readonly IReadOnlyList<IMistType> constituents;
        private readonly int hashCode;

        public UnionTypeKey(IReadOnlyList<IMistType> constituents)
        {
            this.constituents = constituents;

            var hash = new HashCode();

            foreach(var c in constituents)
            {
                hash.Add(RuntimeHelpers.GetHashCode(c));
            }

            hashCode = hash.ToHashCode();
        }

        public bool Equals(UnionTypeKey other)
        {
            if(constituents.Count != other.constituents.Count)
            {
                return false;
            }

            for(var i = 0; i < constituents.Count; i++)
            {
                if(!ReferenceEquals(constituents[i], other.constituents[i]))
                {
                    return false;
                }
            }

            return true;
        }

        public override bool Equals(object? obj)
        {
            return obj is UnionTypeKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            return hashCode;
        }
    }

    /// <summary>
    /// Key for a structural type identified by an ordered list of type identities, which is both a
    /// tuple's elements and a function's parameters-then-result. Shared because the two agree on what
    /// identity means and not because they are alike: each keys its OWN dictionary, so a function
    /// from int to int and an <c>(int, int)</c> never collide despite keying equal.
    /// </summary>
    private readonly struct TypeListKey : IEquatable<TypeListKey>
    {
        private readonly IMistType[] elementTypes;
        private readonly int hashCode;

        public TypeListKey(IReadOnlyList<IMistType> elementTypes)
        {
            this.elementTypes = elementTypes.ToArray();

            var hash = new HashCode();

            foreach(var t in this.elementTypes)
            {
                hash.Add(RuntimeHelpers.GetHashCode(t));
            }

            hashCode = hash.ToHashCode();
        }

        public bool Equals(TypeListKey other)
        {
            if(elementTypes.Length != other.elementTypes.Length)
            {
                return false;
            }

            for(var i = 0; i < elementTypes.Length; i++)
            {
                if(!ReferenceEquals(elementTypes[i], other.elementTypes[i]))
                {
                    return false;
                }
            }

            return true;
        }

        public override bool Equals(object? obj)
        {
            return obj is TypeListKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            return hashCode;
        }
    }

    private readonly struct AnonymousTypeKey : IEquatable<AnonymousTypeKey>
    {
        private readonly string[] names;
        private readonly TypeListKey types;
        private readonly int hashCode;

        public AnonymousTypeKey(IReadOnlyList<string> names, IReadOnlyList<IMistType> types)
        {
            this.names = names.ToArray();
            this.types = new TypeListKey(types);

            var hash = new HashCode();
            hash.Add(this.types);

            foreach(var name in this.names)
            {
                hash.Add(name, StringComparer.Ordinal);
            }

            hashCode = hash.ToHashCode();
        }

        public bool Equals(AnonymousTypeKey other)
        {
            return types.Equals(other.types) && names.AsSpan().SequenceEqual(other.names);
        }

        public override bool Equals(object? obj)
        {
            return obj is AnonymousTypeKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            return hashCode;
        }
    }
}