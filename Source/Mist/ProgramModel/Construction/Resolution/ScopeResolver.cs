using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Resolution;

internal sealed partial class ScopeResolver
{
    private const string PositionalAccessorPrefix = "Item";

    private readonly BuilderContext context;

    private int? widestVariadicFamily;

    internal Func<TypeAlias, IMistType?>? AliasTarget { get; set; }

    internal Action<TypeParameter>? DomainCompleter { get; set; }

    internal Func<MistType, MistType?>? ResolveBase { get; set; }

    internal Action<AbstractType>? AbstractCompleter { get; set; }

    public TypeInterner Interner => context.ProgramModel.TypeInterner;

    /// <summary>
    /// The most slots any variadic family in the program declares, which is how far a name has to be
    /// probed before "no such declaration" is the honest answer. Derived rather than chosen: a fixed
    /// ceiling would either be too small for some program or too large for every other.
    /// </summary>
    private int WidestVariadicFamily
    {
        get
        {
            widestVariadicFamily ??= context.ProgramModel.TypesByFQN.Values
                .OfType<IHasTypeParameters>()
                .Where(generic => PackBinding.AbsorbingSlot(generic.TypeParametersList) is not null)
                .Select(generic => generic.TypeParametersList.Count)
                .DefaultIfEmpty(0)
                .Max();

            return widestVariadicFamily.Value;
        }
    }

    public ScopeResolver(BuilderContext context)
    {
        this.context = context;
    }

    internal ScopeResolver(BuilderContext context, ScopeResolver parent) : this(context)
    {
        widestVariadicFamily = parent.widestVariadicFamily;
        AliasTarget = parent.AliasTarget;
        DomainCompleter = parent.DomainCompleter;
        ResolveBase = parent.ResolveBase;
        AbstractCompleter = parent.AbstractCompleter;
        ConstraintCompleter = parent.ConstraintCompleter;
        CompleteProjectionStorage = parent.CompleteProjectionStorage;
        returnLength = parent.returnLength;
        slotValues = parent.slotValues?.Fork(context);
    }

    public IMistType Resolve(TypeReferenceNode typeRef, Scope scope)
    {
        if(typeRef.SingleTypeRefs.Length > 0)
        {
            return ResolveUnion(typeRef, scope);
        }

        return Resolve(typeRef.First, scope);
    }

    private IMistType ResolveUnion(TypeReferenceNode typeRef, Scope scope)
    {
        var constituents = new List<IMistType>(typeRef.SingleTypeRefs.Length + 1)
        {
            Resolve(typeRef.First, scope)
        };

        foreach(var singleRef in typeRef.SingleTypeRefs)
        {
            constituents.Add(Resolve(singleRef, scope));
        }

        context.ProgramModel.CompositeApplications.Record(CompositeKind.Union, constituents, typeRef, scope);
        return context.ProgramModel.TypeInterner.GetOrCreateUnionType(constituents);
    }

    /// <summary>
    /// Resolves a tuple type reference. The structural tuple is always interned by
    /// element types; when this declaration site names any element, the interned type
    /// is wrapped in a (non-interned) <see cref="NamedTupleType"/> that carries the
    /// names without affecting identity.
    /// </summary>
    private IMistType ResolveTuple(TupleSingleTypeRefSingleTypeRefNode tupleRef, Scope scope)
    {
        var elementTypes = new List<IMistType>();
        var elementNames = new List<string?>();

        ResolveTupleElement(tupleRef.First, scope, elementTypes, elementNames);
        ResolveTupleElement(tupleRef.Rest, scope, elementTypes, elementNames);

        foreach(var additional in tupleRef.TupleTypeElements)
        {
            ResolveTupleElement(additional, scope, elementTypes, elementNames);
        }

        context.ProgramModel.CompositeApplications.Record(CompositeKind.Tuple, elementTypes, tupleRef, scope);
        var structural = context.ProgramModel.TypeInterner.GetOrCreateTupleType(elementTypes);

        if(elementNames.Exists(name => name is not null))
        {
            return new NamedTupleType(structural, elementNames);
        }

        return structural;
    }

    /// <summary>
    /// The LAST type argument is the result and the rest are the parameters, so a single argument
    /// takes nothing -- one syntax across every arity, so the grammar needs no zero-parameter form.
    /// </summary>
    internal IMistType ResolveFunction(TypeArgumentListNode arguments, Scope scope, Storm.Runtime.SyntaxNode node)
    {
        var typeArguments = ResolveTypeArguments(arguments, scope);

        context.ProgramModel.CompositeApplications.Record(CompositeKind.Function, typeArguments, node, scope);
        var function = context.ProgramModel.TypeInterner.GetOrCreateFunctionType(
            [.. typeArguments.Take(typeArguments.Count - 1)], typeArguments[^1]);
        context.ProgramModel.ConstructorConstraintClosures.RecordSubstitutionTargetComposite(function, scope);
        return function;
    }

    private void ResolveTupleElement(TupleTypeElementNode element, Scope scope, List<IMistType> types, List<string?> names)
    {
        types.Add(Resolve(element.Type, scope));

        var name = element.Name?.Lexeme;

        if(name is not null && IsReservedTupleElementName(name))
        {
            ReportResolutionFailure(ProgramModelDiagnostics.ReservedTupleElementName, element, null, new NameValue(name));

            // Drop the reserved name so it does not collide with the positional field.
            name = null;
        }

        names.Add(name);
    }

    private static bool IsReservedTupleElementName(string name)
    {
        if(!name.StartsWith(PositionalAccessorPrefix, StringComparison.Ordinal)
            || name.Length == PositionalAccessorPrefix.Length)
        {
            return false;
        }

        for(var i = PositionalAccessorPrefix.Length; i < name.Length; i++)
        {
            if(!char.IsAsciiDigit(name[i]))
            {
                return false;
            }
        }

        // Reject a leading zero (e.g., "Item01"), which is not a canonical positional name.
        return name[PositionalAccessorPrefix.Length] != '0';
    }

    public IMistType Resolve(SingleTypeRefNode singleRef, Scope scope)
    {
        if(PackTypePositions.NarrowedElement(singleRef, scope, context.Diagnostics, MarkResolutionFailure) is { } narrowed)
        {
            return Optional(narrowed, singleRef, scope);
        }

        var inner = singleRef switch
        {
            VoidSingleTypeRefSingleTypeRefNode => LookupWellKnown(WellKnownTypes.Void),
            UnknownSingleTypeRefSingleTypeRefNode => UnknownType.Instance,
            PrimitiveSingleTypeRefSingleTypeRefNode { Pure: not null } primitiveRef => PureFunctionReference.Apply(
                ResolveReservedAlias(primitiveRef.PrimitiveType), primitiveRef, context, MarkResolutionFailure),
            PrimitiveSingleTypeRefSingleTypeRefNode primitiveRef => ResolveReservedAlias(primitiveRef.PrimitiveType),
            NamedSingleTypeRefSingleTypeRefNode { Pure: not null } namedRef => PureFunctionReference.Apply(
                ResolveNamed(namedRef.Name, namedRef.TypeArgs, scope, namedRef), namedRef, context, MarkResolutionFailure),
            NamedSingleTypeRefSingleTypeRefNode namedRef => ResolveNamed(namedRef.Name, namedRef.TypeArgs, scope, namedRef),
            NestedGenericSingleTypeRefSingleTypeRefNode nestedRef => ResolveNestedGeneric(
                nestedRef.Outer, nestedRef.OuterArgs, nestedRef.Nested, nestedRef.TypeArgs, scope, nestedRef, nestedRef.Continuation),
            ParenthesizedTypeRefSingleTypeRefNode parenRef => PackTypePositions.Parenthesized(Resolve(parenRef.Inner, scope), Interner),
            TupleSingleTypeRefSingleTypeRefNode tupleRef => ResolveTuple(tupleRef, scope),
            FuncSingleTypeRefSingleTypeRefNode { Pure: not null } funcRef => PureFunctionReference.Apply(
                ResolveFunction(funcRef.TypeArgs, scope, funcRef), funcRef, context, MarkResolutionFailure),
            FuncSingleTypeRefSingleTypeRefNode funcRef => ResolveFunction(funcRef.TypeArgs, scope, funcRef),
            ResultlessFuncSingleTypeRefSingleTypeRefNode resultless => ResolveResultlessFunction(resultless.ResultlessFunctionType, scope),
            SpreadSingleTypeRefSingleTypeRefNode spread => ResolveSpread(spread, scope),
            _ => ReportUnsupported(singleRef),
        };

        if(inner is TypeParameter { ProjectedOwnership: OwnershipKind.Borrowed or OwnershipKind.Frozen or OwnershipKind.ReadonlyRef } projected)
        {
            inner = Interner.GetOrCreateQualifiedType(projected, projected.ProjectedOwnership.Value);
        }

        // A sized rank is left to pass: `TArgs[1]` indexes the pack, where `TArgs[]` is an array of it.
        if(GetArrayRank(singleRef) is not SizedArrayRankArrayRankSuffixNode)
        {
            inner = PackPosition.AsSingleType(inner, scope, singleRef, context.Diagnostics, MarkResolutionFailure);
        }

        if(GetArrayRank(singleRef) is { } rank)
        {
            if(PackTypePositions.Indexed(inner, rank, singleRef, context.Diagnostics, MarkResolutionFailure) is { } indexed)
            {
                inner = indexed;
            }
            else
            {
                context.ProgramModel.CompositeApplications.Record(CompositeKind.Array, [inner], singleRef, scope);
                inner = ResolveArrayType(singleRef, inner, scope);
                context.ProgramModel.ConstructorConstraintClosures.RecordSubstitutionTargetComposite(inner, scope);
            }
        }

        return Optional(inner, singleRef, scope);
    }

    private IMistType Optional(IMistType inner, SingleTypeRefNode singleRef, Scope scope)
    {
        if(HasOptionalToken(singleRef) && inner is not ErrorType)
        {
            context.ProgramModel.OptionalApplications.Record(inner, singleRef, scope);
            return WrapOptional(inner);
        }

        return inner;
    }

    private static bool HasOptionalToken(SingleTypeRefNode singleRef)
    {
        return singleRef switch
        {
            PrimitiveSingleTypeRefSingleTypeRefNode primitiveRef => primitiveRef.Optional is not null,
            NamedSingleTypeRefSingleTypeRefNode namedRef => namedRef.Optional is not null,
            NestedGenericSingleTypeRefSingleTypeRefNode nestedRef => nestedRef.Optional is not null,
            FuncSingleTypeRefSingleTypeRefNode funcRef => funcRef.Optional is not null,
            ParenthesizedTypeRefSingleTypeRefNode parenRef => parenRef.Optional is not null,
            _ => false,
        };
    }

    /// <summary>
    /// Desugars the optional suffix: <c>T?</c> IS the union of T with void, one construct with
    /// no type of its own. Applied after the array wrap, so <c>int[]?</c> is an optional array
    /// rather than an array of optionals.
    /// </summary>
    private IMistType WrapOptional(IMistType inner)
    {
        return context.ProgramModel.TypeInterner.GetOrCreateUnionType(
            [inner, LookupWellKnown(WellKnownTypes.Void)]);
    }

    internal IMistType ResolveReservedAlias(PrimitiveTypeNode primitiveType)
    {
        var wellKnown = primitiveType switch
        {
            IntTypePrimitiveTypeNode => WellKnownTypes.Int32,
            UintTypePrimitiveTypeNode => WellKnownTypes.UInt32,
            LongTypePrimitiveTypeNode => WellKnownTypes.Int64,
            UlongTypePrimitiveTypeNode => WellKnownTypes.UInt64,
            ShortTypePrimitiveTypeNode => WellKnownTypes.Int16,
            UshortTypePrimitiveTypeNode => WellKnownTypes.UInt16,
            ByteTypePrimitiveTypeNode => WellKnownTypes.Byte,
            SbyteTypePrimitiveTypeNode => WellKnownTypes.SByte,
            FloatTypePrimitiveTypeNode => WellKnownTypes.Single,
            DoubleTypePrimitiveTypeNode => WellKnownTypes.Double,
            DecimalTypePrimitiveTypeNode => WellKnownTypes.Decimal,
            BoolTypePrimitiveTypeNode => WellKnownTypes.Boolean,
            CharTypePrimitiveTypeNode => WellKnownTypes.Char,
            StringTypePrimitiveTypeNode => WellKnownTypes.String,
            RegexTypePrimitiveTypeNode => WellKnownTypes.Regex,
            _ => null,
        };

        if(wellKnown is null)
        {
            return ErrorType.Instance;
        }

        return LookupWellKnown(wellKnown);
    }

    public IMistType LookupWellKnown(WellKnownType wellKnown)
    {
        return context.ProgramModel.FindType(wellKnown.Namespace, wellKnown.Name) ?? ErrorType.Instance;
    }

    internal IMistType ResolveNamed(
        QualifiedIdentifierNode name, TypeArgumentListNode? typeArguments, Scope scope, Storm.Runtime.SyntaxNode node)
    {
        // Carries no arity marker: each lookup below adds its own, and a variadic family may be declared at another arity.
        var stem = name.IDENTIFIERs.Length > 0
            ? QualifiedNameHelper.Build(name)
            : name.IDENTIFIER.Lexeme;

        var arity = GetTypeArgumentArity(typeArguments);

        (TypeParameter Receiver, string Slot)? missingSlot = null;
        if(AssociatedReceiver(name, scope) is { } receiver)
        {
            var slotName = name.IDENTIFIERs[0].Lexeme;
            var slot = ResolveAssociatedType(receiver, slotName, arity, typeArguments, scope, node, out var foundName);
            if(slot is not null)
            {
                return slot;
            }

            if(!foundName && receiver.ConstraintsList.Count > 0
                && !receiver.ConstraintsList.Exists(constraint => constraint is TypeConstraint { ConstraintType: ErrorType }))
            {
                missingSlot = (receiver, slotName);
            }
        }

        if(name.IDENTIFIERs.Length > 0 && TryResolveDottedType(stem, typeArguments, arity, scope, node) is { } nested)
        {
            return nested;
        }

        var baseType = ResolveGenericDefinition(stem, typeArguments, scope, node, missingSlot);

        if(baseType is ErrorType)
        {
            return ErrorType.Instance;
        }

        if(arity == 0 && baseType.FullyQualifiedName == WellKnownTypes.Func.FullyQualifiedName)
        {
            ReportResolutionFailure(ProgramModelDiagnostics.FunctionTypeNeedsAResult, node, null);
            return ErrorType.Instance;
        }

        if(baseType is TypeAlias alias)
        {
            return ExpandAlias(alias, typeArguments, scope, node);
        }

        // A variadic family is constructed even when NONE are written, since absorbing nothing is a
        // binding like any other -- a bare `Action` is Action<[]>, not an unconstructed definition.
        var written = typeArguments is { } typeArgList
            ? ResolveTypeArguments(typeArgList, scope, baseType)
            : [];

        if(typeArguments is not null || Absorbs(baseType))
        {
            var typeArgs = BindPack(baseType, written, node);

            if(AsFunctionType(baseType, typeArgs) is FunctionType functionType)
            {
                context.ProgramModel.CompositeApplications.Record(CompositeKind.Function, [.. functionType.ParameterTypes, functionType.ReturnType], node, scope);
                context.ProgramModel.ConstructorConstraintClosures.RecordSubstitutionTargetComposite(functionType, scope);
                return functionType;
            }

            var enclosing = EnclosingConstruction(baseType, scope);
            context.ProgramModel.ConstructorConstraintClosures.RecordType(baseType, typeArgs, node, enclosing, scope);
            return Construct(baseType, typeArgs, scope, enclosing);
        }

        return EnclosingConstruction(baseType, scope, stem) is { } enclosingType
            ? Construct(baseType, [], scope, enclosingType)
            : baseType;
    }

    public IMistType Construct(IMistType definition, IReadOnlyList<IMistType> typeArguments, Scope scope)
    {
        return Construct(definition, typeArguments, scope, EnclosingConstruction(definition, scope));
    }

    public IMistType Construct(
        IMistType definition, IReadOnlyList<IMistType> typeArguments, Scope scope, ConstructedType? enclosing)
    {
        var interner = context.ProgramModel.TypeInterner;

        return CloneRenaming.Rename(scope, definition, typeArguments, interner)
            ?? interner.GetOrCreateConstructedType(definition, typeArguments, enclosing);
    }

    /// <summary>
    /// Carries the arguments of the source's lexical parent into a clone, and a construction's into its body bound for a
    /// conversion, including through any constructed base the lookup crossed. Ordinary lexical definitions stay open, and so
    /// does a clone <paramref name="written"/> as its source: the name is the clone itself, declared where the newtype is.
    /// </summary>
    public ConstructedType? EnclosingConstruction(IMistType definition, Scope scope, string? written = null)
    {
        if(definition is not DeclaredType { DeclaringType: { } declaring } nested)
        {
            return null;
        }

        TypeSubstitution? closing = null;
        TypeSubstitution? lexical = null;
        for(var current = scope; current is not null; current = current.Parent)
        {
            if(current is ConstructionScope closed)
            {
                closing = TypeSubstitution.ForReceiver(closed.Construction);
            }
            else if(current is CloneScope clone)
            {
                lexical = ReferenceEquals(definition, clone.Clone) && written == clone.Source.Name ? null
                    : TypeSubstitution.ForReceiver(clone.Enclosing)
                        .Extend(TypeSubstitution.ForParameters(clone.Source.TypeParametersList, clone.Arguments ?? []));
                break;
            }
        }

        var found = scope.Lookup(new LookupRequest(nested.Name, MemberVisibility.None, null) { ResolveBase = ResolveBase }) as TypeResult;
        var path = found is not null && ReferenceEquals(found.Type, nested) ? found.BaseConstructions : null;
        var interner = context.ProgramModel.TypeInterner;

        var enclosing = (lexical ?? closing ?? TypeSubstitution.Empty).ThroughPath(path, interner).EnclosingInstantiation(declaring, interner);

        return lexical is not null && closing is not null && enclosing is not null ? (ConstructedType)closing.Apply(enclosing, interner) : enclosing;
    }

    public IMistType? FindGenericDefinition(string stem, int arity, Scope scope)
    {
        stem = ClrCallableNames.StandardFamily(stem, arity) ?? stem;
        var lookupName = arity > 0 ? BuildArityName(stem, arity) : stem;

        return TryLookupType(lookupName, scope) ?? FindByArity(lookupName, stem, arity, scope);
    }

    /// <summary>
    /// The definition a generic reference names, whether its arity matches a declaration's slot
    /// count or is absorbed by a pack. Shared so that every place naming a generic type agrees --
    /// a type reference, an alias expansion and a `new` all reach a variadic family the same way.
    /// </summary>
    public IMistType ResolveGenericDefinition(
        string stem, TypeArgumentListNode? typeArguments, Scope scope, Storm.Runtime.SyntaxNode locationNode,
        (TypeParameter Receiver, string Slot)? missingSlot = null, QualifiedIdentifierNode? unresolvedName = null)
    {
        var arity = GetTypeArgumentArity(typeArguments);
        var writtenStem = stem;
        stem = ClrCallableNames.StandardFamily(stem, arity) ?? stem;
        var lookupName = arity > 0 ? BuildArityName(stem, arity) : stem;

        if(FindByArity(lookupName, stem, arity, scope) is { } absorbing)
        {
            context.ProgramModel.TypeNamings.Record(absorbing, scope, locationNode);
            return absorbing;
        }

        return ResolveNamedType(lookupName, scope, locationNode, writtenStem, typeArguments, missingSlot, unresolvedName);
    }

    /// <summary>
    /// The declaration a flat argument list is for, when the exact arity does not name one. Probes
    /// the slot counts a pack could absorb the difference into -- a family with S slots accepts any
    /// count from S-1 upward -- and accepts only a declaration that actually has a pack, so an
    /// ordinary arity mismatch still fails as one.
    /// </summary>
    private IMistType? FindByArity(string lookupName, string stem, int arity, Scope scope)
    {
        if(TryLookupType(lookupName, scope) is not null)
        {
            return null;
        }

        for(var slots = 1; slots <= Math.Max(arity + 1, WidestVariadicFamily); slots++)
        {
            if(TryLookupType(BuildArityName(stem, slots), scope) is { } candidate
                && Absorbs(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// The abstract a with block or a qualified member names, and the arguments it closes it with, which are null where
    /// the abstract takes none.
    /// </summary>
    public (IMistType Definition, IReadOnlyList<IMistType>? Arguments) ResolveAbstract(
        string name, TypeArgumentListNode? typeArguments, Scope scope, Storm.Runtime.SyntaxNode node)
    {
        var arity = GetTypeArgumentArity(typeArguments);
        var lookupName = arity > 0 ? BuildArityName(name, arity) : name;
        var absorbing = FindByArity(lookupName, name, arity, scope);
        if(absorbing is not null)
        {
            context.ProgramModel.TypeNamings.Record(absorbing, scope, node);
        }

        var definition = absorbing ?? ResolveNamedType(lookupName, scope, node);
        var written = typeArguments is null ? [] : ResolveTypeArguments(typeArguments, scope, definition);
        return (definition, typeArguments is null && absorbing is null ? null : Absorbs(definition) ? BindPack(definition, written, node) : written);
    }

    public static bool Absorbs(IMistType type)
    {
        return type is IHasTypeParameters generic
            && PackBinding.AbsorbingSlot(generic.TypeParametersList) is not null;
    }

    private IMistType? TryLookupType(string name, Scope scope)
    {
        return scope.Lookup(new LookupRequest(name, MemberVisibility.None, null) { ResolveBase = ResolveBase }) is TypeResult found
            ? found.Type
            : null;
    }

    /// <summary>
    /// A construction of <c>Standard.Func</c> collapsed into the structural function type it means.
    /// Null for anything else.
    /// <para>
    /// The only place the two spellings can meet: Func is nominal and <c>func</c> is structural, and
    /// only the structural type gives a lambda its parameter types and lets a value be invoked as a
    /// function. Collapsing needs the pack already bound.
    /// </para>
    /// </summary>
    public IMistType? AsFunctionType(IMistType definition, IReadOnlyList<IMistType> typeArgs)
    {
        if(definition.FullyQualifiedName != WellKnownTypes.Func.FullyQualifiedName
            || typeArgs is not [LiftedType { Value: TypePackValue pack }, { } returnType])
        {
            return null;
        }

        return context.ProgramModel.TypeInterner.GetOrCreateFunctionType([.. pack.Elements], returnType);
    }

    public IReadOnlyList<IMistType> BindPack(
        IMistType baseType, IReadOnlyList<IMistType> typeArgs, Storm.Runtime.SyntaxNode locationNode)
    {
        if(baseType is not IHasTypeParameters generic
            || PackBinding.AbsorbingSlot(generic.TypeParametersList) is not { } absorbing)
        {
            return typeArgs;
        }

        var parameters = generic.TypeParametersList;
        var domain = parameters[absorbing].Domain
            ?? ConstructArray(LookupWellKnown(WellKnownTypes.Type), length: null);

        if(PackBinding.Bind(
            parameters, typeArgs, absorbing, context.ProgramModel.TypeInterner, domain) is { } bound)
        {
            return bound;
        }

        ReportResolutionFailure(ProgramModelDiagnostics.TooFewTypeArgumentsForPack, locationNode, null, DiagnosticSnapshot.Type(baseType, MistType.StripArity(baseType.Name)), new QuantityValue(parameters.Count - 1), new QuantityValue(typeArgs.Count));

        return typeArgs;
    }

    internal IMistType ExpandAlias(
        TypeAlias alias, TypeArgumentListNode? typeArguments, Scope scope, Storm.Runtime.SyntaxNode node)
    {
        // Bound before substituting, exactly as a class's arguments are: an alias declaring a pack
        // has the same gap between its slot count and a flat use site, and substituting by ordinal
        // across that gap silently drops the surplus.
        var typeArgs = typeArguments is { } typeArgList
            ? BindPack(alias, ResolveTypeArguments(typeArgList, scope, alias), node)
            : Absorbs(alias) ? BindPack(alias, [], node) : null;

        return ExpandAlias(alias, typeArgs, node, scope);
    }

    /// <summary>
    /// A type alias is transparent: a use names the aliased type, never the alias. Expanding
    /// here, at resolution, is what makes the Optional alias over int and <c>int?</c> reach the
    /// same interned union, so every later phase sees one type. An alias whose own target is
    /// not resolved yet -- an alias naming another alias, ahead of it in the Phase 2a pass --
    /// is completed on demand through <see cref="AliasTarget"/>, so an expansion never
    /// returns another alias: a chain bottoms out and a cycle resolves to an error type.
    /// </summary>
    internal IMistType ExpandAlias(TypeAlias alias, IReadOnlyList<IMistType>? typeArgs, Storm.Runtime.SyntaxNode? node = null)
    {
        return ExpandAlias(alias, typeArgs, node, boundIn: null);
    }

    internal IMistType ExpandAlias(
        TypeAlias alias, IReadOnlyList<IMistType>? typeArgs, Storm.Runtime.SyntaxNode? node, Scope? boundIn,
        bool isQualifier = false)
    {
        var enclosing = boundIn is null ? null : EnclosingConstruction(alias, boundIn);
        return ExpandAlias(alias, typeArgs, node, boundIn, isQualifier, enclosing);
    }

    private IMistType ExpandAlias(
        TypeAlias alias, IReadOnlyList<IMistType>? typeArgs, Storm.Runtime.SyntaxNode? node, Scope? boundIn,
        bool isQualifier, ConstructedType? enclosing)
    {
        var target = alias.AliasedType ?? WithSlotValues(null, () => AliasTarget?.Invoke(alias));

        if(alias.IsFailed)
        {
            MarkResolutionFailure();
        }

        if(target is not { } aliased)
        {
            return alias;
        }

        var substitution = TypeSubstitution.ForReceiver(enclosing).Extend(TypeSubstitution.ForParameters(alias.TypeParametersList, typeArgs ?? []));

        if(node is not null)
        {
            context.ProgramModel.ConstructorConstraintClosures.RecordType(alias, typeArgs ?? [], node, enclosing, boundIn, isQualifier);

            if(substitution.Bindings.Count > 0)
            {
                context.ProgramModel.CompositeApplications.RecordClosing(aliased, substitution.Bindings, node, boundIn);
            }
        }

        return substitution.Apply(aliased, context.ProgramModel.TypeInterner);
    }
}