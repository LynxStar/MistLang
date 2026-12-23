using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A member that awaits is emitted as a method of its own, static wherever a struct holds it, so an absorbed body
/// reaches that method rather than the C# accessor or constructor. Each opens the call through its receiver, which a
/// static method takes as the default its accessor is found by.
/// </summary>
internal sealed partial class UnsafeReach
{
    public static string? Suspending(Expression target, PropertyAccessor accessor, Func<Expression, string> render)
    {
        var (declaring, modifiers) = AsyncAccessors.Member(target) switch
        {
            Property property => (property.DeclaringType, property.Modifiers),
            Indexer indexer => (indexer.DeclaringType, indexer.Modifiers),
            _ => (null, default),
        };
        if(current is not { } reach || declaring is null)
        {
            return null;
        }

        var held = AsyncAccessorReceiver.ExplicitReceiver(target);
        var receiverType = held is null ? reach.receiver : reach.Held(held);
        if(reach.Reaches(Narrowest(accessor, null, modifiers.Accessibility), modifiers.IsStatic, declaring, receiverType))
        {
            return null;
        }

        var name = reach.accessors.Suspending(AsyncAccessors.Member(target)!, accessor, Owner(declaring, modifiers.IsStatic, receiverType, reach.result));
        return $"{name}({Leading(declaring, modifiers.IsStatic || declaring is StructType, held is null ? null : () => render(held))}";
    }

    public static string? Factory(NewExpression creation, bool hasArguments)
    {
        return current is { } reach && creation.Constructor is { DeclaringType: ConcreteType owner } constructor
            && !reach.Reaches(constructor.Modifiers.Accessibility, isStatic: true, owner, null)
            ? $"{reach.accessors.Factory(constructor, owner, creation.Type)}({Leading(owner, isStatic: true, null)}{(hasArguments ? ", " : "")}"
            : null;
    }

    public static string? Celled(Method method, Expression? receiver, IReadOnlyList<IMistType> typeArguments)
    {
        if(current is not { absorbs: true } reach || receiver is null || !reach.IsRefused(method, reach.Held(receiver)))
        {
            return null;
        }

        var name = reach.accessors.Method(method, Owner(method.DeclaringType!, isStatic: false, reach.Held(receiver), reach.result), celled: true);
        var arguments = typeArguments.Count == 0 ? "" : $"<{string.Join(", ", typeArguments.Select(TypeNameEmitter.Emit))}>";
        return $"{name}{arguments}({Leading(method.DeclaringType, isStatic: true, null)}, ";
    }
}