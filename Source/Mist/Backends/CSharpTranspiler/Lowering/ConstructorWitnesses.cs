using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class ConstructorWitnesses
{
    [ThreadStatic]
    private static bool native;

    public static IDisposable NativeScope()
    {
        var enclosing = native;
        native = true;
        return new Scope(enclosing);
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
                var signatures = parameter.ConstraintsList.OfType<ConstructorConstraint>().Select(constraint => constraint.ParameterTypes).ToList();

                for(var index = 0; index < signatures.Count; index++)
                {
                    factories.Add(new ConstructorFactoryWitness(parameter, signatures[index], index));
                }
            }
        }

        return factories;
    }

    public static IReadOnlyList<ConstructorFactoryWitness> Stored(ConcreteType declaration)
    {
        return declaration.Assembly.Kind == MistAssemblyKind.Ambient ? []
            : (declaration.DeclaringType is ConcreteType enclosing ? Stored(enclosing) : [])
                .Concat(Of(declaration.TypeParametersList)).ToList();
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
        var (product, signature, _) = Bind(witness, TypeSubstitution.ForReceiver(ClosedProduct(receiver) as ConstructedType));
        return DelegateType(product, signature);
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

    public static List<string> Arguments(IReadOnlyList<TypeParameter> parameters, IReadOnlyList<IMistType> typeArguments)
    {
        return Arguments(Of(parameters), TypeSubstitution.ForParameters(parameters, typeArguments), new HashSet<string>(StringComparer.Ordinal), 0);
    }

    public static List<string> Arguments(IReadOnlyList<ConstructorFactoryWitness> witnesses, IMistType receiver, string? witnessReceiver = null)
    {
        return Arguments(witnesses, TypeSubstitution.ForReceiver(TypeNameEmitter.Closed(receiver) as ConstructedType),
            new HashSet<string>(StringComparer.Ordinal), 0, witnessReceiver);
    }

    public static IReadOnlyList<ConstructorFactoryWitness> RequiredBy(IMistType product)
    {
        return Defaultability.DeclarationOf(ClosedProduct(product)) is { } declaration ? Stored(declaration) : [];
    }

    public static ConstructorFactoryWitness? ForCreation(NewExpression creation)
    {
        return ClosedProduct(creation.Type) is TypeParameter parameter
            ? For(parameter, creation.ParameterTypes ?? creation.Arguments.Select(argument => argument.Type).ToList())
            : null;
    }

    public static Constructor? ClosedConstructor(NewExpression creation, IMistType product, ConcreteType? declaration)
    {
        if(creation.Type is not TypeParameter || declaration is null)
        {
            return null;
        }

        var signature = (creation.ParameterTypes ?? creation.Arguments.Select(argument => argument.Type).ToList())
            .Select(TypeNameEmitter.Closed).ToList();
        return ConstructorConstraintSelection.Find(declaration, TypeSubstitution.ForReceiver(product as ConstructedType), signature, interner: null);
    }

    public static bool NeedsClosedConstruction(Block body, TypeSubstitution substitution)
    {
        return BodyWalker.DescendantsAndSelf(body).OfType<NewExpression>()
            .Any(creation => creation.Type is TypeParameter { DeclaringType: AbstractType, DeclaringMethod: null } parameter
                && NeedsConstructionInputs(ClosedProduct(substitution.Apply(parameter, interner: null))));
    }

    private static bool NeedsConstructionInputs(IMistType product)
    {
        return product is TypeParameter parameter ? !IsNativeAbstractParameter(parameter) && Of([parameter]).Count > 0
            : Defaultability.DeclarationOf(product) is { } declaration
                && (DefaultWitnesses.ConstructionOf(declaration).Count > 0 || Stored(declaration).Count > 0);
    }

    public static IEnumerable<ConstructorFactoryWitness> ReadsForCreation(IMistType type)
    {
        var product = ClosedProduct(type);
        var closing = TypeSubstitution.ForReceiver(product as ConstructedType);
        var reads = Reads(RequiredBy(product), closing, []);
        return Defaultability.DeclarationOf(product) is { } declaration
            ? reads.Concat(DefaultInputReads(DefaultWitnesses.ConstructionOf(declaration), closing, []))
            : reads;
    }

    public static IEnumerable<ConstructorFactoryWitness> ReadsForDefault(IMistType type)
    {
        return DefaultReads(ClosedProduct(type), []);
    }

    public static IEnumerable<ConstructorFactoryWitness> ArgumentReads(IReadOnlyList<TypeParameter> parameters, IReadOnlyList<IMistType> arguments)
    {
        return Reads(Of(parameters), TypeSubstitution.ForParameters(parameters, arguments), []);
    }

    public static IEnumerable<ConstructorFactoryWitness> ArgumentReads(IReadOnlyList<ConstructorFactoryWitness> witnesses, IMistType receiver)
    {
        return Reads(witnesses, TypeSubstitution.ForReceiver(ClosedProduct(receiver) as ConstructedType), []);
    }

    private static IEnumerable<ConstructorFactoryWitness> Reads(
        IReadOnlyList<ConstructorFactoryWitness> witnesses, TypeSubstitution substitution, HashSet<string> visiting)
    {
        foreach(var witness in witnesses)
        {
            var (product, signature, forwarded) = Bind(witness, substitution);
            if(forwarded is not null)
            {
                yield return forwarded;
            }
            else if(Defaultability.DeclarationOf(product) is { } declaration && visiting.Add(FactoryKey(product, signature)))
            {
                var closing = TypeSubstitution.ForReceiver(product as ConstructedType);
                foreach(var read in Reads(RequiredBy(product), closing, visiting)
                    .Concat(DefaultInputReads(DefaultWitnesses.ConstructionOf(declaration), closing, visiting)))
                {
                    yield return read;
                }

                _ = visiting.Remove(FactoryKey(product, signature));
            }
        }
    }

    private static IEnumerable<ConstructorFactoryWitness> DefaultReads(IMistType type, HashSet<string> visiting)
    {
        var key = $"default({type.FullyQualifiedName})";
        if(DefaultSynthesis.DeclarationWithDefault(type) is not { } declaration || !visiting.Add(key))
        {
            yield break;
        }

        var closing = TypeSubstitution.ForReceiver(type as ConstructedType);
        foreach(var read in Reads(RequiredBy(type), closing, visiting)
            .Concat(DefaultInputReads(DefaultWitnesses.Of(declaration), closing, visiting)))
        {
            yield return read;
        }

        _ = visiting.Remove(key);
    }

    private static IEnumerable<ConstructorFactoryWitness> DefaultInputReads(
        IReadOnlyList<TypeParameter> parameters, TypeSubstitution substitution, HashSet<string> visiting)
    {
        return parameters.SelectMany(parameter => DefaultReads(ClosedProduct(substitution.Apply(parameter, interner: null)), visiting));
    }

    private static (IMistType Product, IReadOnlyList<IMistType> Signature, ConstructorFactoryWitness? Forwarded) Bind(
        ConstructorFactoryWitness witness, TypeSubstitution substitution)
    {
        var product = ClosedProduct(substitution.Apply(witness.Parameter, interner: null));
        var signature = witness.Signature.Select(type => TypeNameEmitter.Closed(substitution.Apply(type, interner: null))).ToList();
        var forwarded = product is TypeParameter parameter && !IsNativeAbstractParameter(parameter)
            ? Of([parameter]).FirstOrDefault(factory => Same(factory.Signature, signature))
            : null;
        return (product, signature, forwarded);
    }

    private static IMistType ClosedProduct(IMistType type)
    {
        return BodyEmitter.Unaliased(TypeNameEmitter.Closed(type));
    }

    public static List<string> DefaultArguments(IReadOnlyList<ConstructorFactoryWitness> witnesses)
    {
        return witnesses.Select(witness => Native(witness.Parameter, witness.Signature, 0)).ToList();
    }

    public static ConstructorFactoryWitness? For(TypeParameter parameter, int arity)
    {
        var matching = UsesNativeConstraint(parameter) ? [] : Of([parameter]).Where(witness => witness.Signature.Count == arity).ToList();
        return matching.Count == 1 ? matching[0] : null;
    }

    public static ConstructorFactoryWitness? For(TypeParameter parameter, IReadOnlyList<IMistType> argumentTypes)
    {
        var witnesses = UsesNativeConstraint(parameter) ? [] : Of([parameter]);
        var signatures = witnesses.Select(witness => witness.Signature).ToList();
        var selected = ConstructorConstraintSelection.SelectSignature(signatures, argumentTypes, TypeNameEmitter.Closed);
        return selected < 0 ? null : witnesses[selected];
    }

    private static bool UsesNativeConstraint(TypeParameter parameter)
    {
        return IsNativeAbstractParameter(parameter) || (native && !ClosingWitnesses.IsFactored(parameter));
    }

    private static bool IsNativeAbstractParameter(TypeParameter parameter)
    {
        return parameter is { DeclaringType: AbstractType, DeclaringMethod: null } && !ClosingWitnesses.IsFactored(parameter);
    }

    private static List<string> Arguments(
        IReadOnlyList<ConstructorFactoryWitness> witnesses, TypeSubstitution substitution, HashSet<string> visiting, int depth,
        string? witnessReceiver = null, List<(string Value, string Name)>? captured = null)
    {
        var arguments = new List<string>();

        foreach(var witness in witnesses)
        {
            var (product, signature, forwarded) = Bind(witness, substitution);
            var factory = forwarded is null ? Factory(product, signature, visiting, depth, witnessReceiver)
                : witnessReceiver is null ? BodyEmitter.ReadFactory(forwarded) : $"{witnessReceiver}.{Name(forwarded)}";
            if(captured is not null && ClosingWitnesses.IsFactored(witness.Parameter))
            {
                var name = $"__factory{depth}_{arguments.Count}";
                captured.Add(($"({DelegateType(product, signature)})({factory})", name));
                factory = name;
            }

            arguments.Add(factory);
        }

        return arguments;
    }

    private static string Factory(IMistType product, IReadOnlyList<IMistType> signature, HashSet<string> visiting, int depth,
        string? witnessReceiver = null)
    {
        if(product is TypeParameter parameter && IsNativeAbstractParameter(parameter))
        {
            return Native(product, signature, depth);
        }

        var key = FactoryKey(product, signature);

        if(!visiting.Add(key))
        {
            return Native(product, signature, depth);
        }

        var supplied = new List<string>();
        var captured = new List<(string Value, string Name)>();
        var hidden = new List<string>();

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

            if(ConstructorConstraintSelection.Find(declaration, substitution, signature, interner: null) is { } constructor
                && OverloadNames.Marker(constructor) is { } marker)
            {
                hidden.Insert(0, OverloadNames.MarkerArgument(marker));
            }
        }

        supplied.AddRange(ArgumentNames(signature, depth));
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

    private static string Native(IMistType product, IReadOnlyList<IMistType> signature, int depth)
    {
        if(product is TypeParameter factored && ClosingWitnesses.IsFactored(factored))
        {
            return $"({LambdaParameters(signature, depth)}) => throw new {TypeNames.Of("System.InvalidOperationException")}(\"{TypeNameEmitter.Emit(product)} is built only with its closing witness\")";
        }

        var arguments = string.Join(", ", ArgumentNames(signature, depth));
        var target = product is TypeParameter && signature.Count > 0
            ? $"{TypeNameEmitter.Emit(product)}.{ConstructorConstraintInterfaces.MemberName}"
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
            native = enclosing;
        }
    }

    private static bool Same(IReadOnlyList<IMistType> left, IReadOnlyList<IMistType> right)
    {
        return left.Count == right.Count && left.Zip(right)
            .All(pair => ConversionRelation.IsIdentity(TypeNameEmitter.Closed(pair.First), TypeNameEmitter.Closed(pair.Second)));
    }
}

internal sealed record ConstructorFactoryWitness(TypeParameter Parameter, IReadOnlyList<IMistType> Signature, int Index);