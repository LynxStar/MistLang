using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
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
            NewExpression creation when ConstructionFactory(creation) is not null => true,
            TypeReferenceExpression reference => Mentions(reference.ReferencedType),
            InvocationExpression invocation when ReadsThroughLocal(invocation.Method, followed) || MentionsCallArguments(invocation) => true,
            FunctionReferenceExpression reference when ReadsThroughLocal(reference.Method, followed) || reference.TypeArguments.Any(Mentions) => true,
            ExtensionPropertyAccessExpression property when ExtensionPropertyCalls.Getter(property) is { } getter && MentionsCallArguments(getter) => true,
            Expression expression => Mentions(expression.Type),
            TypeTestPattern typeTest => Mentions(typeTest.NarrowedType),
            PropertyPattern property => Mentions(property.NarrowedType),
            _ => false,
        } || ImplicitFactoryReads(node).Any());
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

    private static ConstructorFactoryWitness? ConstructionFactory(NewExpression creation)
    {
        return TypeNameEmitter.Closed(creation.Type) is TypeParameter parameter
            ? ConstructorWitnesses.For(parameter, creation.ParameterTypes ?? creation.Arguments.Select(argument => argument.Type).ToList())
            : null;
    }

    internal static IReadOnlyList<ConstructorFactoryWitness> StructFactoryCaptures(object body, StructType? owner)
    {
        if(owner is null || ConstructorWitnesses.Stored(owner) is not { Count: > 0 } stored)
        {
            return [];
        }

        var parameters = BodyWalker.DescendantsAndSelf(body, false,
                static (node, nested) => nested || node is LambdaExpression or LocalFunctionStatement or AsyncBlockExpression)
            .Where(entry => entry.State)
            .SelectMany(entry => FactoryParameters(entry.Node).Concat(ImplicitFactoryReads(entry.Node)))
            .ToHashSet();
        return [.. stored.Where(factory => parameters.Contains(factory.Parameter))];
    }

    private static IEnumerable<TypeParameter> FactoryParameters(object node)
    {
        return node switch
        {
            NewExpression creation when ConstructionFactory(creation) is { } factory => [factory.Parameter],
            NewExpression creation when TypeNameEmitter.Closed(creation.Type) is ConstructedType closing => TypeParameterReach.Collect(closing),
            TypeReferenceExpression reference => TypeParameterReach.Collect(reference.ReferencedType),
            InvocationExpression invocation when CallTypeArguments(invocation) is var (arguments, _, _) => arguments.SelectMany(TypeParameterReach.Collect),
            FunctionReferenceExpression reference => reference.TypeArguments.SelectMany(TypeParameterReach.Collect),
            _ => [],
        };
    }

    private static IEnumerable<TypeParameter> ImplicitFactoryReads(object node)
    {
        return node switch
        {
            InvocationExpression { Method: { } method } call => StaticFactoryReads(method, WitnessReceiver(call)),
            FunctionReferenceExpression reference => StaticFactoryReads(reference.Method, reference.Receiver?.Type),
            DefaultExpression value when TypeNameEmitter.Closed(value.Type) is { } type
                && Defaultability.DeclarationOf(type) is { } declaration
                => ConstructorWitnesses.ArgumentParameters(ConstructorWitnesses.Stored(declaration), type),
            _ => [],
        };
    }

    private static IEnumerable<TypeParameter> StaticFactoryReads(Method method, IMistType? receiver)
    {
        var factories = ConstructorWitnesses.StaticParameters(method);
        return factories.Count > 0 && method.DeclaringType is { } owner
            ? ConstructorWitnesses.ArgumentParameters(factories, UnsafeReach.ClosedOwner(owner, receiver ?? owner))
            : [];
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
        return capturedFactories?.Contains((factory.Parameter, factory.Index)) == true ? FactoryLocal(name) : name;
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