using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// A value crossing between Mist's structural <c>func</c> and a CLR delegate that names the same
/// signature -- <c>Predicate</c>, <c>Comparison</c>, <c>RequestDelegate</c>.
/// <para>
/// Mist treats the two as one type, holding the CLR delegate by the function shape its <c>Invoke</c>
/// describes, so nothing in the model distinguishes the sides. C# does: a delegate converts to
/// another delegate of identical signature only through a CONSTRUCTION, never implicitly. So the
/// crossing is materialised at the sites the emitter already knows a target type for, exactly as
/// <see cref="RegexLowering"/> materialises its own.
/// </para>
/// </summary>
internal static class DelegateLowering
{
    public static bool NeedsConstruction(IMistType source, IMistType? target)
    {
        return target is not null
            && IsNominal(source) != IsNominal(target)
            && DelegateShape.Of(source) is { } from
            && DelegateShape.Of(target) is { } to
            && DelegateShape.SameShape(from, to)
            ;
    }

    public static IMistType? ClrDelegate(Expression value, IMistType? target)
    {
        return value is not (LambdaExpression or FunctionReferenceExpression)
            && value.Type is not FunctionType { ClrDelegateType: not null }
            && Remembered(target) is { } nominal
            && !TypeIdentity.Same(value.Type, nominal)
            && DelegateShape.Of(value.Type) is { } held
            && DelegateShape.SameShape(held, (FunctionType)target!)
                ? nominal
                : null;
    }

    public static bool IsAlready(Expression value, IMistType? target)
    {
        return target is not null
            && (Remembered(target) is { } taken
                ? TypeIdentity.Same(value.Type, taken)
                : Remembered(ClrResult(value)) is { } answered && TypeIdentity.Same(answered, target));
    }

    private static IMistType? Remembered(IMistType? type)
    {
        return type is FunctionType { ClrDelegateType: { } nominal and not (ErrorType or NotProjectedType) } ? nominal : null;
    }

    private static IMistType? ClrResult(Expression value)
    {
        var declared = value switch
        {
            InvocationExpression { Method: { Modifiers.IsClrProjected: true } method } => (method.SourceDeclaration ?? method).ReturnType,
            MemberAccessExpression { Member: PropertyResult { Property: { Modifiers.IsClrProjected: true } property } } => property.Type,
            MemberAccessExpression { Member: FieldResult { Field: { Modifiers.IsClrProjected: true } field } } => field.Type,
            _ => null,
        };

        return Remembered(declared) is null ? null : value.Type;
    }

    /// <summary>
    /// A type that remembers its CLR delegate is already that delegate in C#, and a lambda or a method group converts
    /// by itself, so wrapping either would only change the identity of the delegate that arrives.
    /// </summary>
    public static bool CrossesEntering(Expression value, IMistType? slot)
    {
        return value is not (LambdaExpression or FunctionReferenceExpression)
            && value.Type is not FunctionType { ClrDelegateType: not null }
            && slot is not FunctionType { ClrDelegateType: not null }
            && NeedsConstruction(value.Type, slot);
    }

    private static bool IsNominal(IMistType type)
    {
        return type is not IFunctionType;
    }
}