using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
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

internal static partial class ConstructorWitnesses
{
    [ThreadStatic]
    private static IReadOnlyList<ConstructorFactoryWitness>? suppliedAbstractFactories;

    [field: ThreadStatic]
    public static bool InNativeScope { get; private set; }

    public static IDisposable NativeScope()
    {
        var enclosing = InNativeScope;
        InNativeScope = true;
        return new Scope(enclosing);
    }

    internal static IDisposable DeclaredScope()
    {
        var enclosing = new DeclarationScope(InNativeScope, suppliedAbstractFactories);
        InNativeScope = false;
        suppliedAbstractFactories = null;
        return enclosing;
    }

    internal static IDisposable? SupplyingAbstractFactories(IReadOnlyList<ConstructorFactoryWitness> factories)
    {
        if(factories.Count == 0)
        {
            return null;
        }

        var enclosing = suppliedAbstractFactories;
        suppliedAbstractFactories = factories;
        return new AbstractFactoryScope(enclosing);
    }

    public static IReadOnlyList<ConstructorFactoryWitness> Of(IReadOnlyList<TypeParameter> parameters)
    {
        var factories = new List<ConstructorFactoryWitness>();

        foreach(var declared in parameters)
        {
            IEnumerable<TypeParameter> elements = declared.IsPack && declared.PackLength is { } length
                ? Enumerable.Range(0, length).Select(declared.ElementAt)
                : [declared];

            foreach(var parameter in elements)
            {
                factories.AddRange(Own(parameter));
            }

            factories.AddRange(ClosingWitnesses.SlotFactories(declared));
        }

        return factories;
    }

    public static IReadOnlyList<ConstructorFactoryWitness> Stored(ConcreteType declaration)
    {
        return declaration.Assembly.Kind == MistAssemblyKind.Ambient ? []
            : (declaration.DeclaringType is ConcreteType enclosing ? Stored(enclosing) : [])
                .Concat(Of(declaration.TypeParametersList).Where(factory => !UnionSpecialization.HasKnownCopies(factory.Parameter))).ToList();
    }

    public static IReadOnlyList<ConstructorFactoryWitness> StaticParameters(Method method)
    {
        return method is { Modifiers.IsStatic: true, DeclaringType: ConcreteType owner } ? Stored(owner) : [];
    }

    public static string Name(ConstructorFactoryWitness witness)
    {
        return $"__construct_{DependentCarrierNames.Parameter(witness.Parameter)}_{witness.Index}";
    }

    public static List<string> Names(IReadOnlyList<ConstructorFactoryWitness> witnesses)
    {
        return witnesses.Select(Name).ToList();
    }

    public static string Parameter(ConstructorFactoryWitness witness)
    {
        return Parameter(witness, Name(witness));
    }

    public static string Parameter(ConstructorFactoryWitness witness, string name)
    {
        return $"{DelegateType(witness.Parameter, witness.Signature)} {name}";
    }

    public static string ArgumentType(ConstructorFactoryWitness witness, IMistType receiver)
    {
        var substitution = TypeSubstitution.ForReceiver(ClosedProduct(receiver) as ConstructedType);
        var (product, signature, _) = Bind(witness, substitution);
        return DelegateType(product, Spelled(witness, signature, type => substitution.Apply(type, interner: null)));
    }

    private static string DelegateType(IMistType product, IReadOnlyList<IMistType> signature)
    {
        var inputs = signature.Select(TypeNameEmitter.Emit).ToList();
        var types = signature.Count > DelegateCeiling.Inputs ? [$"({string.Join(", ", inputs)})", TypeNameEmitter.Emit(product)]
            : inputs.Append(TypeNameEmitter.Emit(product)).ToList();
        return $"{TypeNames.Of("System.Func")}<{string.Join(", ", types)}>";
    }

    public static bool UsesTuple(ConstructorFactoryWitness witness)
    {
        return witness.Signature.Count > DelegateCeiling.Inputs;
    }

    public static List<string> Parameters(IReadOnlyList<ConstructorFactoryWitness> witnesses)
    {
        return witnesses.Select(Parameter).ToList();
    }

    public static List<string> Arguments(
        IReadOnlyList<TypeParameter> parameters, IReadOnlyList<IMistType> typeArguments, bool typed = false, TypeSubstitution? enclosing = null)
    {
        var substitution = (enclosing ?? TypeSubstitution.Empty).Extend(TypeSubstitution.ForParameters(parameters, typeArguments));
        return Arguments(Of(parameters), substitution, new HashSet<string>(StringComparer.Ordinal), 0, typed: typed);
    }

    public static List<string> Arguments(IReadOnlyList<ConstructorFactoryWitness> witnesses, IMistType receiver, string? witnessReceiver = null, bool typed = false)
    {
        return Arguments(witnesses, TypeSubstitution.ForReceiver(TypeNameEmitter.Closed(receiver) as ConstructedType),
            new HashSet<string>(StringComparer.Ordinal), 0, witnessReceiver, typed: typed);
    }

    public static IReadOnlyList<ConstructorFactoryWitness> RequiredBy(IMistType product)
    {
        return Defaultability.DeclarationOf(ClosedProduct(product)) is { } declaration ? Stored(declaration) : [];
    }

    public static ConstructorFactoryWitness? ForCreation(NewExpression creation)
    {
        return !creation.IsLeftToCSharp && (creation.ParameterTypes ?? creation.Arguments.Select(argument => argument.Type).ToList()) is var inputs
            && ClosedProduct(creation.Type, inputs) is TypeParameter parameter
            ? For(parameter, inputs)
            : null;
    }

    public static Constructor? ClosedConstructor(NewExpression creation, IMistType product, ConcreteType? declaration)
    {
        if(creation.Type is not TypeParameter || creation.IsLeftToCSharp || declaration is null)
        {
            return null;
        }

        var signature = (creation.ParameterTypes ?? creation.Arguments.Select(argument => argument.Type).ToList())
            .Select(TypeNameEmitter.Closed).ToList();
        return ConstructorConstraintSelection.Find(declaration, TypeSubstitution.ForReceiver(product as ConstructedType), signature, interner: null);
    }

    /// <summary>
    /// A creation restated in a conformer names what fills each slot of its constraint, while a slot with type parameters
    /// is still held as its bound, so the argument is cast to what the closed constructor takes.
    /// </summary>
    public static NewExpression WithFilledInputs(NewExpression creation)
    {
        if(creation is not { Type: TypeParameter, IsLeftToCSharp: false, ParameterTypes: { } written } || written.Count != creation.Arguments.Count
            || written.All(type => TypeSlots.Bound(type) is null))
        {
            return creation;
        }

        var signature = written.Select(TypeNameEmitter.Closed).ToList();

        if(Filled(ClosedProduct(creation.Type, signature), signature) is not { } filled)
        {
            return creation;
        }

        var arguments = creation.Arguments.Select((argument, i) => ReferenceEquals(filled.Inputs[i], signature[i])
            ? argument : new CastExpression(argument.Node, argument, filled.Inputs[i], [], filled.Inputs[i])).ToList();

        return new NewExpression(creation.Node, creation.Type, arguments, creation.Constructor, creation.Initializer, filled.Inputs)
        {
            EmptySpreads = creation.EmptySpreads,
            ContextTypes = creation.ContextTypes,
            WrittenRef = creation.WrittenRef,
            Captures = creation.Captures,
        };
    }

    private static (Constructor Constructor, IReadOnlyList<IMistType> Inputs)? Filled(IMistType product, IReadOnlyList<IMistType> signature)
    {
        var bounds = signature.Select(type => TypeSlots.Bound(type) is { } bound ? TypeNameEmitter.Closed(bound) : null).ToList();

        if(bounds.TrueForAll(bound => bound is null) || AppliedSlotConstraints.Reached(product, signature, bounds, interner: null) is not [var constructor, .. var others])
        {
            return null;
        }

        if(others.Count > 0)
        {
            return FilledByConformer(product, signature);
        }

        var closing = TypeSubstitution.ForReceiver(product as ConstructedType);
        return (constructor, [.. signature.Select((type, i) => bounds[i] is null ? type : closing.Apply(constructor.ParametersList[i].Type, interner: null))]);
    }

    private static (IMistType Product, IReadOnlyList<IMistType> Signature, ConstructorFactoryWitness? Forwarded) Bind(
        ConstructorFactoryWitness witness, TypeSubstitution substitution)
    {
        return Bind(witness, type => substitution.Apply(type, interner: null));
    }

    private static (IMistType Product, IReadOnlyList<IMistType> Signature, ConstructorFactoryWitness? Forwarded) Bind(
        ConstructorFactoryWitness witness, Func<IMistType, IMistType> close)
    {
        var signature = witness.Signature.Select(type => TypeNameEmitter.Closed(close(type))).ToList();
        var product = Built(ClosedProduct(close(witness.Parameter), signature), signature);
        var forwarded = product is TypeParameter parameter && !IsNativeAbstractParameter(parameter)
            ? Own(parameter).FirstOrDefault(factory => Same(factory.Signature, signature))
            : null;
        return (product, signature, forwarded);
    }

    /// <summary>
    /// A static method a derived struct restates keeps the factory parameters of the struct declaring it, while its body
    /// names the derived struct's type parameters. One that no parameter builds is left to the C# constraint.
    /// </summary>
    public static IReadOnlyList<(ConstructorFactoryWitness Witness, string Source)> RestatedSources(
        StructType absorbing, ConcreteType declaring, ConstructedType closing)
    {
        var substitution = TypeSubstitution.ForReceiver(closing);
        var passed = Stored(declaring).Select(witness => (Witness: Bind(witness, substitution).Forwarded, Source: Name(witness)))
            .Where(factory => factory.Witness is not null).Select(factory => (factory.Witness!, factory.Source)).ToList();
        var native = Stored(absorbing).Where(own => !ClosingWitnesses.IsFactored(own.Parameter))
            .Select(own => (own, FromConstraint(own)));

        return [.. passed, .. native];
    }

    public static IReadOnlyList<PassedFactory> RestatedProducts(ConcreteType declaring, ConstructedType closing)
    {
        var substitution = TypeSubstitution.ForReceiver(closing);
        return [.. Stored(declaring).Select(witness => (Bound: Bind(witness, substitution), Source: Name(witness)))
            .Where(factory => factory.Bound.Product is not TypeParameter)
            .Select(factory => new PassedFactory(factory.Bound.Product, factory.Bound.Signature, factory.Source))];
    }

    public static (ConstructorFactoryWitness Witness, string Source)? Restated(NewExpression creation)
    {
        return !creation.IsLeftToCSharp && creation.Type is TypeParameter declared
            && Select(declared, creation.ParameterTypes ?? creation.Arguments.Select(argument => argument.Type).ToList()) is { } witness
            && witness.Signature.Select(TypeNameEmitter.Closed).ToList() is var signature
            && RestatedSource(ClosedProduct(declared, signature), signature) is { } source
            ? (witness, source) : null;
    }

    private static string? RestatedSource(IMistType product, IReadOnlyList<IMistType> signature)
    {
        return SlotReach.Construction(product, signature) is { } source && CreationInputs(product).Any(input =>
            (input.Factory is { } factory ? SlotReach.Factory(factory) : SlotReach.Default(input.Parameter)) is null)
            ? source : null;
    }

    private static IMistType Built(IMistType product, IReadOnlyList<IMistType> signature)
    {
        return OptionalUnion.InnerType(product) is { } inner && TypeNameEmitter.IsReferenceKind(inner) ? ClosedProduct(inner, signature) : product;
    }

    private static IMistType ClosedProduct(IMistType type, IReadOnlyList<IMistType>? signature = null)
    {
        var closed = BodyEmitter.Unaliased(TypeNameEmitter.Closed(type));
        var filled = UnionSpecialization.FilledFromSite(closed).Where(parameter => Own(parameter).Count > 0).ToList();
        return filled.Find(parameter => signature is not null && Own(parameter).Any(factory => Same(factory.Signature, signature))) ?? filled.FirstOrDefault() ?? closed;
    }

    public static List<string> DefaultArguments(IReadOnlyList<ConstructorFactoryWitness> witnesses)
    {
        return witnesses.Select(witness => Native(witness.Parameter, witness.Signature, 0)).ToList();
    }

    public static string Callable(ConstructorFactoryWitness witness, string factory)
    {
        return (ClosingWitnesses.IsFactored(witness.Parameter) && !ClosingWitnesses.ClrBuilds(witness.Parameter)) || !ZeroedFactories.Possible || InStaticStorage(witness) is not null ? factory
            : $"({factory} ?? {ZeroedFactories.Read(DelegateType(witness.Parameter, witness.Signature))}({Native(witness.Parameter, witness.Signature, 0)}))";
    }

    public static string? InStaticStorage(ConstructorFactoryWitness witness)
    {
        return InNativeScope && witness.Parameter.DeclaringMethod is null && !(StaticHolders.InHolder && ClosingWitnesses.IsFactored(witness.Parameter)) && SlotReach.Factory(witness) is null
            ? FromConstraint(witness) : null;
    }

    public static string FromInterface(NewExpression creation, IMistType product)
    {
        var member = $"{TypeNameEmitter.Emit(creation.Type)}.{Member(product, creation.ParameterTypes ?? creation.Arguments.Select(argument => argument.Type).ToList())}";
        var arity = creation.Arguments.Count;

        return creation.ParameterTypes is { } signature && signature.Count == arity && arity <= DelegateCeiling.Inputs
            && product is TypeParameter parameter && Own(parameter).Count(witness => witness.Signature.Count == arity) > 1
            ? $"(({DelegateType(product, signature)}){member})" : member;
    }

    private static string Member(IMistType product, IReadOnlyList<IMistType> signature)
    {
        if(product is not TypeParameter parameter)
        {
            return ConstructorConstraintInterfaces.Member(signature);
        }

        var required = ((parameter as AssociatedType)?.Slot.ConstraintsList ?? parameter.ConstraintsList).OfType<ConstructorConstraint>().Select(constraint => constraint.ParameterTypes).ToList();

        if(Select(parameter, signature) is { } selected)
        {
            return ConstructorConstraintInterfaces.Member(required[selected.Index]);
        }

        // The selection declines conversions it does not know, as int[3] to int[], and leaves those to C#. A name spelled
        // from the arguments is then one no constraint declares.
        var offered = required.Where(types => types.Count == signature.Count).Select(ConstructorConstraintInterfaces.Member).Distinct(StringComparer.Ordinal).ToList();
        return offered.Count == 1 ? offered[0]
            : offered.Contains(ConstructorConstraintInterfaces.MemberName) ? ConstructorConstraintInterfaces.MemberName
            : ConstructorConstraintInterfaces.Member(signature);
    }

    private static string FromConstraint(ConstructorFactoryWitness witness)
    {
        var supplied = ZeroedFactories.SuppliesStatic(witness.Parameter)
            ? ZeroedFactories.ReadStatic(DelegateType(witness.Parameter, witness.Signature)) : "";
        var built = $"({Native(witness.Parameter, witness.Signature, 0)})";
        return supplied.Length == 0 ? built : $"({supplied}{built})";
    }

    public static IEnumerable<FactorySupply> Supplies(IMistType holder)
    {
        return Supplies(holder, factored: false);
    }

    private static IEnumerable<FactorySupply> Supplies(IMistType holder, bool factored)
    {
        var closing = TypeSubstitution.ForReceiver(ClosedProduct(holder) as ConstructedType);

        foreach(var witness in RequiredBy(holder).Where(witness => factored || !ClosingWitnesses.IsFactored(witness.Parameter) || ClosingWitnesses.ClrBuilds(witness.Parameter)))
        {
            var (product, signature, forwarded) = Bind(witness, closing);
            var spelled = Spelled(witness, signature, type => closing.Apply(type, interner: null));

            if(forwarded is not null)
            {
                var unknown = Refusal(product, signature);
                yield return new FactorySupply(new TupleType([product, .. signature]), DelegateType(product, spelled), unknown, unknown, Name(witness),
                    () => Taking(spelled, product, signature, $"({LambdaParameters(signature, 0)}) => {Callable(forwarded, BodyEmitter.ReadFactory(forwarded))}({string.Join(", ", ArgumentNames(signature, 0))})", 0));
            }
            else if(ClosingWitnesses.IsFactored(witness.Parameter) || NeedsSupply(product, new HashSet<string>(StringComparer.Ordinal)))
            {
                var refusal = Refusal(product, signature);
                string render()
                {
                    return Taking(spelled, product, signature, Factory(product, signature, new HashSet<string>(StringComparer.Ordinal), 0), 0);
                }

                var (factory, captures) = BodyEmitter.OutsideBody(render);
                yield return new FactorySupply(new TupleType([product, .. signature]), DelegateType(product, spelled),
                    captures.All(StampVisibility.Readable) ? factory : refusal, refusal, Name(witness), render);
            }
        }
    }

    public static IEnumerable<FactorySupply> SuppliesStatic(IMistType holder)
    {
        return Supplies(holder, factored: !StaticHolders.Keeps(Defaultability.DeclarationOf(ClosedProduct(holder)))).Where(supply => !TypeParameterOccurrences.BearsCapture(supply.Named));
    }

    private static bool NeedsSupply(IMistType product, HashSet<string> visiting)
    {
        if(Defaultability.DeclarationOf(product) is not { } declaration || !visiting.Add(product.FullyQualifiedName))
        {
            return false;
        }

        var closing = TypeSubstitution.ForReceiver(product as ConstructedType);
        return DefaultWitnesses.ConstructionOf(declaration).Count > 0 || SlotRoutes.ValueRouted(declaration).Count > 0
            || ClosingWitnesses.Stored(declaration).Count > 0
            || Stored(declaration).Any(witness => NeedsSupply(Bind(witness, closing).Product, visiting));
    }

    public static ConstructorFactoryWitness? For(TypeParameter parameter, int arity)
    {
        var matching = UsesNativeConstraint(parameter) ? [] : Own(parameter).Where(witness => witness.Signature.Count == arity).ToList();
        return matching.Count == 1 ? matching[0] : null;
    }

    public static ConstructorFactoryWitness? For(TypeParameter parameter, IReadOnlyList<IMistType> argumentTypes)
    {
        return UsesNativeConstraint(parameter) ? null : Select(parameter, argumentTypes);
    }

    private static ConstructorFactoryWitness? Select(TypeParameter parameter, IReadOnlyList<IMistType> argumentTypes)
    {
        var witnesses = Own(parameter);
        var signatures = witnesses.Select(witness => witness.Signature).ToList();
        var selected = ConstructorConstraintSelection.SelectSignature(signatures, argumentTypes, TypeNameEmitter.Closed);
        return selected < 0 ? null : witnesses[selected];
    }

    private static bool UsesNativeConstraint(TypeParameter parameter)
    {
        return IsNativeAbstractParameter(parameter) || (InNativeScope && !ClosingWitnesses.IsFactored(parameter) && !ZeroedFactories.SuppliesStatic(parameter));
    }

    private static bool IsNativeAbstractParameter(TypeParameter parameter)
    {
        return (parameter is AssociatedType && !ClosingWitnesses.IsFactored(parameter)) || (parameter is not AssociatedType && parameter is { DeclaringType: AbstractType, DeclaringMethod: null } && !ClosingWitnesses.IsFactored(parameter)
            && suppliedAbstractFactories?.Any(factory => ReferenceEquals(factory.Parameter, TypeParameterReach.Written(parameter))) != true);
    }

    private static List<string> Arguments(
        IReadOnlyList<ConstructorFactoryWitness> witnesses, TypeSubstitution substitution, HashSet<string> visiting, int depth,
        string? witnessReceiver = null, List<(string Value, string Name)>? captured = null, bool typed = false)
    {
        var arguments = new List<string>();

        foreach(var witness in witnesses)
        {
            var (product, signature, forwarded) = Bind(witness, substitution);
            var spelled = Spelled(witness, signature, type => substitution.Apply(type, interner: null));
            var factory = forwarded is null ? Taking(spelled, product, signature, RestatedSource(product, signature)
                    ?? QueriedValues.Named(() => DelegateType(product, signature), () => HeldFactory(product, signature, visiting, depth, witnessReceiver))!, depth)
                : witnessReceiver is null ? BodyEmitter.ReadFactory(forwarded) : $"{witnessReceiver}.{Name(forwarded)}";
            if(captured is not null && ClosingWitnesses.IsFactored(witness.Parameter))
            {
                var name = $"__factory{depth}_{arguments.Count}";
                captured.Add(($"({DelegateType(product, spelled)})({factory})", name));
                factory = name;
            }
            else if(typed && forwarded is null)
            {
                factory = $"({DelegateType(product, spelled)})({factory})";
            }

            arguments.Add(factory);
        }

        return arguments;
    }

    private static string HeldFactory(IMistType product, IReadOnlyList<IMistType> signature, HashSet<string> visiting, int depth, string? witnessReceiver)
    {
        string build()
        {
            return HeldFactories.Apart(product, DelegateType(product, signature), Factory(product, signature, visiting, depth, witnessReceiver));
        }

        return Defaultability.DeclarationOf(product) is { } declaration && (DefaultWitnesses.ConstructionOf(declaration).Count > 0 || RequiredBy(product).Count > 0
            || ClosingWitnesses.Stored(declaration).Count > 0)
            ? SlotReach.Held(product, FieldReceiver.Emitting, build)! : build();
    }

    private static string Factory(IMistType product, IReadOnlyList<IMistType> signature, HashSet<string> visiting, int depth,
        string? witnessReceiver = null)
    {
        if(product is TypeParameter parameter && IsNativeAbstractParameter(parameter))
        {
            return Native(product, signature, depth);
        }

        if(product is ITupleType)
        {
            return $"({LambdaParameters(signature, depth)}) => default({TypeNameEmitter.Emit(product)})";
        }

        var key = FactoryKey(product, signature);

        if(!visiting.Add(key))
        {
            return Native(product, signature, depth);
        }

        var supplied = new List<string>();
        var captured = new List<(string Value, string Name)>();
        var hidden = new List<string>();
        var passed = ArgumentNames(signature, depth);

        if(Defaultability.DeclarationOf(product) is { } declaration)
        {
            var slots = BodyEmitter.FactorySlots(product, witnessReceiver);
            foreach(var (slot, value) in SlotRoutes.ValueRouted(declaration).Zip(slots))
            {
                var name = $"__slot{depth}_{hidden.Count}";
                captured.Add(($"({SlotRoutes.Keyword(slot)})({value})", name));
                hidden.Add(name);
            }

            var closings = BodyEmitter.FactoryWitnesses(product);
            foreach(var closing in closings)
            {
                if(closing.StartsWith("new ", StringComparison.Ordinal))
                {
                    var name = $"__closing{depth}_{hidden.Count}";
                    captured.Add((closing, name));
                    hidden.Add(name);
                }
                else
                {
                    hidden.Add(closing);
                }
            }

            var substitution = TypeSubstitution.ForReceiver(product as ConstructedType);
            supplied.AddRange(DefaultWitnesses.ConstructionDefaults(declaration, product, witnessReceiver) ?? []);
            supplied.AddRange(Arguments(RequiredBy(product), substitution, visiting, depth + 1, witnessReceiver, captured));

            var filled = Filled(product, signature);
            var inputs = filled?.Inputs ?? signature;

            if((filled?.Constructor ?? ConstructorConstraintSelection.Find(declaration, substitution, signature, interner: null)) is { } constructor)
            {
                passed = passed.Select((name, i) => GenericReadonlyLoan.Lent(
                    ReferenceEquals(inputs[i], signature[i]) ? name : $"({TypeNameEmitter.Emit(inputs[i])}){name}",
                    constructor.ParametersList[i], constructor, inputs[i]));
                if(OverloadNames.Marker(constructor) is { } marker)
                {
                    hidden.Insert(0, OverloadNames.MarkerArgument(marker));
                }
            }
        }

        supplied.AddRange(passed);
        _ = visiting.Remove(key);
        var factory = $"({LambdaParameters(signature, depth)}) => new {TypeNameEmitter.Emit(product)}({string.Join(", ", hidden.Concat(supplied))})";

        foreach(var (value, name) in Enumerable.Reverse(captured))
        {
            factory = $"(({value}) switch {{ var {name} => {factory} }})";
        }

        return factory;
    }

    private static string FactoryKey(IMistType product, IReadOnlyList<IMistType> signature)
    {
        return $"{product.FullyQualifiedName}({string.Join(",", signature.Select(type => type.FullyQualifiedName))})";
    }

    private static string Refusal(IMistType product, IReadOnlyList<IMistType> signature)
    {
        return $"({LambdaParameters(signature, 0)}) => throw new {TypeNames.Of("System.InvalidOperationException")}(\"A zero-filled struct does not say which closing of {TypeNameEmitter.Emit(product)} it builds.\")";
    }

    private static string Native(IMistType product, IReadOnlyList<IMistType> signature, int depth)
    {
        if(product is TypeParameter built && ClosingWitnesses.ClrBuilds(built))
        {
            var spelled = TypeNameEmitter.Emit(product);
            return $"({LambdaParameters(signature, depth)}) => ({spelled}){TypeNames.Of("System.Activator")}.CreateInstance(typeof({spelled}), new object[] {{ {string.Join(", ", ArgumentNames(signature, depth))} }})!";
        }

        if(product is TypeParameter factored && ClosingWitnesses.IsFactored(factored))
        {
            return $"({LambdaParameters(signature, depth)}) => throw new {TypeNames.Of("System.InvalidOperationException")}(\"{TypeNameEmitter.Emit(product)} is built only with its closing witness\")";
        }

        var arguments = string.Join(", ", ArgumentNames(signature, depth));
        var target = product is TypeParameter && signature.Count > 0
            ? $"{TypeNameEmitter.Emit(product)}.{Member(product, signature)}"
            : $"new {TypeNameEmitter.Emit(product)}";
        return $"({LambdaParameters(signature, depth)}) => {target}({arguments})";
    }

    private static IEnumerable<string> ArgumentNames(IReadOnlyList<IMistType> signature, int depth)
    {
        return Enumerable.Range(0, signature.Count).Select(index => signature.Count > DelegateCeiling.Inputs
            ? $"__arguments{depth}.Item{index + 1}"
            : $"__arg{depth}_{index}");
    }

    private static string LambdaParameters(IReadOnlyList<IMistType> signature, int depth)
    {
        return signature.Count > DelegateCeiling.Inputs ? $"__arguments{depth}" : string.Join(", ", ArgumentNames(signature, depth));
    }

    private sealed class Scope(bool enclosing) : IDisposable
    {
        public void Dispose()
        {
            InNativeScope = enclosing;
        }
    }

    private sealed class DeclarationScope(bool enclosing, IReadOnlyList<ConstructorFactoryWitness>? supplied) : IDisposable
    {
        public void Dispose()
        {
            InNativeScope = enclosing;
            suppliedAbstractFactories = supplied;
        }
    }

    private sealed class AbstractFactoryScope(IReadOnlyList<ConstructorFactoryWitness>? enclosing) : IDisposable
    {
        public void Dispose()
        {
            suppliedAbstractFactories = enclosing;
        }
    }

    internal static bool Same(IReadOnlyList<IMistType> left, IReadOnlyList<IMistType> right)
    {
        return left.Count == right.Count && left.Zip(right)
            .All(pair => ConstructorConstraintSelection.IsSameInput(TypeNameEmitter.Closed(pair.First), TypeNameEmitter.Closed(pair.Second)));
    }
}

internal sealed record ConstructorFactoryWitness(TypeParameter Parameter, IReadOnlyList<IMistType> Signature, int Index);

internal sealed record PassedFactory(IMistType Product, IReadOnlyList<IMistType> Signature, string Source);

internal sealed record FactorySupply(IMistType Named, string Delegate, string Factory, string Refusal, string Field, Func<string> Render)
{
    public string? Owner { get; init; }

    public string? Erased { get; init; }

    public string Key => Owner is null ? Delegate : $"{Delegate}, {Owner}";
}