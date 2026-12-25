using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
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
            .Concat(StampDefaultReads(body))
            .Select(DefaultWitnesses.Declared)
            .ToHashSet(ReferenceEqualityComparer.Instance);
        return [.. stored.Where(reads.Contains)];
    }

    internal static IEnumerable<TypeParameter> DefaultReads(object node)
    {
        return DirectDefaultReads(node).Concat(node is NewExpression or DefaultExpression or ArrayCreationExpression or StackallocExpression ? Defaults(HiddenInputs(node)) : CallDefaultReads(node));
    }

    private static IEnumerable<TypeParameter> DirectDefaultReads(object node)
    {
        return node switch
        {
            DefaultExpression or NewExpression when TypeNameEmitter.Closed(((Expression)node).Type) is var stored && (stored is ITupleType || DefaultSynthesis.IsUnwritten(stored))
                => StoredDefaultReads(((Expression)node).Type),
            NewExpression creation when Unaliased(TypeNameEmitter.Closed(creation.Type)) is var product
                && Defaultability.DeclarationOf(product) is { } declaration
                => DefaultWitnesses.InputParameters(product, DefaultWitnesses.ConstructionOf(declaration)),
            DefaultExpression value when TypeNameEmitter.Closed(value.Type) is TypeParameter parameter => DefaultWitnesses.Read(parameter),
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

    private static IEnumerable<TypeParameter> Defaults(IEnumerable<ConstructorInput> inputs)
    {
        return inputs.Where(input => input.Factory is null).Select(input => DefaultWitnesses.Declared(input.Parameter));
    }

    internal static bool ReadsStoredDefaults(object body, ConcreteType owner)
    {
        using var within = new Enclosing(owner);
        var stored = DefaultWitnesses.Stored(owner);
        return stored.Count > 0 && BodyWalker.DescendantsAndSelf(body).SelectMany(node => Defaults(HiddenInputs(node))).Any(stored.Contains);
    }

    internal static HashSet<TypeParameter> DefaultsRead(AbstractType owner)
    {
        using var within = Within(owner);
        var bodies = owner.MethodsList.Where(method => !method.Modifiers.IsStatic).Select(method => method.Body).OfType<Block>().ToList();

        return [.. bodies.SelectMany(BodyWalker.DescendantsAndSelf).SelectMany(DefaultReads)
            .Concat(bodies.SelectMany(body => Defaults(NestedInputs(body)))).Concat(bodies.SelectMany(StampDefaultReads))
            .Select(DefaultWitnesses.Declared)];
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

        parameter = DefaultWitnesses.Declared(parameter);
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