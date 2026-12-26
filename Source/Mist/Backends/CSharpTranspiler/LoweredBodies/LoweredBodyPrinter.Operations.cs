using System.Globalization;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Lowering;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.LoweredBodies;

internal sealed partial class LoweredBodyPrinter
{
    private string Operand(Operand operand)
    {
        return operand switch
        {
            Constant constant => Literal(constant),
            LocalValue value => NameOf(value.Local),
            Place place => Place(place, writes: false),
            _ => Unspelled($"printer: operand {operand.GetType().Name}"),
        };
    }

    /// <summary>
    /// An operand where C# will apply a member access or a prefix operator to it. Only a constant needs parentheses.
    /// </summary>
    private string Atom(Operand operand)
    {
        return operand is Constant ? $"({Operand(operand)})" : Operand(operand);
    }

    private string Unspelled(string reason)
    {
        Refuse(reason);
        return "default!";
    }

    private string Literal(Constant constant)
    {
        return (constant.Kind, constant.Value) switch
        {
            (ConstantKind.SourceText, string text) => $"\"{text}\"",
            (ConstantKind.Value, string text) => $"\"{text}\"",
            (ConstantKind.Value, bool flag) => flag ? "true" : "false",
            (ConstantKind.Value, float number) => $"{number.ToString("R", CultureInfo.InvariantCulture)}f",
            (ConstantKind.Value, double number) => Double(number),
            (ConstantKind.Value, decimal number) => $"{number.ToString(CultureInfo.InvariantCulture)}m",
            (ConstantKind.Value, char letter) => letter is >= ' ' and <= '~' and not ('\'' or '\\' or '"') ? $"'{letter}'" : $"'\\u{(int)letter:X4}'",
            (ConstantKind.Value, { } value) when IntegralConstant.Of(value) is { } integral => Integer(integral, constant.Type),
            (ConstantKind.Absent, _) => Absent(constant),
            _ => Unspelled($"printer: constant {constant.Kind} {constant.Value?.GetType().Name ?? "null"}"),
        };
    }

    private static string Double(double number)
    {
        var text = number.ToString("R", CultureInfo.InvariantCulture);
        return text.Contains('.') || text.Contains('E') ? text : text + ".0";
    }

    private static string Integer(Int128 value, IMistType type)
    {
        var digits = value.ToString(CultureInfo.InvariantCulture);
        var spelled = (TypeClasses.Unaliased(type) as MemberType)?.Name switch
        {
            "UInt64" => $"{digits}UL",
            "Int64" => $"{digits}L",
            "UInt32" => $"{digits}U",
            _ => digits,
        };
        return value < 0 ? $"({spelled})" : spelled;
    }

    private string Place(Place stored, bool writes)
    {
        switch(stored)
        {
            case LocalPlace local:
                return NameOf(local.Local);

            case MemberPlace { Field: { } field } member:
                CheckField(field, writes);
                return $"{Atom(member.Holder)}.{StoredField.Name(field)}";

            case MemberPlace { Property: { } property } member:
                CheckProperty(property, member.Holder.Type);
                var name = member.Storage ? BackingStorage.Slot(property) : IdentifierSpelling.Of(property.Name);
                return $"{Atom(member.Holder)}.{name}";

            case StaticPlace { Field: { } field } place:
                CheckField(field, writes);
                return $"{TypeNameEmitter.EmitNamed(place.Holder ?? field.DeclaringType!)}.{StoredField.Name(field)}";

            case StaticPlace { Property: { } property } place:
                CheckProperty(property, place.Holder ?? property.DeclaringType!);
                return $"{TypeNameEmitter.EmitNamed(place.Holder ?? property.DeclaringType!)}.{IdentifierSpelling.Of(property.Name)}";

            case PayloadPlace payload:
                return Payload(payload, writes);

            default:
                return Unspelled($"printer: place {stored.GetType().Name}");
        }
    }

    private void CheckField(Field field, bool writes)
    {
        if(StaticHolders.IsHeld(field, field.DeclaringType) || AbsorbedStorage.Place(field) is not null)
        {
            Refuse("printer: field kept in a static holder or absorbed storage");
        }

        if(field.DeclaringType is { PackedRegions.Count: > 0 } or StructType { BaseType: not null })
        {
            Refuse("printer: field of a packed or derived struct");
        }

        if(writes && field.Modifiers.IsStatic)
        {
            Refuse("printer: write to a static field");
        }
    }

    private void CheckProperty(Property property, IMistType holder)
    {
        if(StaticHolders.IsHeld(property, property.DeclaringType) || ConstructionLowering.TracksPropertyStorage(property)
            || QualifiedCall.Name(holder, property) is not null || QualifiedCall.ThroughConstraint(holder, property) is not null
            || ClosingProperties.IsKeyed(property) || property.DeclaringType is StructType { BaseType: not null })
        {
            Refuse("printer: property that is held, tracked, renamed or keyed");
        }
    }

    private string Operation(Operation operation)
    {
        switch(operation)
        {
            case StorageDefault fill:
                return DefaultSynthesis.StorageZero(fill.Type) ?? Unspelled("printer: no storage default");

            case Copy copy:
                return Operand(copy.Value);

            case Read read:
                return Place(read.Place, writes: false);

            case UnaryOperation unary:
                var prefixed = $"{(unary.Kind == UnaryOperatorKind.Negate ? "-" : "!")}{Atom(unary.Operand)}";
                // C# forces: it computes small integers as int, so the result is cast back to the type Mist gave it.
                return NarrowArithmetic.Promotes(unary.Type) ? NarrowArithmetic.Spell(unary.Type, prefixed) : prefixed;

            case BinaryOperation binary:
                return Binary(binary);

            case Call call:
                return Call(call);

            case Construct construct:
                return Construct(construct);

            case GetProperty get:
                return GetProperty(get);

            case Mist.Lowering.Convert convert:
                return Convert(convert);

            case Test test:
                return Test(test);

            default:
                return Unspelled($"printer: operation {operation.GetType().Name}");
        }
    }

    private string Binary(BinaryOperation binary)
    {
        var symbol = binary.Kind switch
        {
            BinaryOperatorKind.Add or BinaryOperatorKind.Concatenate => "+",
            BinaryOperatorKind.Subtract => "-",
            BinaryOperatorKind.Multiply => "*",
            BinaryOperatorKind.Divide => "/",
            BinaryOperatorKind.Modulo => "%",
            BinaryOperatorKind.Equal => "==",
            BinaryOperatorKind.NotEqual => "!=",
            BinaryOperatorKind.LessThan => "<",
            BinaryOperatorKind.GreaterThan => ">",
            BinaryOperatorKind.LessThanOrEqual => "<=",
            BinaryOperatorKind.GreaterThanOrEqual => ">=",
            _ => null,
        };

        if(symbol is null)
        {
            return Unspelled($"printer: operator {binary.Kind}");
        }

        var arithmetic = binary.Kind is BinaryOperatorKind.Add or BinaryOperatorKind.Subtract or BinaryOperatorKind.Multiply
            or BinaryOperatorKind.Divide or BinaryOperatorKind.Modulo;
        if(binary.Kind is BinaryOperatorKind.Divide or BinaryOperatorKind.Modulo
            && binary.Right is Constant { Value: { } divisor } && IntegralConstant.Of(divisor) == 0)
        {
            // C# refuses to compile an integer division by a constant zero; the existing emitter hides the constant.
            return Unspelled("printer: division by a constant zero");
        }

        var text = $"{Operand(binary.Left)} {symbol} {Operand(binary.Right)}";
        if(arithmetic && binary.Left is Constant && binary.Right is Constant)
        {
            // C# forces: it folds constants at compile time and refuses a fold that overflows. Mist wraps.
            text = $"unchecked({text})";
        }

        // C# forces: small integers are computed as int, so the result is cast back to the type Mist gave it.
        return arithmetic && NarrowArithmetic.Promotes(binary.Type) ? NarrowArithmetic.Spell(binary.Type, text) : text;
    }

    private string Convert(Mist.Lowering.Convert convert)
    {
        var value = Operand(convert.Value);
        return convert.Kind switch
        {
            ConvertKind.Retype or ConvertKind.Upcast => value,
            ConvertKind.Widen or ConvertKind.Number or ConvertKind.Narrow => $"(({TypeNameEmitter.Emit(convert.Type)})({value}))",

            // The same three spellings the existing emitter uses in a hole: as is, by the invariant culture, or through
            // the runtime helper for composites.
            ConvertKind.Text => InvariantCulture.Fixes(convert.Value.Type)
                ? "$\"{" + value + "}\""
                : InvariantCulture.Text(Atom(convert.Value), convert.Value.Type),
            _ => Lifting(convert, value) ?? Unspelled($"printer: conversion {convert.Kind}"),
        };
    }

    private string Arguments(Method? callee, IReadOnlyList<LoweredArgument> arguments)
    {
        var spelled = new List<string>();
        foreach(var argument in arguments)
        {
            var text = Operand(argument.Value);
            if(argument.Parameter is { } parameter)
            {
                var prefix = argument.Passing == ArgumentPassing.Reference ? "ref " : "";
                if(ArgumentKeywords.Prefix(parameter, callee, argument.Value.Type) != prefix)
                {
                    Refuse("printer: argument passed by location or with a borrow marker");
                }

                text = prefix + text;

                if(BorrowedCarrier.PassesLoan(parameter, callee, argument.Slot))
                {
                    Refuse("printer: argument lent as the storage of an optional or a union");
                }

                if(ConstructionLowering.PassesAliases(parameter.Type) || ConstructionLowering.PassesAliases(argument.Slot))
                {
                    Refuse("printer: argument that carries construction state");
                }

                // Console output of a value typed unknown goes through the invariant text, as the existing emitter writes it.
                if(InvariantCulture.Writes(callee, parameter) && InvariantCulture.WritesText(argument.Value.Type))
                {
                    text = InvariantCulture.Written(Atom(argument.Value), argument.Value.Type);
                }
            }

            spelled.Add(text);
        }

        return string.Join(", ", spelled);
    }

    private string Call(Call call)
    {
        var callee = call.Method;
        if(IntrinsicCalls.Respells(callee) || (callee.IsSupplied && !IntrinsicSupply.Supplies(callee)) || InvariantCulture.FormatsItself(callee)
            || StoredLists.IsMember(callee) || ClrCatch.Is(callee))
        {
            Refuse("printer: intrinsic call the backend respells");
        }

        if(ConstructionLowering.TracksCall(callee) || ConstructionLowering.TracksAbstractDispatch(callee))
        {
            Refuse("printer: call that passes construction state");
        }

        if(AsyncPromotion.IsPromoted(callee) || AsyncPromotion.EmitsAsync(callee) || AsyncStructReceiver.NeedsCell(callee) || AsyncStructReceiver.HasStorageForm(callee))
        {
            Refuse("printer: call to a member the backend made async");
        }

        var receiverType = call.Receiver?.Type ?? call.Holder ?? callee.DeclaringType!;
        if(HiddenBaseCall.ReceiverType(receiverType, callee) is not null || NativeDefaultCall.ReceiverType(receiverType, callee) is not null
            || QualifiedCall.Name(receiverType, callee) is not null || QualifiedCall.Through(receiverType, callee) is not null)
        {
            Refuse("printer: call the backend renames or casts its receiver for");
        }

        if(ExtensionCalls.Carrier(callee) is not null || callee.DeclaringType is StructType { BaseType: not null })
        {
            Refuse("printer: extension carrier or derived struct call");
        }

        var declared = OverloadNames.Of(callee) ?? callee.Name;
        var name = IdentifierSpelling.Of(declared);
        if(call.TypeArguments.Count > 0)
        {
            // The copy's name comes from the closed type arguments on the node, whichever body the call is written in.
            var copy = TypeNameEmitter.SpecializedCallName(call.TypeArguments, callee.TypeParametersList, out var closed, declared);
            if(copy is null || closed != call.TypeArguments.Count)
            {
                Refuse("printer: call to a generic method that is not one copy per closing");
            }

            name = copy ?? name;
        }

        var target = call.Receiver is null ? TypeNameEmitter.EmitNamed(call.Holder ?? callee.DeclaringType!) : Atom(call.Receiver);
        return $"{target}.{name}({Arguments(callee, call.Arguments)})";
    }

    private string Construct(Construct construct)
    {
        var type = construct.Type;
        var constructor = construct.Constructor;
        if(constructor is not null && (AsyncConstruction.Applies(constructor) || ConstructionLowering.TracksConstructor(constructor)
            || ChainGuards.Factory(constructor) is not null || OverloadNames.Marker(constructor) is not null
            || ContextKeyWitnesses.Keys(constructor).Count > 0 || (constructor.IsSupplied && !IntrinsicSupply.Supplies(constructor))))
        {
            Refuse("printer: construction the backend routes through a factory, marker or tracker");
        }

        if(construct.Origin is NewExpression { IsLeftToCSharp: true })
        {
            Refuse("printer: construction whose constructor the backend picks");
        }

        if(constructor is null && ConstructionLowering.TracksStructFields(type))
        {
            Refuse("printer: tracked struct construction");
        }

        if(RegexLowering.Is(type) || DefaultSynthesis.UnwrittenDefault(type) is not null || ConstructionLowering.Carries(type))
        {
            Refuse("printer: construction of a type with backend-made defaults or state");
        }

        if(Defaultability.DeclarationOf(type) is { } declaration && DefaultWitnesses.ConstructionArguments(declaration, type) is not { Count: 0 })
        {
            Refuse("printer: construction that takes hidden default witnesses");
        }

        return $"new {TypeNameEmitter.EmitNamed(type)}({Arguments(constructor, construct.Arguments)})";
    }

    private string GetProperty(GetProperty get)
    {
        var property = get.Property;
        var holder = get.Receiver?.Type ?? get.Holder ?? property.DeclaringType!;
        CheckProperty(property, holder);
        if((get.Origin is Expression read && AsyncAccessors.IsUse(read)) || AsyncPromotion.IsPromoted(property.Getter)
            || (property.IsSupplied && (IntrinsicCalls.RespellsProperty(property.Name, holder) || !IntrinsicSupply.Supplies(property))))
        {
            Refuse("printer: property the backend makes async or respells");
        }

        var target = get.Receiver is null ? TypeNameEmitter.EmitNamed(get.Holder ?? property.DeclaringType!) : Atom(get.Receiver);
        return $"{target}.{IdentifierSpelling.Of(property.Name)}";
    }

    private string Test(Test test)
    {
        return test is { Kind: TestKind.IsType, Tested: { } tested }
            ? $"({Atom(test.Value)} is {TypeNameEmitter.Emit(tested)})"
            : Asking(test) ?? Unspelled($"printer: test {test.Kind}");
    }

    private void PrintRelease(Place target)
    {
        var action = DropInsertion.HasReturnStep(target.Type) ? DropInsertion.ReturnStep : DropInsertion.ExitAction(target.Type);
        var value = Place(target, writes: false);
        if(action == "Dispose")
        {
            value = $"(({TypeNames.Of("System.IDisposable")}){value})";
        }

        writer.WriteLine($"{value}.{action}();");
    }
}