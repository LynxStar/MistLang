using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static HashSet<(TypeParameter Parameter, int Index)>? capturedFactories;

    internal static bool ReadsHiddenValues(object body)
    {
        return SlotRoutes.Carried(EnclosingType).Count > 0 || ReadsHiddenValues(body, new HashSet<Method>(ReferenceEqualityComparer.Instance));
    }

    private static bool ReadsHiddenValues(object body, HashSet<Method> followed)
    {
        return BodyWalker.DescendantsAndSelf(body).Any(node => node switch
        {
            TypeReferenceExpression reference => Mentions(reference.ReferencedType),
            InvocationExpression invocation when ReadsThroughLocal(invocation.Method, followed) || MentionsCallArguments(invocation) => true,
            FunctionReferenceExpression reference when ReadsThroughLocal(reference.Method, followed) || reference.TypeArguments.Any(Mentions) => true,
            ExtensionPropertyAccessExpression property when ExtensionPropertyCalls.Getter(property) is { } getter && MentionsCallArguments(getter) => true,
            Expression expression => Mentions(expression.Type),
            TypeTestPattern typeTest => Mentions(typeTest.NarrowedType),
            PropertyPattern property => Mentions(property.NarrowedType),
            _ => false,
        } || FactoryReads(node).Any() || DefaultReads(node).Any(DefaultWitnesses.IsWitnessed));
    }

    private static bool ReadsThroughLocal(Method? method, HashSet<Method> followed)
    {
        var declaration = method?.SourceDeclaration ?? method;
        return declaration is { DeclaringType: null, DeclaringBlock: null, Modifiers.IsStatic: true, Body: { } body }
            && followed.Add(declaration) && ReadsHiddenValues(body, followed);
    }

    private static bool MentionsCallArguments(InvocationExpression invocation)
    {
        return CallTypeArguments(invocation) is var (arguments, _, _) && arguments.Any(Mentions);
    }

    private static bool Mentions(IMistType type)
    {
        return TypeParameterReach.Collect(type).Any(parameter =>
            SlotRoutes.IsValueRouted(parameter) || ClosingWitnesses.IsWitnessed(parameter) || ClosingWitnesses.IsFactored(parameter));
    }

    internal static IReadOnlyList<ConstructorFactoryWitness> StructFactoryCaptures(object body, StructType? owner)
    {
        if(owner is null || ConstructorWitnesses.Stored(owner) is not { Count: > 0 } stored)
        {
            return [];
        }

        var nested = SlotReach.StructClosureNodes(body);
        return StoredFactoryReads(nested, stored, owner);
    }

    internal static bool ReadsStoredFactories(Expression expression, ConcreteType owner)
    {
        var stored = ConstructorWitnesses.Stored(owner);
        return stored.Count > 0 && StoredFactoryReads(BodyWalker.DescendantsAndSelf(expression), stored).Count > 0;
    }

    private static IReadOnlyList<ConstructorFactoryWitness> StoredFactoryReads(
        IEnumerable<object> nodes, IReadOnlyList<ConstructorFactoryWitness> stored, StructType? owner = null)
    {
        var reads = nodes.SelectMany(node => owner is not null && StaticHolders.ImplicitCallHolder(node, owner) is { } holder
                ? FactoryReads(node).Concat(StaticHolders.AbsorbingFactories(holder))
                : FactoryReads(node))
            .Select(read => (read.Parameter, read.Index)).ToHashSet();
        return [.. stored.Where(factory => reads.Contains((factory.Parameter, factory.Index)))];
    }

    private static IEnumerable<ConstructorFactoryWitness> FactoryReads(object node)
    {
        return node switch
        {
            NewExpression creation when ConstructorWitnesses.ForCreation(creation) is { } factory => [factory],
            NewExpression creation => ConstructorWitnesses.ReadsForCreation(creation.Type),
            DefaultExpression value => ConstructorWitnesses.ReadsForDefault(value.Type),
            ArrayCreationExpression storage => StructStamp.FactoryReads(storage.ElementType),
            StackallocExpression storage => StructStamp.FactoryReads(storage.ElementType),
            TypeReferenceExpression reference => ConstructorWitnesses.ReadsForCreation(reference.ReferencedType),
            InvocationExpression call when CallTypeArguments(call) is var (arguments, parameters, method)
                => CallFactoryReads(method, WitnessReceiver(call), parameters, arguments),
            FunctionReferenceExpression reference when CallTypeArguments(reference.Method, reference.TypeArguments) is var (arguments, parameters, method)
                => CallFactoryReads(method, reference.Receiver?.Type, parameters, arguments),
            ExtensionPropertyAccessExpression property when ExtensionPropertyCalls.Getter(property) is { } getter => FactoryReads(getter),
            _ => [],
        };
    }

    private static IEnumerable<ConstructorFactoryWitness> CallFactoryReads(
        Method method, IMistType? receiver, IReadOnlyList<TypeParameter> parameters, IReadOnlyList<IMistType> arguments)
    {
        var factories = ConstructorWitnesses.StaticParameters(method);
        var stored = factories.Count > 0 && method.DeclaringType is { } owner
            ? ConstructorWitnesses.ArgumentReads(factories, UnsafeReach.ClosedOwner(owner, receiver ?? owner))
            : [];
        return stored.Concat(ConstructorWitnesses.ArgumentReads(parameters, arguments));
    }

    private static IMistType? WitnessReceiver(InvocationExpression invocation)
    {
        return invocation.Receiver is MemberAccessExpression reached ? reached.Receiver.Type : invocation.Method?.DeclaringType;
    }

    internal static IDisposable? EnterFactoryCaptures(IReadOnlyList<ConstructorFactoryWitness> factories, CSharpWriter writer)
    {
        if(factories.Count == 0)
        {
            return null;
        }

        var enclosing = capturedFactories;
        capturedFactories = factories.Select(factory => (factory.Parameter, factory.Index)).ToHashSet();
        // Copy the delegate alone so a nested callable does not capture a struct receiver.
        foreach(var factory in factories)
        {
            var name = ConstructorWitnesses.Name(factory);
            writer.WriteLine($"var {FactoryLocal(name)} = this.{name};");
        }

        return new FactoryCaptureScope(enclosing);
    }

    internal static string ReadFactory(ConstructorFactoryWitness factory)
    {
        var name = ConstructorWitnesses.Name(factory);
        return SlotReach.AbsorbingFactory(factory)
            ?? (capturedFactories?.Contains((factory.Parameter, factory.Index)) == true ? FactoryLocal(name) : name);
    }

    private static string FactoryLocal(string name)
    {
        return $"ǀ{name}";
    }

    private sealed class FactoryCaptureScope(HashSet<(TypeParameter Parameter, int Index)>? enclosing) : IDisposable
    {
        public void Dispose()
        {
            capturedFactories = enclosing;
        }
    }
}