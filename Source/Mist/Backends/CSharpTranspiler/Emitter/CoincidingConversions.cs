using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// Two conversions of a generic type that one closing gives a single C# signature while Mist still tells them apart:
/// out of a type declaring conversions to <c>T</c> and to <c>string?</c>, closed at <c>string</c>, only the first
/// answers a <c>string</c> (cast-operators Requirements 7.6 and 7.8), but C# reads no annotation and finds both. Each
/// such operator has a method beside it that applies it where the type is open and C# still has one answer, and a use
/// at a closing where they coincide calls that. The operator itself stays, for the closings and the conversions C#
/// applies on its own.
/// </summary>
internal static class CoincidingConversions
{
    public static bool MayCoincide(CastOperator cast)
    {
        return IsPlain(cast) && cast.DeclaringType is ConcreteType { TypeParametersList.Count: > 0 } declaring
            && declaring.CastOperatorsList.Exists(other => !ReferenceEquals(other, cast) && IsPlain(other)
                && MayMeet(cast.TargetType, other.TargetType) && MayMeet(cast.SourceParameter.Type, other.SourceParameter.Type));
    }

    public static string? Call(CastOperator? called, IMistType converted, TypeSubstitution closing, string argument)
    {
        if(called is null)
        {
            return null;
        }

        var declared = OperatorMethods.Declared(called);

        if(!MayCoincide(declared))
        {
            return null;
        }

        var signature = Signature(declared, closing);

        return ((ConcreteType)declared.DeclaringType!).CastOperatorsList.Exists(other =>
                !ReferenceEquals(other, declared) && IsPlain(other) && Signature(other, closing) == signature)
            ? $"{TypeNameEmitter.EmitNamed(OperatorMethods.Owner(declared, converted, closing))}.{Name(declared)}({argument})"
            : null;
    }

    public static void Emit(CastOperator cast, CSharpWriter writer)
    {
        if(!MayCoincide(cast))
        {
            return;
        }

        var target = TypeNameEmitter.Emit(cast.TargetType);

        writer.WriteBlankLine();
        writer.WriteLine($"{MemberModifierEmitter.Emit(cast.Modifiers, emitReadonly: false)}{target} {Name(cast)}({TypeNameEmitter.Emit(cast.SourceParameter.Type)} value)");
        using(writer.Block())
        {
            writer.WriteLine($"return ({target})value;");
        }
    }

    private static string Name(CastOperator cast)
    {
        return $"__mistConversion{((ConcreteType)cast.DeclaringType!).CastOperatorsList.IndexOf(cast)}";
    }

    private static bool IsPlain(CastOperator cast)
    {
        return cast is { Modifiers.IsIntrinsic: false, CopiesClone: false, ClonesThrough: null }
            && !OperatorMethods.Applies(cast) && !CastLowering.ByLocation(cast) && !AsyncOperators.Applies(cast);
    }

    private static string Signature(CastOperator cast, TypeSubstitution closing)
    {
        using var unannotated = TypeNameEmitter.Oblivious();

        return $"{TypeNameEmitter.Emit(closing.Apply(cast.SourceParameter.Type, interner: null))}->{TypeNameEmitter.Emit(closing.Apply(cast.TargetType, interner: null))}";
    }

    private static bool MayMeet(IMistType left, IMistType right)
    {
        left = Present(left);
        right = Present(right);

        return left is TypeParameter || right is TypeParameter
            || (left is ConstructedType first && right is ConstructedType second
                ? ReferenceEquals(first.Definition, second.Definition) && first.TypeArguments.Zip(second.TypeArguments).All(pair => MayMeet(pair.First, pair.Second))
                : (left is ITupleType or UnionType or IFunctionType && right is ITupleType or UnionType or IFunctionType)
                    || ConversionRelation.IsIdentity(left, right));
    }

    private static IMistType Present(IMistType type)
    {
        var written = BodyEmitter.Unaliased(type);

        return OptionalUnion.InnerType(written) is { } inner ? BodyEmitter.Unaliased(inner) : written;
    }
}