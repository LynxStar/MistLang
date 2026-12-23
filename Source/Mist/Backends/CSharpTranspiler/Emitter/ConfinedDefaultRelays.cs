using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A conformer's copy of a default is private where its closing names a type that no assembly access can widen, such as
/// a protected type nested in a .NET base class, while a call may be written wherever that type is accessible. Such a
/// call names an internal relay, which takes each type the relay cannot name as a type argument. A cast to the closing
/// would box a struct and lose what the default writes to it, and would let a derived class answer for the copy.
/// </summary>
internal static class ConfinedDefaultRelays
{
    private const string Result = "ǀResult";
    private const string Input = "ǀInput";

    /// <returns>The relay's name with its type argument list left open for <see cref="Close"/>, or null.</returns>
    public static string? Name(IMistType? receiver, object? selected, IMistType? selectedClosing)
    {
        if(receiver is null || selected is not Method method || Slot(method) is not { } slot)
        {
            return null;
        }

        foreach(var (type, _, substitution) in ConformanceAnalyzer.ReceiverChain(DefaultSlots.ConcreteReceiver(receiver)))
        {
            var copies = DefaultMemberDuplication.For(type, DefaultMemberDuplication.Emitted(type)).FindAll(entry => IsNamed(entry) && ReferenceEquals(entry.Method, slot));
            var copy = selectedClosing is null ? copies.FirstOrDefault()
                : type is StructType ? copies.Find(entry => ContextKeys.Same(substitution.Apply(entry.Closing, interner: null), selectedClosing))
                : null;
            if(copy is null && (copies.Count == 0 || selectedClosing is not null))
            {
                continue;
            }

            if(copy is null || IsWrittenWithin(type) || Confined(type, copy) is not { } confined)
            {
                return null;
            }

            var closing = DefaultMemberDuplication.Closing(type, copy);
            var arguments = confined.Parameters.Select(parameter => parameter.Type).Concat(confined.Returned ? [slot.ReturnType] : [])
                .Select(named => TypeNameEmitter.Emit(substitution.Apply(closing.Apply(named, interner: null), interner: null)));
            return $"{RelayName(copy)}<{string.Join(", ", arguments)}";
        }

        return null;
    }

    public static bool IsOpen(string? name)
    {
        return name?.Contains('<', StringComparison.Ordinal) == true;
    }

    public static string Close(string typeArguments)
    {
        return typeArguments.Length == 0 ? ">" : $", {typeArguments[1..]}";
    }

    public static void Emit(ConcreteType type, RestatedDefault copy, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(!IsNamed(copy) || Slot(copy.Method) is not { } method || Confined(type, copy) is not { } confined)
        {
            return;
        }

        var inputs = confined.Parameters.Index().ToDictionary(input => input.Item, input => $"{Input}{input.Index}");
        var signature = MethodEmitter.EmitSignature(method, diagnostics, RelayName(copy),
            leadingTypeParameter: string.Join(", ", confined.Returned ? inputs.Values.Append(Result) : inputs.Values),
            erasure: new SignatureErasure(inputs, confined.Returned ? Result : null));
        var constraints = string.Concat(MethodEmitter.ConstraintLines(method).Select(line => $" {line}"));
        var arguments = MethodEmitter.ForwardingArguments(method, spell: parameter =>
            inputs.ContainsKey(parameter) ? $"({TypeNameEmitter.Emit(parameter.Type)})(object){IdentifierSpelling.Of(parameter.Name)}!" : null);
        var name = copy.GeneratedName ?? (copy.RoutedClosing ? AbstractDispatch.ClosingRestatedName(method, copy.Closing) : OverloadNames.Spelled(method));
        var call = $"this.{name}{MethodEmitter.ForwardingTypeArguments(method)}({arguments})";

        writer.WriteBlankLine();
        writer.WriteLine($"{MemberModifierEmitter.Spell(Accessibility.Internal)}{signature}{constraints} => "
            + $"{(confined.Returned ? $"({Result})(object)" : GenericReadonlyLoan.RefPrefix(method))}{call}{(confined.Returned ? "!" : "")};");
    }

    private static (List<Parameter> Parameters, bool Returned)? Confined(ConcreteType type, RestatedDefault copy)
    {
        var (method, closing) = (copy.Method, DefaultMemberDuplication.Closing(type, copy));
        var parameters = method.ParametersList.FindAll(parameter => isConfined(parameter.Type));
        var returned = isConfined(method.ReturnType);

        return (parameters.Count > 0 || returned)
            && !UnionSpecialization.Specializes(type)
            && parameters.TrueForAll(parameter => !parameter.IsFlattened && !LendingConvention.PassesLocation(parameter)
                && !BorrowedCarrier.PassesLoan(parameter, method) && !ArgumentKeywords.BorrowsByRef(parameter, method) && !AsyncLentLocations.TakesCell(method, parameter))
            && !(returned && method.Modifiers.IsRef)
            && MethodEmitter.SignatureTypes(method).Skip(method.ParametersList.Count + 1).All(constraint => !isConfined(constraint))
            ? (parameters, returned) : null;

        bool isConfined(IMistType named)
        {
            return !UnionSpecialization.Admits(closing.Apply(named, interner: null), Accessibility.Internal, type);
        }
    }

    private static Method? Slot(Method method)
    {
        var slot = method.SourceDeclaration ?? method;
        return slot is { Body: not null, Modifiers.IsStatic: false, DeclaringType: AbstractType }
            && !AbstractDispatch.Dispatched(slot) && !UnionSpecialization.Specializes(slot) && !slot.TypeParametersList.Exists(parameter => parameter.IsPack)
            && !AsyncPromotion.IsPromoted(slot) && !AsyncStructReceiver.NeedsCell(slot) ? slot : null;
    }

    private static bool IsNamed(RestatedDefault copy)
    {
        return copy is { Explicit: false, NeedsAsyncStorage: false };
    }

    private static bool IsWrittenWithin(ConcreteType type)
    {
        var written = BodyEmitter.ImplicitReceiver;
        for(var place = ((written as ConstructedType)?.Definition ?? written) as MistType; place is not null; place = place.DeclaringType)
        {
            if(ReferenceEquals(place, type))
            {
                return true;
            }
        }

        return false;
    }

    private static string RelayName(RestatedDefault copy)
    {
        var owner = (AbstractType)copy.Method.DeclaringType!;
        var identity = $"{owner.FullyQualifiedName}_{owner.MethodsList.IndexOf(copy.Method)}_{copy.GeneratedName}";
        return IdentifierSpelling.Generated($"__{copy.Method.Name}_confined", string.Concat(identity.Select(letter => char.IsLetterOrDigit(letter) ? letter : '_')));
    }
}