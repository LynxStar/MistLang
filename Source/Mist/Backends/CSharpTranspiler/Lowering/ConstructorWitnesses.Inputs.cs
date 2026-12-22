using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static partial class ConstructorWitnesses
{
    internal static bool NeedsConstructionInputs(IMistType type)
    {
        var product = ClosedProduct(type);
        return product is TypeParameter parameter ? !IsNativeAbstractParameter(parameter) && Of([parameter]).Count > 0
            : Defaultability.DeclarationOf(product) is { } declaration
                && (DefaultWitnesses.ConstructionOf(declaration).Count > 0 || Stored(declaration).Count > 0);
    }

    internal static IEnumerable<ConstructorInput> CreationInputs(NewExpression creation)
    {
        var product = ClosedProduct(creation.Type);
        if(ForCreation(creation) is { } factory)
        {
            return [new ConstructorInput(factory.Parameter, factory)];
        }

        if(!creation.IsLeftToCSharp && product is TypeParameter parameter && IsNativeAbstractParameter(parameter)
            && Select(parameter, creation.ParameterTypes ?? creation.Arguments.Select(argument => argument.Type).ToList()) is { } nativeFactory)
        {
            return [new ConstructorInput(parameter, nativeFactory)];
        }

        return CreationInputs(product);
    }

    internal static IEnumerable<ConstructorInput> CreationInputs(IMistType type)
    {
        var product = ClosedProduct(type);
        return Defaultability.DeclarationOf(product) is { } declaration
            ? ProductInputs(product, DefaultWitnesses.ConstructionOf(declaration), [])
            : [];
    }

    public static IEnumerable<ConstructorFactoryWitness> ReadsForCreation(IMistType type)
    {
        return Factories(CreationInputs(type));
    }

    public static IEnumerable<TypeParameter> DefaultsForCreation(IMistType type)
    {
        return CreationInputs(type).Where(input => input.Factory is null).Select(input => input.Parameter);
    }

    public static IEnumerable<ConstructorFactoryWitness> ReadsForDefault(IMistType type)
    {
        return Factories(DefaultInputs(ClosedProduct(type), []));
    }

    internal static IEnumerable<ConstructorInput> ArgumentInputs(IReadOnlyList<TypeParameter> parameters, IReadOnlyList<IMistType> arguments)
    {
        return Inputs(Of(parameters), TypeSubstitution.ForParameters(parameters, arguments), []);
    }

    internal static IEnumerable<ConstructorInput> ArgumentInputs(IReadOnlyList<ConstructorFactoryWitness> witnesses, IMistType receiver)
    {
        return Inputs(witnesses, TypeSubstitution.ForReceiver(ClosedProduct(receiver) as ConstructedType), []);
    }

    internal static IEnumerable<ConstructorFactoryWitness> Factories(IEnumerable<ConstructorInput> inputs)
    {
        return inputs.Select(input => input.Factory).OfType<ConstructorFactoryWitness>()
            .Where(factory => !IsNativeAbstractParameter(factory.Parameter));
    }

    private static IEnumerable<ConstructorInput> Inputs(
        IReadOnlyList<ConstructorFactoryWitness> witnesses, TypeSubstitution substitution, HashSet<string> visiting)
    {
        foreach(var witness in witnesses)
        {
            var (product, signature, forwarded) = Bind(witness, substitution);
            if(product is TypeParameter parameter)
            {
                var factory = IsNativeAbstractParameter(parameter) ? Select(parameter, signature) : forwarded;
                if(factory is not null)
                {
                    yield return new ConstructorInput(parameter, factory);
                }
            }
            else if(Defaultability.DeclarationOf(product) is { } declaration && visiting.Add(FactoryKey(product, signature)))
            {
                foreach(var input in ProductInputs(product, DefaultWitnesses.ConstructionOf(declaration), visiting))
                {
                    yield return input;
                }

                _ = visiting.Remove(FactoryKey(product, signature));
            }
        }
    }

    private static IEnumerable<ConstructorInput> DefaultInputs(IMistType type, HashSet<string> visiting)
    {
        if(type is TypeParameter parameter)
        {
            yield return new ConstructorInput(parameter);
            yield break;
        }

        var key = $"default({type.FullyQualifiedName})";
        if(DefaultSynthesis.DeclarationWithDefault(type) is not { } declaration || !visiting.Add(key))
        {
            yield break;
        }

        foreach(var input in ProductInputs(type, DefaultWitnesses.Of(declaration), visiting))
        {
            yield return input;
        }

        _ = visiting.Remove(key);
    }

    private static IEnumerable<ConstructorInput> ProductInputs(
        IMistType product, IReadOnlyList<TypeParameter> defaults, HashSet<string> visiting)
    {
        var closing = TypeSubstitution.ForReceiver(product as ConstructedType);
        return Inputs(RequiredBy(product), closing, visiting).Concat(defaults.SelectMany(parameter =>
            DefaultInputs(ClosedProduct(closing.Apply(parameter, interner: null)), visiting)));
    }
}

internal readonly record struct ConstructorInput(TypeParameter Parameter, ConstructorFactoryWitness? Factory = null);