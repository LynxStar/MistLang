using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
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
        return $"{DelegateType(witness.Parameter, witness.Signature)} {Name(witness)}";
    }

    private static string DelegateType(IMistType product, IReadOnlyList<IMistType> signature)
    {
        var inputs = signature.Select(TypeNameEmitter.Emit).ToList();
        var types = signature.Count > DelegateCeiling.Inputs ? [$"({string.Join(", ", inputs)})", TypeNameEmitter.Emit(product)]
            : inputs.Append(TypeNameEmitter.Emit(product)).ToList();
        return $"System.Func<{string.Join(", ", types)}>";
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

    public static IEnumerable<TypeParameter> ArgumentParameters(IReadOnlyList<ConstructorFactoryWitness> witnesses, IMistType receiver)
    {
        var substitution = TypeSubstitution.ForReceiver(TypeNameEmitter.Closed(receiver) as ConstructedType);
        return witnesses.SelectMany(witness => TypeParameterReach.Collect(Product(witness, substitution)))
            .Where(parameter => Of([parameter]).Count > 0);
    }

    private static IMistType Product(ConstructorFactoryWitness witness, TypeSubstitution substitution)
    {
        return BodyEmitter.Unaliased(TypeNameEmitter.Closed(substitution.Apply(witness.Parameter, interner: null)));
    }

    public static List<string> DefaultArguments(IReadOnlyList<ConstructorFactoryWitness> witnesses)
    {
        return witnesses.Select(witness => Native(witness.Parameter, witness.Signature, 0)).ToList();
    }

    public static ConstructorFactoryWitness? For(TypeParameter parameter, int arity)
    {
        var matching = native && !ClosingWitnesses.IsFactored(parameter) ? [] : Of([parameter]).Where(witness => witness.Signature.Count == arity).ToList();
        return matching.Count == 1 ? matching[0] : null;
    }

    public static ConstructorFactoryWitness? For(TypeParameter parameter, IReadOnlyList<IMistType> argumentTypes)
    {
        var witnesses = native && !ClosingWitnesses.IsFactored(parameter) ? [] : Of([parameter]);
        var signatures = witnesses.Select(witness => witness.Signature).ToList();
        var selected = ConstructorConstraintSelection.SelectSignature(signatures, argumentTypes, TypeNameEmitter.Closed);
        return selected < 0 ? null : witnesses[selected];
    }

    private static List<string> Arguments(
        IReadOnlyList<ConstructorFactoryWitness> witnesses, TypeSubstitution substitution, HashSet<string> visiting, int depth,
        string? witnessReceiver = null, List<(string Value, string Name)>? captured = null)
    {
        var arguments = new List<string>();

        foreach(var witness in witnesses)
        {
            var product = Product(witness, substitution);
            var signature = witness.Signature.Select(type => TypeNameEmitter.Closed(substitution.Apply(type, interner: null))).ToList();

            if(product is TypeParameter parameter && Of([parameter]).FirstOrDefault(factory => Same(factory.Signature, signature)) is { } forwarded)
            {
                arguments.Add(witnessReceiver is null ? BodyEmitter.ReadFactory(forwarded) : $"{witnessReceiver}.{Name(forwarded)}");
            }
            else
            {
                var factory = Factory(product, signature, visiting, depth, witnessReceiver);

                if(captured is not null && ClosingWitnesses.IsFactored(witness.Parameter))
                {
                    var name = $"__factory{depth}_{arguments.Count}";
                    captured.Add(($"({DelegateType(product, signature)})({factory})", name));
                    factory = name;
                }

                arguments.Add(factory);
            }
        }

        return arguments;
    }

    private static string Factory(IMistType product, IReadOnlyList<IMistType> signature, HashSet<string> visiting, int depth,
        string? witnessReceiver = null)
    {
        var key = $"{product.FullyQualifiedName}({string.Join(",", signature.Select(type => type.FullyQualifiedName))})";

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

            supplied.AddRange(DefaultWitnesses.Arguments(DefaultWitnesses.ConstructionOf(declaration), product, witnessReceiver) ?? []);
            supplied.AddRange(Arguments(Stored(declaration), TypeSubstitution.ForReceiver(product as ConstructedType), visiting, depth + 1, witnessReceiver, captured));

            if(slots.Count > 0 && ConstructorConstraintSelection.Find(declaration, TypeSubstitution.ForReceiver(product as ConstructedType), signature, interner: null) is { } constructor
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

    private static string Native(IMistType product, IReadOnlyList<IMistType> signature, int depth)
    {
        if(product is TypeParameter factored && ClosingWitnesses.IsFactored(factored))
        {
            return $"({LambdaParameters(signature, depth)}) => throw new System.InvalidOperationException(\"{TypeNameEmitter.Emit(product)} is built only with its closing witness\")";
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