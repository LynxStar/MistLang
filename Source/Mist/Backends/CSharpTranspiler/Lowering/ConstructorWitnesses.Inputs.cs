using Mist.Backends.CSharpTranspiler.Emitter;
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
        return product is TypeParameter parameter ? !IsNativeAbstractParameter(parameter) && Own(parameter).Count > 0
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
        return Defaultability.SpreadShape(product) is not null ? DefaultInputs(product)
            : Defaultability.DeclarationOf(product) is { } declaration
            ? ProductInputs(product, DefaultWitnesses.ConstructionOf(declaration), [])
            : [];
    }

    internal static IEnumerable<ConstructorInput> DefaultInputs(IMistType type)
    {
        return DefaultInputs(ClosedProduct(type), [], nested: false);
    }

    internal static IEnumerable<ConstructorInput> WitnessInputs(IMistType type)
    {
        var product = ClosedProduct(type);
        return DefaultInputs(product, [], nested: product is not TypeParameter);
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

    internal static bool BuildsInStaticStorage(ConcreteType declaration)
    {
        return Stored(declaration).Count > 0 && (StaticStorage(declaration).Any(body => BodyEmitter.ReadsStoredFactories(body, declaration))
            || (declaration is StructType absorbing && StructFlattener.CollectAncestors(absorbing).Select(ancestor => ancestor.Definition)
                .Any(ancestor => StaticStorage(ancestor)
                    .Concat(ancestor.MethodsList.Where(method => method.Modifiers.IsStatic).Select(method => method.Body))
                    .OfType<object>().Any(body => BodyEmitter.ReadsStoredFactories(body, ancestor)))));
    }

    internal static IEnumerable<object> StaticStorage(ConcreteType declaration)
    {
        return declaration.FieldsList.Where(field => field.Modifiers.IsStatic).Select(object? (field) => StaticDefaults.Initializer(field))
            .Concat(declaration.PropertiesList.Where(property => property.Modifiers.IsStatic).SelectMany(property => new object?[]
            {
                StaticDefaults.Initializer(property), property.Getter?.Body, property.Getter?.ExpressionBody, property.Setter?.Body, property.Setter?.ExpressionBody,
            }))
            .Concat(declaration.ConstructorsList.Where(constructor => constructor.Modifiers.IsStatic).Select(constructor => constructor.Body))
            .OfType<object>();
    }

    private static IEnumerable<ConstructorInput> Inputs(
        IReadOnlyList<ConstructorFactoryWitness> witnesses, TypeSubstitution substitution, HashSet<string> visiting, bool nested = false)
    {
        foreach(var witness in witnesses)
        {
            var (product, signature, forwarded) = Bind(witness, substitution);
            if(product is TypeParameter parameter)
            {
                var factory = IsNativeAbstractParameter(parameter) ? Select(parameter, signature) : forwarded;
                if(factory is not null)
                {
                    yield return new ConstructorInput(parameter, factory, nested);
                }
            }
            else if(Defaultability.DeclarationOf(product) is { } declaration && visiting.Add(FactoryKey(product, signature)))
            {
                foreach(var input in ProductInputs(product, DefaultWitnesses.ConstructionOf(declaration), visiting, nested: true))
                {
                    yield return input;
                }

                _ = visiting.Remove(FactoryKey(product, signature));
            }
        }
    }

    private static IEnumerable<ConstructorInput> DefaultInputs(IMistType type, HashSet<string> visiting, bool nested)
    {
        if(type is TypeParameter parameter)
        {
            yield return new ConstructorInput(parameter, Nested: nested);
            yield break;
        }

        if(PackedElements(type) is { } elements)
        {
            foreach(var input in elements.SelectMany(element => DefaultInputs(ClosedProduct(element), visiting, nested || type is ITupleType)))
            {
                yield return input;
            }

            yield break;
        }

        var key = $"default({type.FullyQualifiedName})";
        if(DefaultSynthesis.DeclarationWithDefault(type) is not { } declaration || !visiting.Add(key))
        {
            yield break;
        }

        foreach(var input in ProductInputs(type, DefaultWitnesses.Of(declaration), visiting, nested))
        {
            yield return input;
        }

        _ = visiting.Remove(key);
    }

    private static IReadOnlyList<IMistType>? PackedElements(IMistType type)
    {
        return type switch
        {
            SpreadType spread => [spread.Operand],
            LiftedType { Value: TypePackValue pack } => TypeNameEmitter.Expand(pack.Elements),
            ITupleType tuple => TypeNameEmitter.Expand(tuple.ElementTypes),
            _ => Defaultability.SpreadShape(type) is { } shape ? TypeNameEmitter.Expand(shape.ElementTypes) : null,
        };
    }

    private static IEnumerable<ConstructorInput> ProductInputs(
        IMistType product, IReadOnlyList<TypeParameter> defaults, HashSet<string> visiting, bool nested = false)
    {
        var closing = TypeSubstitution.ForReceiver(product as ConstructedType);
        return Inputs(RequiredBy(product), closing, visiting, nested).Concat(DefaultWitnesses.Filled(defaults, closing)
            .Select(pair => ClosedProduct(pair.Product))
            .SelectMany(argument => DefaultInputs(argument, visiting, nested || argument is not TypeParameter)));
    }
}

/// <summary>
/// A hidden value the emitted C# reads to build a product. A <paramref name="Nested"/> one is read inside a lambda the
/// backend writes, where a struct's own field is out of reach.
/// </summary>
internal readonly record struct ConstructorInput(TypeParameter Parameter, ConstructorFactoryWitness? Factory = null, bool Nested = false);