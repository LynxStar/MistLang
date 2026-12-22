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

        // A constructor factory emits a lambda even when the call is outside a source closure.
        var reads = SlotReach.StructClosureNodes(body, includeFunctionReferences: true).SelectMany(DefaultReads)
            .Concat(BodyWalker.DescendantsAndSelf(body).SelectMany(node => FillsInPlace(node) ? DefaultReads(node) : FactoryDefaultReads(node)))
            .ToHashSet(ReferenceEqualityComparer.Instance);
        return [.. stored.Where(reads.Contains)];
    }

    internal static IEnumerable<TypeParameter> DefaultReads(object node)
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
            ArrayCreationExpression storage => StructStamp.DefaultReads(storage.ElementType),
            InvocationExpression call when CallTypeArguments(call) is var (arguments, _, method)
                => DefaultWitnesses.CallInputParameters(method, WitnessReceiver(call), arguments).Concat(FactoryDefaultReads(call)),
            FunctionReferenceExpression reference => DefaultWitnesses.CallInputParameters(
                reference.Method, reference.Receiver?.Type ?? reference.Method.DeclaringType, reference.TypeArguments).Concat(FactoryDefaultReads(reference)),
            ExtensionPropertyAccessExpression property when ExtensionPropertyCalls.Getter(property) is { } getter => DefaultReads(getter),
            _ => [],
        };
    }

    private static IEnumerable<TypeParameter> FactoryDefaultReads(object node)
    {
        return CallFactoryInputs(node).Where(input => input.Factory is null).Select(input => input.Parameter);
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