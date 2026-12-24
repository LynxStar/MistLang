using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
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

        var closures = StoredFactoryReads(SlotReach.StructClosureNodes(body), stored, owner);
        var nested = ConstructorWitnesses.Factories(NestedInputs(body)).Select(read => (TypeParameterReach.Written(read.Parameter), read.Index)).ToHashSet();
        return nested.Count == 0 ? closures
            : [.. stored.Where(factory => closures.Contains(factory) || nested.Contains((factory.Parameter, factory.Index)))];
    }

    internal static bool ReadsStoredFactories(object body, ConcreteType owner)
    {
        using var within = new Enclosing(owner);
        var stored = ConstructorWitnesses.Stored(owner);
        return stored.Count > 0 && StoredFactoryReads(BodyWalker.DescendantsAndSelf(body), stored).Count > 0;
    }

    internal static HiddenKinds OwnHiddenReads(Method method)
    {
        using var types = TypeNameEmitter.Unsubstituted();
        using var declared = ConstructorWitnesses.DeclaredScope();

        if(method.Body is not { } body)
        {
            return HiddenKinds.None;
        }

        using var within = method.DeclaringType is { } declaring ? new Enclosing(declaring) : null;
        var factories = ConstructorWitnesses.StaticParameters(method);
        var defaults = DefaultWitnesses.StaticParameters(method).Where(DefaultConstraintWitness.Constrains).ToHashSet(ReferenceEqualityComparer.Instance);
        var nodes = BodyWalker.DescendantsAndSelf(body).Where(node => node is not TypeReferenceExpression).ToList();

        return (factories.Count > 0 && StoredFactoryReads(nodes, factories).Count > 0 ? HiddenKinds.Factories : HiddenKinds.None)
            | (defaults.Count > 0 && nodes.SelectMany(node => Defaults(HiddenInputs(node))).Any(defaults.Contains) ? HiddenKinds.Defaults : HiddenKinds.None);
    }

    private static IReadOnlyList<ConstructorFactoryWitness> StoredFactoryReads(
        IEnumerable<object> nodes, IReadOnlyList<ConstructorFactoryWitness> stored, StructType? owner = null)
    {
        var reads = nodes.SelectMany(node => owner is not null && StaticHolders.ImplicitCallHolder(node, owner) is { } holder
                ? FactoryReads(node).Concat(StaticHolders.AbsorbingFactories(holder))
                : FactoryReads(node))
            .Select(read => (TypeParameterReach.Written(read.Parameter), read.Index)).ToHashSet();
        return [.. stored.Where(factory => reads.Contains((factory.Parameter, factory.Index)))];
    }

    private static IEnumerable<ConstructorFactoryWitness> FactoryReads(object node)
    {
        return ConstructorWitnesses.Factories(node is TypeReferenceExpression reference
            ? ConstructorWitnesses.CreationInputs(reference.ReferencedType) : HiddenInputs(node));
    }

    private static IEnumerable<ConstructorInput> HiddenInputs(object node)
    {
        return node switch
        {
            NewExpression creation => ConstructorWitnesses.CreationInputs(creation),
            DefaultExpression value => ConstructorWitnesses.DefaultInputs(value.Type),
            ArrayCreationExpression storage => StructStamp.FactoryInputs(storage.ElementType),
            StackallocExpression storage => StructStamp.FactoryInputs(storage.ElementType),
            _ => CallFactoryInputs(node).Concat(CallDefaultInputs(node)),
        };
    }

    private static IEnumerable<ConstructorInput> CallDefaultInputs(object node)
    {
        return node switch
        {
            InvocationExpression call when CallTypeArguments(call) is var (arguments, _, method)
                => DefaultWitnesses.CallInputs(method, WitnessReceiver(call), arguments),
            FunctionReferenceExpression reference => DefaultWitnesses.CallInputs(
                reference.Method, WitnessReceiver(reference), reference.TypeArguments),
            ExtensionPropertyAccessExpression property when ExtensionPropertyCalls.Getter(property) is { } getter => CallDefaultInputs(getter),
            _ => [],
        };
    }

    private static IEnumerable<ConstructorInput> NestedInputs(object body)
    {
        return BodyWalker.DescendantsAndSelf(body)
            .SelectMany(node => HiddenInputs(node).Where(input => input.Nested || node is FunctionReferenceExpression).Concat(WitnessStampInputs(node)));
    }

    private static IEnumerable<ConstructorInput> WitnessStampInputs(object node)
    {
        return WitnessArguments(node).Where(argument => StructStamp.HoldsByValue(argument) || (Unaliased(TypeNameEmitter.Closed(argument)) is var closed && (DeclaresDefault(closed) || StructStamp.KeepsWitnessInStatics(closed))))
            .SelectMany(StructStamp.FactoryInputs);
    }

    private static IEnumerable<IMistType> WitnessArguments(object node)
    {
        return node switch
        {
            InvocationExpression call when CallTypeArguments(call) is var (arguments, parameters, _)
                => WitnessArguments(parameters, arguments).Concat(WitnessArguments(call.Type)),
            FunctionReferenceExpression reference when CallTypeArguments(reference.Method, reference.TypeArguments) is var (arguments, parameters, _)
                => WitnessArguments(parameters, arguments),
            ExtensionPropertyAccessExpression property when ExtensionPropertyCalls.Getter(property) is { } getter => WitnessArguments(getter),
            TypeReferenceExpression reference => WitnessArguments(reference.ReferencedType),
            TypeTestPattern test => WitnessArguments(test.NarrowedType),
            PropertyPattern pattern => WitnessArguments(pattern.NarrowedType),
            Expression expression => WitnessArguments(expression.Type),
            _ => [],
        };
    }

    private static IEnumerable<IMistType> WitnessArguments(IMistType type)
    {
        return SlotSensitivity.Constructed(type).SelectMany(closing => closing.Definition is IHasTypeParameters generic
            ? WitnessArguments(generic.TypeParametersList, closing.TypeArguments) : []);
    }

    private static IEnumerable<IMistType> WitnessArguments(IReadOnlyList<TypeParameter> parameters, IReadOnlyList<IMistType> arguments)
    {
        return parameters.Zip(arguments).Where(pair => ClosingWitnesses.IsWitnessed(pair.First)).Select(pair => pair.Second);
    }

    internal static bool NeedsClosedConstruction(Method method, TypeSubstitution substitution)
    {
        return method.Body is { } body && BodyWalker.DescendantsAndSelf(body)
            .SelectMany(node => node is NewExpression creation ? ConstructorWitnesses.CreationInputs(creation) : CallFactoryInputs(node))
            .Any(input => input.Factory is not null && ReferenceEquals(input.Parameter.DeclaringType, method.DeclaringType)
                && input.Parameter.DeclaringMethod is null && ConstructorWitnesses.NeedsConstructionInputs(substitution.Apply(input.Parameter, interner: null)));
    }

    private static IEnumerable<ConstructorInput> CallFactoryInputs(object node)
    {
        return node switch
        {
            InvocationExpression call when CallTypeArguments(call) is var (arguments, parameters, method)
                => CallFactoryInputs(method, WitnessReceiver(call), parameters, arguments),
            FunctionReferenceExpression reference when CallTypeArguments(reference.Method, reference.TypeArguments) is var (arguments, parameters, method)
                => CallFactoryInputs(method, WitnessReceiver(reference), parameters, arguments),
            ExtensionPropertyAccessExpression property when ExtensionPropertyCalls.Getter(property) is { } getter => CallFactoryInputs(getter),
            Expression expression when OperatorMethods.HiddenCall(expression) is var (called, owner)
                => (OperatorMethods.TakesFactories(called) ? CallFactoryInputs(called, owner, [], []) : []).Concat(
                    OperatorMethods.TakesDefaults(called) ? DefaultWitnesses.CallInputs(called, owner, []) : []),
            _ => [],
        };
    }

    private static IEnumerable<ConstructorInput> CallFactoryInputs(
        Method method, IMistType? receiver, IReadOnlyList<TypeParameter> parameters, IReadOnlyList<IMistType> arguments)
    {
        var factories = ConstructorWitnesses.StaticParameters(method);
        var stored = factories.Count > 0 && method.DeclaringType is { } owner
            ? ConstructorWitnesses.ArgumentInputs(factories, UnsafeReach.ClosedOwner(owner, receiver ?? owner))
            : [];
        return method.DeclaringType?.Assembly.Kind == MistAssemblyKind.Ambient || method.Modifiers.IsIntrinsic
            ? stored : stored.Concat(ConstructorWitnesses.ArgumentInputs(parameters, arguments));
    }

    private static IMistType? WitnessReceiver(InvocationExpression invocation)
    {
        return invocation.Receiver is MemberAccessExpression reached ? reached.Receiver.Type : BareOwner(invocation.Method);
    }

    private static IMistType? WitnessReceiver(FunctionReferenceExpression reference)
    {
        return reference.Receiver?.Type ?? BareOwner(reference.Method);
    }

    internal static IMistType? BareOwner(Method? method)
    {
        return method is { Modifiers.IsStatic: true, DeclaringType: { } declaring } && InheritedOwner(declaring) is { } inherited ? inherited : method?.DeclaringType;
    }

    internal static ConstructedType? InheritedOwner(MemberType declaring)
    {
        var caller = EnclosingType ?? FieldReceiver.Emitting;
        for(var type = (caller as ConstructedType)?.Definition ?? caller; type is MemberType member && !ReferenceEquals(member, declaring); type = member.DeclaringType)
        {
            if(SlotRoutes.ClosingFrom(member, declaring) is { } inherited)
            {
                return inherited;
            }
        }

        return null;
    }

    internal static bool NamesAbsorbedStatic(FunctionReferenceExpression reference)
    {
        return reference is { Receiver: null, Method: { DeclaringType: StructType { TypeParametersList: { Count: > 0 } parameters } declaring } method }
            && !ReferenceEquals(BareOwner(method), declaring)
            && parameters.TrueForAll(parameter => ReferenceEquals(TypeNameEmitter.Closed(parameter), parameter));
    }

    internal static IDisposable? EnterFactoryCaptures(IReadOnlyList<ConstructorFactoryWitness> factories, CSharpWriter writer)
    {
        if(factories.Count == 0)
        {
            return null;
        }

        var enclosing = capturedFactories;
        capturedFactories = factories.Select(factory => (factory.Parameter, factory.Index)).ToHashSet();
        var receiver = ReceiverSpelling.Carries ? ReceiverSpelling.This : "this";
        // Copy the delegate alone so a nested callable does not capture a struct receiver.
        foreach(var factory in factories)
        {
            var name = ConstructorWitnesses.Name(factory);
            writer.WriteLine($"var {FactoryLocal(name)} = {receiver}.{name};");
        }

        return new FactoryCaptureScope(enclosing);
    }

    internal static string ReadFactory(ConstructorFactoryWitness factory)
    {
        var name = ConstructorWitnesses.Name(factory);
        return SlotReach.Factory(factory) ?? ConstructorWitnesses.InStaticStorage(factory)
            ?? (capturedFactories?.Contains((TypeParameterReach.Written(factory.Parameter), factory.Index)) == true ? FactoryLocal(name) : name);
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