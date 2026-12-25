using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// How one factory serves every instantiation of a generic class or struct. C# emits the generic type
/// once, and its <c>default(T)</c> is a null where Mist's zero of a string or a class is not, so each type
/// parameter whose zero the default needs (<see cref="Defaultability.ZeroNeeded"/>) becomes a factory
/// parameter the use fills from its argument, or leaves null where the argument has no default to pass.
/// <see cref="DefaultConstraintWitness"/> lowers <c>where T : default</c> the same way, under the same
/// names.
/// </summary>
internal static partial class DefaultWitnesses
{
    [ThreadStatic]
    private static HashSet<TypeParameter>? witnessed;

    public static IReadOnlyList<TypeParameter> Of(ConcreteType declaration)
    {
        return Defaultability.ZeroNeeded(declaration).Concat(Stored(declaration))
            .DistinctBy(DefaultConstraintWitness.Name).ToList();
    }

    public static IReadOnlyList<TypeParameter> Stored(ConcreteType declaration)
    {
        return HasParametersInScope(declaration) ? new StorageDemand().Of(declaration) : [];
    }

    private static bool HasParametersInScope(MemberType declaration)
    {
        return declaration.TypeParametersList.Count > 0
            || (declaration.DeclaringType is MemberType outer && HasParametersInScope(outer));
    }

    private static IEnumerable<TypeParameter> ConstrainedInScope(ConcreteType declaration)
    {
        var enclosing = declaration.DeclaringType is ConcreteType outer ? ConstrainedInScope(outer) : [];
        return enclosing.Concat(declaration.TypeParametersList.Where(DefaultConstraintWitness.Constrains)
            .Where(parameter => !parameter.IsPack || !UnionSpecialization.Specializes(declaration))
            .SelectMany<TypeParameter, TypeParameter>(parameter => parameter.IsPack && (parameter.PackLength ?? MonomorphReference.Width(parameter)) is { } length
                ? Enumerable.Range(0, length).Select(parameter.ElementAt)
                : new[] { parameter }));
    }

    private static bool Encloses(MistType? owner, MemberType declaration)
    {
        return ReferenceEquals(owner, declaration)
            || (declaration.DeclaringType is MemberType enclosing && Encloses(owner, enclosing));
    }

    public static IReadOnlyList<TypeParameter> StaticParameters(Method method)
    {
        return method is { Modifiers.IsStatic: true, DeclaringType: ConcreteType owner } ? Stored(owner) : [];
    }

    public static IReadOnlyList<(IMistType Passed, string Source)> RestatedSources(ConcreteType declaring, ConstructedType closing)
    {
        var substitution = TypeSubstitution.ForReceiver(closing);
        return [.. Stored(declaring)
            .Select(parameter => (TypeNameEmitter.Closed(substitution.Apply(parameter, interner: null)), DefaultConstraintWitness.Name(parameter)))];
    }

    public static string? RestatedSource(IMistType type)
    {
        return type is not TypeParameter
            && TypeParameterReach.Collect(type).Any(parameter => DefaultConstraintWitness.Constrains(parameter) && SlotReach.Default(parameter) is null)
            ? SlotReach.Default(type) : null;
    }

    internal static IEnumerable<TypeParameter> CallInputParameters(Method method, IMistType? receiverType, IReadOnlyList<IMistType> typeArguments)
    {
        var stored = StaticParameters(method) is { Count: > 0 } parameters && MethodOwner(method, receiverType) is { } closed
            ? InputParameters(closed, parameters)
            : [];
        return stored.Concat(method.TypeParametersList.Zip(typeArguments)
            .Where(pair => DefaultConstraintWitness.Constrains(pair.First))
            .SelectMany(pair => TypeParameterReach.Collect(TypeNameEmitter.Closed(pair.Second))));
    }

    internal static IEnumerable<ConstructorInput> CallInputs(Method method, IMistType? receiverType, IReadOnlyList<IMistType> typeArguments)
    {
        var stored = StaticParameters(method) is { Count: > 0 } parameters && MethodOwner(method, receiverType) is { } closed
            ? parameters.Select(parameter => TypeSubstitution.ForReceiver(closed as ConstructedType).Apply(parameter, interner: null))
            : [];
        return stored.Concat(method.TypeParametersList.Zip(typeArguments)
            .Where(pair => DefaultConstraintWitness.Constrains(pair.First)).Select(pair => pair.Second))
            .SelectMany(ConstructorWitnesses.WitnessInputs);
    }

    public static List<string?> MethodArguments(
        Method method, IReadOnlyList<IMistType> typeArguments, IMistType? receiverType, IReadOnlyList<IMistType>? contextKeys = null, bool typed = false,
        TypeSubstitution? defaultClosing = null)
    {
        var closed = MethodOwner(method, receiverType);
        var arguments = (closed is null ? [] : Arguments(StaticParameters(method), closed, typed: typed) ?? [])
            .Select(argument => (string?)argument).ToList();
        var (called, calledParameters) = ExtensionBlockEmitter.CallTypeArguments(method, typeArguments);
        var namesCopy = TypeNameEmitter.SpecializedCallName(called, calledParameters, out _) is not null;
        var declared = method.TypeParametersList.Zip(typeArguments)
            .Where(pair => !namesCopy || SlotRoutes.IsValueRouted(pair.First)).ToList();
        var parameters = declared.ConvertAll(pair => pair.First);
        var fillings = declared.ConvertAll(pair => pair.Second);
        arguments.AddRange(DefaultConstraintWitness.Arguments(parameters, fillings, typed));
        if(closed is not null && ConstructorWitnesses.StaticParameters(method) is { Count: > 0 } factories)
        {
            arguments.AddRange(ConstructorWitnesses.Arguments(factories, closed, typed: typed));
        }

        if(method.DeclaringType?.Assembly.Kind != MistAssemblyKind.Ambient && !method.Modifiers.IsIntrinsic)
        {
            arguments.AddRange(ConstructorWitnesses.Arguments(parameters, fillings, typed, Enclosing(method, closed).Extend(defaultClosing ?? TypeSubstitution.Empty)));
        }

        arguments.AddRange(ContextKeyWitnesses.Arguments(method, contextKeys ?? ContextBinding.TypesOf(method)));
        return arguments;
    }

    /// <summary>
    /// What a call closes the abstract declaring a default on: the closing the binder selected, or the one the receiver
    /// reaches, with the types that fill the abstract's slots.
    /// </summary>
    public static TypeSubstitution? DefaultClosing(Method method, IMistType? receiver, IMistType? selected)
    {
        if(method is not { Body: not null, DeclaringType: AbstractType declaring } || ConstructorWitnesses.Of(method.TypeParametersList).Count == 0
            || (receiver ?? BodyEmitter.EnclosingType) is not { } source)
        {
            return null;
        }

        var held = OptionalUnion.InnerType(source) ?? source;
        return (selected is ConstructedType closing ? TypeSubstitution.ForReceiver(closing) : Ancestry.SubstitutionTo(held, declaring, interner: null))?
            .WithAssociatedTypes(held, method, interner: null);
    }

    private static TypeSubstitution Enclosing(Method method, IMistType? owner)
    {
        var closing = owner as ConstructedType ?? (method.DeclaringType is { } declaring ? BodyEmitter.InheritedOwner(declaring) : null);
        return method.BlockClosing.Extend(TypeSubstitution.ForReceiver(closing));
    }

    private static IMistType? MethodOwner(Method method, IMistType? receiverType)
    {
        return method.DeclaringType is { } owner && receiverType is not null ? UnsafeReach.ClosedOwner(owner, receiverType) : receiverType;
    }

    public static IReadOnlyList<TypeParameter> ConstructionOf(ConcreteType declaration)
    {
        return declaration.Assembly.Kind == MistAssemblyKind.Ambient ? []
            : DefaultSynthesis.NeedsSentinel(declaration) ? Stored(declaration) : Of(declaration);
    }

    public static List<string> FactoryParameters(ConcreteType declaration)
    {
        return Parameters(declaration).Concat(ConstructorWitnesses.Parameters(ConstructorWitnesses.Stored(declaration))).ToList();
    }

    public static List<string> FactoryNames(ConcreteType declaration)
    {
        return Of(declaration).Select(DefaultConstraintWitness.Name).Concat(ConstructorWitnesses.Names(ConstructorWitnesses.Stored(declaration))).ToList();
    }

    public static List<string>? FactoryArguments(ConcreteType declaration, IMistType type)
    {
        return Arguments(declaration, type) is { } defaults
            ? defaults.Concat(ConstructorWitnesses.Arguments(ConstructorWitnesses.RequiredBy(type), type)).ToList()
            : null;
    }

    public static List<string>? ConstructionArguments(ConcreteType declaration, IMistType type, bool typed = false, bool forBase = false)
    {
        return ConstructionDefaults(declaration, type, typed: typed, forBase: forBase) is { } defaults
            ? defaults.Concat(ConstructorWitnesses.Arguments(ConstructorWitnesses.RequiredBy(type), type, typed: typed)).ToList()
            : null;
    }

    public static List<string>? ConstructionDefaults(ConcreteType declaration, IMistType type, string? witnessReceiver = null, bool typed = false, bool forBase = false)
    {
        return Arguments(ConstructionOf(declaration), type, witnessReceiver,
            requireZeroes: !DefaultSynthesis.NeedsSentinel(declaration), typed, forBase);
    }

    public static List<string> CompatibilityArguments(ConcreteType declaration, bool factory)
    {
        // CLR callers supply no semantic witness; a null CLR default cannot satisfy Func<T>'s result contract.
        return (factory ? Of(declaration) : Stored(declaration))
            .Select(CompatibilityArgument)
            .Concat(ConstructorWitnesses.DefaultArguments(ConstructorWitnesses.Stored(declaration))).ToList();
    }

    public static string CompatibilityArgument(IMistType type)
    {
        type = TypeNameEmitter.Closed(type);
        var name = type is TypeParameter parameter ? DependentCarrierNames.Parameter(parameter) : TypeNameEmitter.Emit(type);
        var value = $"default({name})";
        return TypeNameEmitter.IsValueKind(type)
            ? $"() => {value}"
            : $"() => {value} ?? throw new {TypeNames.Of("System.InvalidOperationException")}(\"A semantic default witness is required when the CLR default is null.\")";
    }

    public static string Callable(TypeParameter parameter)
    {
        var witness = BodyEmitter.ReadDefault(parameter);
        return ZeroedFactories.DefaultsPossible && InStaticStorage(parameter) is null
            ? $"({witness} ?? {ZeroedFactories.ReadDefault(DefaultConstraintWitness.DelegateType(parameter))}({CompatibilityArgument(parameter)}))" : witness;
    }

    public static string? InStaticStorage(TypeParameter parameter)
    {
        return ConstructorWitnesses.InNativeScope && parameter is { DeclaringMethod: null, DeclaringType: not null } && SlotReach.Default(parameter) is null
            ? $"({ZeroedFactories.ReadStaticDefault(DefaultConstraintWitness.DelegateType(parameter))}({CompatibilityArgument(parameter)}))" : null;
    }

    public static bool DefaultsInStaticStorage(ConcreteType declaration)
    {
        return ConstructorWitnesses.StaticStorage(declaration).Any(body => BodyEmitter.ReadsStoredDefaults(body, declaration))
            || (declaration is StructType absorbing && StructFlattener.CollectAncestors(absorbing).Any(ancestor => ReadsAbsorbed(ancestor, absorbing)));
    }

    private static bool ReadsAbsorbed(AbsorbedAncestor ancestor, StructType absorbing)
    {
        var bodies = ConstructorWitnesses.StaticStorage(ancestor.Definition).ToList();

        if(bodies.Exists(body => BodyEmitter.ReadsStoredDefaults(body, ancestor.Definition)))
        {
            return true;
        }

        using var closed = TypeEmitter.Substituting(ancestor.Path);
        return bodies.Exists(body => BodyEmitter.ReadsStoredDefaults(body, absorbing));
    }

    public static IEnumerable<FactorySupply> SuppliesStatic(IMistType holder)
    {
        return Supplies(holder).Where(supply => !TypeParameterOccurrences.BearsCapture(supply.Named));
    }

    public static IEnumerable<FactorySupply> Supplies(IMistType holder)
    {
        if(Defaultability.DeclarationOf(holder) is not { } declaration)
        {
            yield break;
        }

        var closing = TypeSubstitution.ForReceiver(holder as ConstructedType);

        foreach(var parameter in Stored(declaration))
        {
            var product = BodyEmitter.Unaliased(TypeNameEmitter.Closed(closing.Apply(parameter, interner: null)));

            if(DefaultSynthesis.Expression(product) is { } value)
            {
                var refusal = $"() => throw new {TypeNames.Of("System.InvalidOperationException")}(\"A zero-filled struct does not say which closing of {TypeNameEmitter.Emit(product)} it defaults.\")";
                yield return new FactorySupply(product, DefaultConstraintWitness.DelegateType(product),
                    TypeParameterOccurrences.BearsCapture(product) ? refusal : $"() => {value}", refusal,
                    DefaultConstraintWitness.Name(parameter), () => $"() => {DefaultSynthesis.Expression(product)}");
            }
        }
    }

    public static List<string> Parameters(ConcreteType declaration)
    {
        return Of(declaration).Select(DefaultConstraintWitness.Parameter).ToList();
    }

    public static IDisposable Witnessing(ConcreteType declaration)
    {
        return Witnessing(Of(declaration));
    }

    public static IDisposable UsingStored(ConcreteType declaration)
    {
        return Witnessing(Stored(declaration));
    }

    public static IDisposable? UsingStored(Method method, IMistType? receiver)
    {
        var declaration = method.Modifiers.IsStatic ? method.DeclaringType : receiver;
        return method is not Constructor { Modifiers.IsStatic: true } && declaration is ConcreteType concrete
            ? UsingStored(concrete)
            : null;
    }

    private static IDisposable Witnessing(IReadOnlyList<TypeParameter> parameters)
    {
        var enclosing = witnessed;
        witnessed = new HashSet<TypeParameter>(parameters, ReferenceEqualityComparer.Instance);
        return new Scope(enclosing);
    }

    public static bool IsWitnessed(TypeParameter parameter)
    {
        return DefaultConstraintWitness.Constrains(parameter) || witnessed?.Contains(TypeParameterReach.Written(parameter)) == true;
    }

    public static IMistType Unfilled(IMistType closed)
    {
        return UnionSpecialization.FilledFromSite(closed).FirstOrDefault(IsWitnessed) ?? closed;
    }

    /// <summary>
    /// The default a copy reads where its argument has none of its own: the witness the generic reads for the parameter.
    /// </summary>
    public static string? CopiedDefault(IMistType closed)
    {
        return closed is not TypeParameter && witnessed?.FirstOrDefault(parameter => ConversionRelation.IsIdentity(TypeNameEmitter.Closed(parameter), closed)) is { } copied
            ? $"{Callable(copied)}()" : null;
    }

    public static List<string>? Arguments(ConcreteType declaration, IMistType type)
    {
        return Arguments(Of(declaration), type, requireZeroes: true);
    }

    public static List<string>? Arguments(
        IReadOnlyList<TypeParameter> parameters, IMistType type, string? witnessReceiver = null, bool requireZeroes = false, bool typed = false, bool forBase = false)
    {
        var substitution = TypeSubstitution.ForReceiver(type as ConstructedType);
        var arguments = new List<string>();

        foreach(var (parameter, product) in Products(parameters, substitution))
        {
            var argument = Argument(product, witnessReceiver);
            if(argument is null)
            {
                var zeroes = requireZeroes && Defaultability.DeclarationOf(type) is { } declaration && Defaultability.ZeroNeeded(declaration).Contains(parameter);
                if(DefaultConstraintWitness.Constrains(parameter) || (zeroes && !forBase))
                {
                    return null;
                }

                // Retaining a witness for a nested type does not require the enclosing instance to use it, and a slot
                // without a default is owed by the constructor that chains to the base, so it starts as C# leaves it.
                argument = zeroes ? $"() => default({TypeNameEmitter.Emit(TypeNameEmitter.Closed(product))})!" : CompatibilityArgument(TypeNameEmitter.Closed(product));
            }

            arguments.Add(typed ? $"({DefaultConstraintWitness.DelegateType(TypeNameEmitter.Closed(product))})({argument})" : argument);
        }

        return arguments;
    }

    private static IEnumerable<(TypeParameter Parameter, IMistType Product)> Products(
        IReadOnlyList<TypeParameter> parameters, TypeSubstitution substitution)
    {
        foreach(var parameter in parameters)
        {
            var product = substitution.Apply(parameter, interner: null);
            if(parameter.IsPack && MonomorphReference.Elements(TypeNameEmitter.Closed(product)) is { } elements)
            {
                foreach(var element in elements)
                {
                    yield return (parameter, element);
                }
            }
            else
            {
                yield return (parameter, product);
            }
        }
    }

    /// <summary>
    /// Every instance initializer of a value-routed or witnessed type, whatever it reads: C# refuses an initializer
    /// that names an instance member, and the hidden slot or witness field is one, so they run in the constructors
    /// after it is set (<see cref="EmitInitializers"/>). An ordinary type keeps its initializers where they stand.
    /// </summary>
    public static bool Deferred(Expression expression, MemberType? declaring)
    {
        using var storage = witnessed is null && declaring is ConcreteType concrete ? UsingStored(concrete) : null;
        return SlotRoutes.Carried(declaring).Count > 0 || Deferred(expression)
            || (declaring is ConcreteType owner && BodyEmitter.ReadsStoredFactories(expression, owner));
    }

    public static bool Deferred(Expression expression)
    {
        return BodyWalker.DescendantsAndSelf(expression).OfType<Expression>().Any(node => BodyEmitter.DefaultReads(node).Any(IsWitnessed) || node switch
        {
            MethodReferenceExpression reference => reference.TypeArguments.Any(argument => TypeParameterReach.Collect(argument)
                .Any(parameter => IsWitnessed(parameter) || ConstructorWitnesses.Of([parameter]).Count > 0)),
            MemberAccessExpression access => access.TypeArguments.Any(argument => TypeParameterReach.Collect(argument)
                .Any(parameter => IsWitnessed(parameter) || ConstructorWitnesses.Of([parameter]).Count > 0)),
            _ => false,
        });
    }

    internal static IEnumerable<TypeParameter> InputParameters(IMistType product, IReadOnlyList<TypeParameter> parameters)
    {
        var substitution = TypeSubstitution.ForReceiver(product as ConstructedType);
        return parameters.SelectMany(parameter => TypeParameterReach.Collect(TypeNameEmitter.Closed(substitution.Apply(parameter, interner: null))));
    }

    public static void EmitInitializers(ConcreteType declaration, CSharpWriter writer, Common.Diagnostics.DiagnosticBag diagnostics)
    {
        using var within = BodyEmitter.Within(declaration);

        foreach(var assignment in DefaultSynthesis.FlattenedAssignments(declaration))
        {
            using var through = TypeEmitter.Substituting(assignment.Path);

            var slot = BackingStorage.Slot(assignment.Storage);
            var storageType = TypeNameEmitter.Closed(assignment.Storage.Type);

            if(assignment.Storage.Initializer is { } initializer && Deferred(initializer, Declaring(assignment.Storage)))
            {
                using var lifetimes = LifetimeLowering.EnterSwitchFields([initializer]);
                using var stamps = BodyEmitter.RegisterStamps(initializer, writer);
                var state = ConstructionLowering.InstanceInitializerState(assignment.Storage);
                BodyEmitter.EmitSequenced(initializer, $"this.{slot} = ", writer, diagnostics,
                    slot: state is null ? null : assignment.Storage.Type, construction: state);
            }
            else if(assignment.Storage.Initializer is null
                && (storageType is RefinedType refined ? StorageDefaults.Fills(refined) : Defaultability.HasDefault(storageType))
                && DefaultSynthesis.StorageZero(assignment.Storage.Type) is { } zero)
            {
                writer.WriteLine($"this.{slot} = {zero};");
            }
            else if(declaration is StructType && assignment.Storage.Initializer is null
                && Defaultability.IsUndecided(storageType)
                && (assignment.Storage.Field is not null || (assignment.Storage.Property is { } property
                    && (BackingStorage.DeclaredField(property) is not null
                        || (property.Getter is { IsAuto: true } && AccessorEmitter.IsBodiless(property.Setter))))))
            {
                // This copies admitted raw storage, not a semantic default witness promising a non-null T.
                writer.WriteLine($"this.{slot} = default({TypeEmitter.EmitTypeName(declaration)}).{slot}!;");
            }
        }
    }

    public static MemberType? Declaring(InstanceStorage storage)
    {
        return storage.Field?.DeclaringType ?? storage.Property?.DeclaringType;
    }

    public static void EmitStorage(ConcreteType declaration, CSharpWriter writer)
    {
        foreach(var (type, name) in StoredFactories(declaration))
        {
            writer.WriteLine($"private readonly {type} {name};");
        }
    }

    public static void EmitAssignments(ConcreteType declaration, CSharpWriter writer)
    {
        foreach(var (type, name) in StoredFactories(declaration))
        {
            writer.WriteLine(HeldFactories.Keeps(declaration)
                ? HeldFactories.Assignment(type, name)
                : $"this.{name} = {name};");
        }
    }

    public static bool HasStorage(ConcreteType declaration)
    {
        return Stored(declaration).Count > 0 || ConstructorWitnesses.Stored(declaration).Count > 0;
    }

    public static IEnumerable<(string Type, string Name)> StoredFactories(ConcreteType declaration)
    {
        return Stored(declaration).Select(DefaultConstraintWitness.Parameter)
            .Concat(ConstructorWitnesses.Parameters(ConstructorWitnesses.Stored(declaration)))
            .Select(parameter => (parameter[..parameter.LastIndexOf(' ')], parameter[(parameter.LastIndexOf(' ') + 1)..]));
    }

    private static string? Argument(IMistType type, string? witnessReceiver = null)
    {
        type = Unfilled(TypeNameEmitter.Closed(type));

        if(type is TypeParameter lent && ClosingWitnesses.IsLent(lent) && SlotReach.Held(type, FieldReceiver.Emitting, () => StructStamp.Supplied(type)) is { } supplied)
        {
            return supplied;
        }

        if(type is TypeParameter parameter && IsWitnessed(parameter))
        {
            var name = DefaultConstraintWitness.Name(parameter);
            return witnessReceiver is null ? BodyEmitter.ReadDefault(parameter) : $"{witnessReceiver}.{name}";
        }

        return QueriedValues.Named(() => DefaultConstraintWitness.DelegateType(type), () => NestedFactories.Of(type, () => RestatedSource(type)
            ?? SlotReach.Held(type, FieldReceiver.Emitting, () => DefaultSynthesis.Expression(type) is { } value ? HeldFactories.Apart(type, DefaultConstraintWitness.DelegateType(type), $"() => {value}") : StructStamp.Supplied(TypeNameEmitter.Closed(type)))));
    }

    private sealed class Scope(HashSet<TypeParameter>? enclosing) : IDisposable
    {
        public void Dispose()
        {
            witnessed = enclosing;
        }
    }
}