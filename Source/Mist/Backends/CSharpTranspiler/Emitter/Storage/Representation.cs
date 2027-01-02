using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.Backends.CSharpTranspiler.Emitter.Waits;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Storage;

internal sealed record Representation(
    AnalyzedProgram Analysis,
    ImmutableDictionary<IMistType, CsType> Types,
    ImmutableDictionary<IMistType, OptionalStorage> Optionals,
    ImmutableDictionary<MethodKey, CsSignature> Signatures,
    ImmutableDictionary<IMistType, FunctionStorage> Functions,
    ImmutableDictionary<IMistType, TypeLayout> Layouts)
{
    public ImmutableDictionary<IMistType, CarrierLayout> Carriers { get; init; } = ImmutableDictionary<IMistType, CarrierLayout>.Empty;

    public ImmutableDictionary<Field, string> Transfers { get; init; } = ImmutableDictionary<Field, string>.Empty;

    public CsNamed Context { get; init; } = new("", ClosingNames.Context);

    public CsNamed Text { get; init; } = new("", ClosingNames.Text);

    public CsNamed Capabilities { get; init; } = new("", "MistRuntime");

    public CsNamed Patterns { get; init; } = new("", ClosingNames.Patterns);

    public ImmutableDictionary<CsNamed, CsNamed> Stores { get; init; } = ImmutableDictionary<CsNamed, CsNamed>.Empty;

    public FunctionStorage? Function(IMistType type)
    {
        return Functions.GetValueOrDefault(TypeClasses.Unaliased(type));
    }

    public static CsType Stored(CsType type)
    {
        return type is CsVoid ? new CsNamed("System", "ValueTuple") : type;
    }

    public static Held Holds(IMistType type)
    {
        return TypeClasses.Declaration(TypeClasses.Payload(type) ?? type) switch
        {
            _ when TypeClasses.SpanElement(type) is not null || SuppliedTypes.ArrayCursor(type) => Held.OnStackOnly,
            QualifiedType qualified => Holds(qualified.ReferentType),
            UnionType or ITupleType => Held.ByValue,
            StructType { Modifiers.IsRef: true } => Held.OnStackOnly,
            StructType or EnumType => Held.ByValue,
            Newtype => throw new UnsupportedConstructException($"how a value of {type.Name} is held"),
            _ => TypeClasses.IsPrimitive(type) && !TypeClasses.Is(type, WellKnownTypes.String) ? Held.ByValue : Held.ByReference,
        };
    }

    internal static bool CompletesSynchronously(MethodKey key)
    {
        var method = key.Declaration;
        return !method.Modifiers.IsAsync && (method is Constructor or MemberBody { Origin: Property }
            || (!method.Modifiers.IsStatic && method.DeclaringBlock is null && Holds(key.Owner) == Held.ByValue));
    }

    public static Representation Choose(AnalyzedProgram analysis, Func<Method, bool>? readOnly = null)
    {
        var program = analysis.Program;
        var addressable = program.Declarations.SelectMany(type => type.Members)
            .SelectMany(member => DeclarationAccess.Places(member.Body.Block)).OfType<PayloadPlace>()
            .Select(place => TypeClasses.Unaliased(place.Type)).ToHashSet(ClosingComparison.Storage);
        var types = new Dictionary<IMistType, CsType>(ClosingComparison.Storage);
        var optionals = new Dictionary<IMistType, OptionalStorage>(ClosingComparison.Storage);
        var carriers = new Dictionary<IMistType, CarrierLayout>(ClosingComparison.Storage);
        var functions = new Dictionary<IMistType, FunctionStorage>(ClosingComparison.Storage);
        var closingNames = new ClosingNames(program);
        var ordered = program.Declarations.OrderBy(item => ClosingNames.Describe(item.Type), StringComparer.Ordinal)
            .ThenBy(item => item.Type.FullyQualifiedName, StringComparer.Ordinal).ToArray();
        var hosts = new Dictionary<IMistType, CsNamed>(ClosingComparison.Copy);
        var declarations = ordered.ToDictionary(item => item.Type, ClosingComparison.Copy);
        CsNamed declare(ClosedType item)
        {
            if(types.TryGetValue(item.Type, out var allocated))
            {
                return (CsNamed)allocated;
            }

            var parent = item.Enclosing is { } enclosing ? declare(declarations[enclosing]) : null;
            var name = closingNames.Declaration(item, program.Entry, parent);
            types.Add(item.Type, name);
            return name;
        }

        foreach(var item in ordered)
        {
            if(item.Companion)
            {
                hosts.Add(item.Type, closingNames.Declaration(item, program.Entry));
            }
            else
            {
                _ = declare(item);
            }
        }

        FunctionStorage functionOf(FunctionType function, Func<IMistType, CsType> represent)
        {
            var waits = analysis.WaitingFunctions.Contains(function);
            return !waits && function.ClrDelegateType is { } nominal and not (ErrorType or NotProjectedType)
                ? new FunctionStorage(represent(nominal), false)
                : FunctionStorage.Choose([.. function.ParameterTypes.Select(represent).Select(Stored)], represent(function.ReturnType), waits, function, program);
        }

        CsType typeOf(IMistType type)
        {
            if(types.TryGetValue(type, out var known))
            {
                return known;
            }

            var value = TypeClasses.Unaliased(type);
            if(TypeClasses.Payload(value) is { } payload)
            {
                if(!optionals.TryGetValue(value, out var storage))
                {
                    storage = OptionalStorage.Choose(payload, typeOf(payload), addressable.Contains(TypeClasses.Unaliased(payload)));
                    optionals.Add(value, storage);
                }

                types.Add(type, storage.Type);
                return storage.Type;
            }

            if(ReferenceEquals(type, value) && CarrierLayout.Choose(type, closingNames) is { } carrier)
            {
                carriers.Add(type, carrier);
                types.Add(type, carrier.Type);
                return carrier.Type;
            }

            if(value is FunctionType function)
            {
                if(!functions.TryGetValue(value, out var shape))
                {
                    shape = functionOf(function, typeOf);
                    functions.Add(value, shape);
                }

                types.Add(type, shape.Type);
                return shape.Type;
            }

            var result = ReferenceEquals(value, type) ? ChooseType(value, typeOf) : typeOf(value);
            types.Add(type, result);
            return result;
        }

        CsType signatureType(IMistType type)
        {
            var value = TypeClasses.Unaliased(type);
            if(TypeClasses.Payload(value) is { } payload)
            {
                return OptionalStorage.Choose(payload, signatureType(payload), addressable.Contains(TypeClasses.Unaliased(payload))).Signature;
            }

            if(value is QualifiedType qualified)
            {
                return signatureType(qualified.ReferentType);
            }

            var storage = typeOf(value);
            if(value is FunctionType function)
            {
                return functionOf(function, signatureType).Type;
            }

            return storage is CsArray or CsConstructed or CsNested && !declarations.ContainsKey(value)
                ? ChooseType(value, signatureType) : storage;
        }

        bool yields(IMistType type)
        {
            var value = TypeClasses.Unaliased(type);
            return analysis.WaitingFunctions.Contains(value) || ((TypeClasses.SequenceElement(value) ?? TypeClasses.Payload(value)) is { } part && yields(part));
        }

        foreach(var item in program.Declarations)
        {
            if(SharedDefinition(item, types) is { } generic)
            {
                types[item.Type] = generic;
            }
        }

        foreach(var supplied in program.Supplied)
        {
            if(yields(supplied.Result) || supplied.Parameters.Any(type => yields(type) && TypeClasses.Unaliased(type) is not FunctionType))
            {
                throw new UnsupportedConstructException($"a function value that waits handed to supplied code ({supplied.Key.Declaration.Name})");
            }
        }

        foreach(var type in program.Types.OrderBy(ClosingNames.Describe, StringComparer.Ordinal).ThenBy(type => type.FullyQualifiedName, StringComparer.Ordinal))
        {
            _ = typeOf(type);
        }

        CsNamed? exchanges = null;
        var instances = ordered.Where(item => item.InstantiatedView).ToDictionary(item => item.Type,
            item => closingNames.Claim(item.Declaration.NamespaceName, ClosingNames.Describe(item.Type) + "__Instance"), ClosingComparison.Copy);
        var stores = ordered.Where(item => item.Fields.Any(field => field.Declaration.Modifiers.IsStatic) && ValueClosings.Fields(item.Type).Any())
            .Select(item => (CsNamed)types[item.Type])
            .ToImmutableDictionary(owner => owner, owner => closingNames.Claim(owner.Namespace, owner.Name + "__Storage") with { Parent = owner.Parent });
        var access = new DeclarationAccess(program);
        var nativeSlots = SignatureNullability.Slots(program);
        var methods = program.Declarations.SelectMany(type => type.Members.Select(member => member.Signature)
            .Concat(type.Bodyless.Select(item => item.Signature))).Concat(program.Supplied);
        var signatures = methods.ToImmutableDictionary(signature => signature.Key, signature =>
        {
            var key = signature.Key;
            var method = key.Declaration;
            var external = signature.Supplied;
            var extension = !external && method is not MemberBody && ProgramFacts.ExtensionReceiver(method) is not null && key.Retained.IsEmpty;
            var name = external || extension ? method.Name : method.Name.Split('<')[0];
            var waits = analysis.Waiting.Contains(key) || method is { Modifiers.IsAsync: true, Body: not null };
            var blocks = waits && CompletesSynchronously(key);
            waits &= !blocks;
            var emitsSignature = !external || TypeClasses.NativeContract(key.Owner);
            var result = emitsSignature ? signatureType(signature.Result) : typeOf(signature.Result);
            var fills = nativeSlots[key];
            CsType parameter(IMistType type, int index)
            {
                return emitsSignature ? SignatureNullability.Parameter(type, Stored(signatureType(type)), index, method, fills) : Stored(typeOf(type));
            }

            var companion = external ? null : hosts.GetValueOrDefault(key.Owner);
            var owner = (method is Constructor || method.Modifiers.IsStatic) && instances.TryGetValue(key.Owner, out var concrete)
                ? concrete : companion ?? typeOf(key.Owner);
            var exchange = external && SuppliedTypes.NeedsExchangeBridge(key);
            if(exchange)
            {
                owner = exchanges ??= closingNames.Claim("", "Exchanges");
            }

            var instance = companion is not null && !method.Modifiers.IsStatic;
            var projected = TypeClasses.Declaration(key.Owner) is AbstractType || !external;
            var target = new CsSignature(owner, name,
                method is Constructor ? null : waits && !method.Modifiers.IsAsync ? TaskStorage.Of(result).Type : result,
                companion is not null || method.Modifiers.IsStatic || method.DeclaringBlock is not null,
                [.. instance ? new[] { typeOf(key.Owner) } : [], .. signature.Parameters.Select(parameter)], waits, method.Modifiers.IsRef, method.Modifiers.ReturnsReadonlyRef)
            {
                Access = external ? method.Modifiers.Accessibility : access.Method(signature),
                Readonly = !external && SignatureModifiers.ReadonlyReceiver(key, readOnly),
                Extension = extension,
                Params = !external && SignatureModifiers.Collection(signature),
                External = external,
                ExchangeBridge = exchange,
                Blocks = blocks,
                LentParts = projected ? [.. method.ParametersList.Select((parameter, index) =>
                    ProgramFacts.LentParts(parameter, signature.Parameters[index]).Select(typeOf).ToImmutableArray())] : [],
                Passing = projected ? [.. method.ParametersList.Select((parameter, index) =>
                    ProgramFacts.Passing(parameter, signature.Parameters[index]))] : [],
                Attributes = external ? [] : CsAttribute.Project(method.DeclaredAttributesList, typeOf),
                TypeArguments = external && !exchange ? [.. key.Arguments.Select(typeOf).Select(Stored)] : [],
            };
            var adaptation = CallAdaptations.Choose(key, target);
            return adaptation == CallAdaptation.Direct ? target : target with { Adaptation = adaptation };
        });

        var operators = program.Declarations.ToDictionary(type => type.Type,
            type => OperatorLayout.Choose(type, signatures), ClosingComparison.Copy);
        var outsideConstructors = program.Declarations.SelectMany(type => type.Members)
            .Where(member => member.Signature.Key.Declaration is not Constructor)
            .SelectMany(member => member.Body.References.Calls).ToHashSet();
        var accessors = program.Declarations.ToDictionary(type => type.Type,
            type => AccessorLayout.Choose(type, signatures, typeOf, outsideConstructors), ClosingComparison.Copy);
        signatures = MemberSurface.Bind(program, signatures, accessors, operators);
        signatures = MemberNames.Assign(program, signatures, operators);
        var slots = program.Declarations.SelectMany(type => type.Signatures).Select(item => item.Signature.Key)
            .OrderBy(key => key.DeclarationOrder).ToLookup(key => key.Owner, ClosingComparison.Copy);
        var (constructors, conversions) = StorageConstructor.Choose(program, signatures, signatureType);
        var layouts = program.Declarations.ToImmutableDictionary(type => type.Type,
            type =>
            {
                var layout = TypeLayout.Choose(type, typeOf, signatures, slots) with
                {
                    Access = type.Members.Any(member => signatures[member.Signature.Key] is { Extension: true, Access: Accessibility.Public })
                        ? Accessibility.Public : DeclarationAccess.Type(type),
                    Readonly = TypeLayout.ReadonlyType(type.Declaration),
                    Accessors = accessors[type.Type],
                    Operators = operators[type.Type],
                    Fields = type.Fields.ToImmutableDictionary(field => field.Declaration, field => access.Storage(type, field, Stored(signatureType(field.Type)))),
                    Constructors = [.. constructors[type.Type]],
                    Conversions = [.. conversions[type.Type]],
                    Instance = instances.GetValueOrDefault(type.Type),
                };
                return typeOf(type.Type) is CsNamed && type.Declaration is ClassType declaration
                    && type.Members.Any(member => member.Signature.Key.Declaration.IsDerivedClone)
                    ? layout with
                    {
                        CloneOverride = CloneSlot.Overrides(type.Table, signatures.ContainsKey),
                        CloneVirtual = !declaration.Modifiers.IsSealed,
                    }
                    : layout;
            }, ClosingComparison.Copy);
        var views = program.Declarations.Where(view => view.IsView).Select(view =>
        {
            var layout = layouts[view.Type];
            var implementations = program.Declarations.Where(item => ViewFieldLayout.Supplies(item, view)).Select(item => layouts[item.Type]);
            return KeyValuePair.Create(view.Type, layout with
            {
                ViewFields = ViewFieldLayout.Choose(view, implementations, layout, types[view.Type], typeOf),
            });
        });
        return new Representation(analysis, types.ToImmutableDictionary(types.Comparer), optionals.ToImmutableDictionary(optionals.Comparer), signatures,
            functions.ToImmutableDictionary(functions.Comparer), layouts.SetItems(views))
        {
            Transfers = access.Transfers,
            Carriers = carriers.ToImmutableDictionary(carriers.Comparer),
            Context = closingNames.Claim("", ClosingNames.Context),
            Text = closingNames.Claim("", ClosingNames.Text),
            Capabilities = closingNames.Claim("", "MistRuntime"),
            Patterns = closingNames.Claim("", ClosingNames.Patterns),
            Stores = stores,
        };
    }

    internal static bool SameParameters(ImmutableArray<CsType> left, ImmutableArray<CsType> right)
    {
        return left.Length == right.Length && left.Zip(right).All(pair => SameType(pair.First, pair.Second));
    }

    internal static bool SameType(CsType left, CsType right)
    {
        left = left.RuntimeType;
        right = right.RuntimeType;
        return (left, right) switch
        {
            (CsConstructed a, CsConstructed b) => a.Definition == b.Definition && SameParameters(a.Arguments, b.Arguments),
            (CsNested a, CsNested b) => a.Name == b.Name && SameType(a.Owner, b.Owner) && SameParameters(a.Arguments, b.Arguments),
            (CsArray a, CsArray b) => SameType(a.Element, b.Element),
            _ => left == right,
        };
    }

    internal static CsConstructed? SharedDefinition(ClosedType item, IReadOnlyDictionary<IMistType, CsType> names)
    {
        // An empty class needs no specialized members, so its CLR type can retain the observable generic identity.
        if(item.Type is not ConstructedType { TypeArguments.Count: > 0 } construction
            || item.Declaration is not ClassType { DeclaringType: null, BaseType: null, Modifiers.IsStatic: false, DeclaredAttributesList.Count: 0 } declaration
            || item.Declaration.NestedTypes.Any() || item.IsView || !item.Views.IsEmpty || !item.Fields.IsEmpty || !item.Members.IsEmpty || !item.Signatures.IsEmpty || !item.Table.Contracts.IsEmpty
            || declaration.TypeParametersList.Count != construction.TypeArguments.Count
            || declaration.TypeParametersList.Exists(parameter => parameter.ConstraintsList.Count > 0)
            || !construction.TypeArguments.All(argument => argument is ClassType or StructType { Modifiers.IsRef: false } && names.ContainsKey(argument)))
        {
            return null;
        }

        var definition = new CsNamed(declaration.NamespaceName, declaration.Name.Split('<')[0]);
        return new CsConstructed(definition, [.. construction.TypeArguments.Select(argument => names[argument])]);
    }

    private static CsType ChooseType(IMistType type, Func<IMistType, CsType> represent)
    {
        if(OptionalUnion.IsVoid(type))
        {
            return new CsVoid();
        }

        if(type is UnknownType)
        {
            return new CsNamed("System", "Object");
        }

        if(type is AnonymousType anonymous)
        {
            return new CsAnonymous([.. anonymous.MemberNames]);
        }

        if(type is ITupleType tuple)
        {
            return TupleStorage.Of([.. tuple.ElementTypes.Select(represent).Select(Stored)]);
        }

        if(TypeClasses.SpanElement(type) is { } item)
        {
            var readOnly = TypeClasses.Declaration(type).FullyQualifiedName == WellKnownTypes.ReadOnlySpan.FullyQualifiedName;
            return new CsConstructed(new CsNamed("System", readOnly ? "ReadOnlySpan" : "Span"), [represent(item)]);
        }

        if(TypeClasses.ArrayElement(type) is { } element)
        {
            return new CsArray(Stored(represent(element)));
        }

        if(type is QualifiedType qualified)
        {
            return represent(qualified.ReferentType);
        }

        if(TypeClasses.Awaited(type) is { } awaited)
        {
            return TaskStorage.Of(represent(awaited)).Type;
        }

        if(type is EnumType { Assembly.Kind: MistAssemblyKind.Ambient, DeclaringType: null } enumeration)
        {
            return new CsNamed(enumeration.NamespaceName, enumeration.Name);
        }

        if(type is ConstructedType constructed)
        {
            return SuppliedTypes.Closed(constructed, represent);
        }

        if(type is MemberType { Assembly.Kind: MistAssemblyKind.Ambient, DeclaringType: null, TypeParametersList.Count: 0 } supplied)
        {
            return new CsNamed(supplied.NamespaceName, supplied.Name);
        }

        if(SuppliedTypes.Nested(type, represent) is { } nested)
        {
            return nested;
        }

        if(ClrSpelling.MetadataName(type) is { } metadata && !metadata.Contains('`'))
        {
            var separator = metadata.LastIndexOf('.');
            return new CsNamed(metadata[..separator], metadata[(separator + 1)..]);
        }

        throw new UnsupportedConstructException($"representation of {type.FullyQualifiedName}");
    }
}