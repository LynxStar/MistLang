using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static HashSet<TypeParameter>? capturedDefaults;

    internal static IReadOnlyList<TypeParameter> StructDefaultCaptures(object body, StructType? owner)
    {
        if(owner is null || DefaultWitnesses.Stored(owner) is not { Count: > 0 } stored)
        {
            return [];
        }

        // A factory and a call's witness are each handed over inside a lambda, even outside a source closure.
        var reads = SlotReach.StructClosureNodes(body, includeFunctionReferences: true).SelectMany(DefaultReads)
            .Concat(Defaults(NestedInputs(body)))
            .Concat(BodyWalker.DescendantsAndSelf(body).SelectMany(CallDefaultReads))
            .Select(TypeParameterReach.Written)
            .ToHashSet(ReferenceEqualityComparer.Instance);
        return [.. stored.Where(reads.Contains)];
    }

    internal static IEnumerable<TypeParameter> DefaultReads(object node)
    {
        return DirectDefaultReads(node).Concat(node is NewExpression or DefaultExpression ? Defaults(HiddenInputs(node)) : CallDefaultReads(node));
    }

    private static IEnumerable<TypeParameter> DirectDefaultReads(object node)
    {
        return node switch
        {
            NewExpression creation when Unaliased(TypeNameEmitter.Closed(creation.Type)) is var product
                && Defaultability.DeclarationOf(product) is { } declaration
                => DefaultWitnesses.InputParameters(product, DefaultWitnesses.ConstructionOf(declaration)),
            DefaultExpression value when TypeNameEmitter.Closed(value.Type) is TypeParameter parameter => [parameter],
            DefaultExpression value when TypeNameEmitter.Closed(value.Type) is var type
                && DefaultSynthesis.DeclarationWithDefault(type) is { } declaration
                => DefaultWitnesses.InputParameters(type, DefaultWitnesses.Of(declaration)),
            _ => [],
        };
    }

    private static IEnumerable<TypeParameter> CallDefaultReads(object node)
    {
        return Defaults(CallFactoryInputs(node)).Concat(node switch
        {
            InvocationExpression call when CallTypeArguments(call) is var (arguments, _, method)
                => DefaultWitnesses.CallInputParameters(method, WitnessReceiver(call), arguments),
            FunctionReferenceExpression reference => DefaultWitnesses.CallInputParameters(
                reference.Method, WitnessReceiver(reference), reference.TypeArguments),
            ExtensionPropertyAccessExpression property when ExtensionPropertyCalls.Getter(property) is { } getter => CallDefaultReads(getter),
            _ => [],
        });
    }

    private static IEnumerable<TypeParameter> PassedDefaults(object node)
    {
        return Defaults(HiddenInputs(node).Concat(node switch
        {
            InvocationExpression call when CallTypeArguments(call) is var (arguments, _, method)
                => DefaultWitnesses.CallInputs(method, WitnessReceiver(call), arguments),
            FunctionReferenceExpression reference => DefaultWitnesses.CallInputs(
                reference.Method, WitnessReceiver(reference), reference.TypeArguments),
            _ => [],
        })).Concat(node is ExtensionPropertyAccessExpression property && ExtensionPropertyCalls.Getter(property) is { } getter
            ? PassedDefaults(getter) : []);
    }

    private static IEnumerable<TypeParameter> Defaults(IEnumerable<ConstructorInput> inputs)
    {
        return inputs.Where(input => input.Factory is null).Select(input => TypeParameterReach.Written(input.Parameter));
    }

    internal static bool ReadsStoredDefaults(object body, ConcreteType owner)
    {
        using var within = new Enclosing(owner);
        var stored = DefaultWitnesses.Stored(owner);
        return stored.Count > 0 && BodyWalker.DescendantsAndSelf(body).SelectMany(PassedDefaults).Any(stored.Contains);
    }

    internal static IDisposable? CaptureDefaults(IReadOnlyList<TypeParameter> parameters, CSharpWriter writer)
    {
        if(parameters.Count == 0)
        {
            return null;
        }

        var enclosing = capturedDefaults;
        capturedDefaults = new HashSet<TypeParameter>(parameters, ReferenceEqualityComparer.Instance);
        var receiver = ReceiverSpelling.Carries ? ReceiverSpelling.This : "this";
        foreach(var parameter in parameters)
        {
            var name = DefaultConstraintWitness.Name(parameter);
            writer.WriteLine($"var {FactoryLocal(name)} = {receiver}.{name};");
        }

        return new DefaultCaptureScope(enclosing);
    }

    internal static string ReadDefault(TypeParameter parameter)
    {
        if((SlotReach.Default(parameter) ?? DefaultWitnesses.InStaticStorage(parameter)) is { } supplied)
        {
            return supplied;
        }

        parameter = TypeParameterReach.Written(parameter);
        var name = DefaultConstraintWitness.Name(parameter);
        if(capturedDefaults?.Contains(parameter) == true)
        {
            return FactoryLocal(name);
        }

        return ReceiverSpelling.CarriedType is { } receiver && Defaultability.DeclarationOf(receiver) is { } owner
            && DefaultWitnesses.Stored(owner).Contains(parameter)
            ? $"{ReceiverSpelling.This}.{name}"
            : name;
    }

    private sealed class DefaultCaptureScope(HashSet<TypeParameter>? enclosing) : IDisposable
    {
        public void Dispose()
        {
            capturedDefaults = enclosing;
        }
    }
}