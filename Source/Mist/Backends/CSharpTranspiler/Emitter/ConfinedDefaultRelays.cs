using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A conformer's copy of a default, or its qualified member, is private where its closing names a type that no assembly access can
/// widen, such as a protected type nested in a .NET base class, while a call may be written wherever that type is accessible. Such a
/// call names an internal relay, which takes each type the relay cannot name as a type argument. A cast to the closing
/// would box a struct and lose what the default writes to it, and would let a derived class answer for the copy. A C# property
/// takes no type argument, so the relay of one that is written returns a view whose property reads and writes the member.
/// Values pass through <c>object</c>, which a ref struct cannot, so one is read again in place as the same type.
/// </summary>
internal static class ConfinedDefaultRelays
{
    private const string Result = "ǀResult";
    private const string Input = "ǀInput";
    private const string Value = "ǀValue";
    private const string StructView = "(out _)";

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
            return Opened(RelayName(copy), slot, type, confined, named => substitution.Apply(closing.Apply(named, interner: null), interner: null));
        }

        return null;
    }

    public static string? QualifiedName(IMistType? receiver, object member)
    {
        var declaring = member switch
        {
            Method method when IsRelayed(method) => method.DeclaringType,
            Property property when IsRelayed(property) => property.DeclaringType,
            _ => null,
        };
        if(receiver is null || declaring is null)
        {
            return null;
        }

        var chain = ConformanceAnalyzer.ReceiverChain(DefaultSlots.ConcreteReceiver(receiver)).ToList();
        var (declared, _, substitution) = chain.Find(link => ReferenceEquals(link.Type, declaring));
        var type = chain is [(StructType absorbing, _, _), ..] ? absorbing : declared;
        if(type is null || IsWrittenWithin(type))
        {
            return null;
        }

        if(member is Property read)
        {
            return !Confines(type, read) ? null : $"{RelayName(read)}<{Passed(substitution.Apply(read.Type, interner: null), read.Name, type)}>"
                + (!IsViewed(type, read) ? "()" : $"{(type is StructType ? StructView : "()")}.{Value}");
        }

        return Confined(type, (Method)member) is not { } confined ? null
            : Opened(RelayName(member), (Method)member, type, confined, named => substitution.Apply(named, interner: null));
    }

    private static string Opened(string name, Method method, ConcreteType type, (List<Parameter> Parameters, bool Returned) confined, Func<IMistType, IMistType> closed)
    {
        var arguments = confined.Parameters.Select(parameter => parameter.Type).Concat(confined.Returned ? [method.ReturnType] : [])
            .Select(named => Passed(closed(named), method.Name, type));
        return $"{name}<{string.Join(", ", arguments)}";
    }

    private static string Passed(IMistType argument, string member, ConcreteType type)
    {
        var place = BodyEmitter.ImplicitReceiver ?? FieldReceiver.Emitting
            ?? (UnionSpecialization.CurrentMethod() is { } copy ? UnionSpecialization.HolderOf(copy.Method, copy.Arguments) : null);
        var user = (place as ConstructedType)?.Definition ?? place;
        if(ConfinedParts.Of(TypeNameEmitter.Closed(argument)).FirstOrDefault(part => !TypeNameEmitter.IsOpened(part)
            && (user is not MemberType owner || !UnionSpecialization.Admits(part, Accessibility.Private, owner))) is { } hidden)
        {
            EmissionDiagnostics.RefuseOnce(BackendDiagnostics.ConfinedMemberUse, new NameValue(member), DiagnosticSnapshot.Type(type, type.Name), DiagnosticSnapshot.Type(hidden, hidden.Name));
        }

        return TypeNameEmitter.Emit(argument);
    }

    public static bool IsOpen(string? name)
    {
        return name?.Contains('<', StringComparison.Ordinal) == true && !IsProperty(name);
    }

    public static bool IsProperty(string name)
    {
        return name.EndsWith(">()", StringComparison.Ordinal) || name.EndsWith($").{Value}", StringComparison.Ordinal);
    }

    /// <returns>
    /// The relay that stores a value passed to it, in place of the assignment to <paramref name="written"/>, or null. C# keeps no
    /// view of a struct across an await, and allows none of a ref struct.
    /// </returns>
    public static string? Storing(string written, bool awaits)
    {
        const string view = $"{StructView}.{Value}";
        return written.EndsWith(">()", StringComparison.Ordinal) ? written[..^2]
            : awaits && written.EndsWith(view, StringComparison.Ordinal) ? written[..^view.Length] : null;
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

        var name = copy.GeneratedName ?? (copy.RoutedClosing ? AbstractDispatch.ClosingRestatedName(method, copy.Closing) : OverloadNames.Spelled(method));
        Emit(method, RelayName(copy), name, confined, writer, diagnostics);
    }

    public static void EmitQualified(ConcreteType type, Method method, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(IsRelayed(method) && Confined(type, method) is { } confined)
        {
            Emit(method, RelayName(method), QualifiedCall.HiddenName(method), confined, writer, diagnostics);
        }
    }

    public static void EmitQualified(ConcreteType type, Property property, CSharpWriter writer)
    {
        if(!IsRelayed(property) || !Confines(type, property))
        {
            return;
        }

        var (name, relay, bound) = (QualifiedCall.HiddenName(property), RelayName(property), IsLent(property.Type) ? $" where {Result} : allows ref struct" : "");
        writer.WriteBlankLine();
        if(type is StructType && property.Setter is { IsInit: false })
        {
            writer.WriteLine($"internal {Result} {relay}<{Result}>({Result} value){bound} {{ this.{name} = {Taking(property.Type, Result, "value")}; return value; }}");
            writer.WriteBlankLine();
        }

        if(!IsViewed(type, property))
        {
            if(property.Getter is not null)
            {
                writer.WriteLine($"internal {Result} {relay}<{Result}>(){bound} {Returning(property.Type, $"this.{name}")}");
            }

            return;
        }

        var (self, view, isStruct) = (TypeNameEmitter.Emit(RespelledGroups.OpenOwner(type)), $"{relay}View<{Result}>", type is StructType);
        var location = type.IsReadonly ? "ref readonly" : "ref";
        writer.WriteLine($"internal {(isStruct ? "readonly ref struct" : "sealed class")} {view}({(isStruct ? $"{location} " : "")}{self} self){bound}");
        using(writer.Block())
        {
            if(isStruct)
            {
                writer.WriteLine($"private readonly {location} {self} self = ref self;");
            }

            var getter = property.Getter is null ? "" : $"get {Returning(property.Type, $"self.{name}")} ";
            writer.WriteLine($"public {Result} {Value} {{ {getter}set => self.{name} = {Taking(property.Type, Result, "value")}; }}");
        }

        var unscoped = $"[{TypeNames.Of("System.Diagnostics.CodeAnalysis.UnscopedRef")}] ";
        writer.WriteBlankLine();
        writer.WriteLine(isStruct ? $"{unscoped}internal ref {view} {relay}<{Result}>({unscoped}out {view} view){bound} {{ view = new({(type.IsReadonly ? "in" : "ref")} this); return ref view; }}"
            : $"internal {view} {relay}<{Result}>(){bound} => new(this);");
    }

    private static void Emit(
        Method method, string relay, string name, (List<Parameter> Parameters, bool Returned) confined, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var inputs = confined.Parameters.Index().ToDictionary(input => input.Item, input => $"{Input}{input.Index}");
        var signature = MethodEmitter.EmitSignature(method, diagnostics, relay,
            leadingTypeParameter: string.Join(", ", confined.Returned ? inputs.Values.Append(Result) : inputs.Values),
            erasure: new SignatureErasure(inputs, confined.Returned ? Result : null));
        var lent = inputs.Where(input => IsLent(input.Key.Type)).Select(input => input.Value).Concat(confined.Returned && IsLent(method.ReturnType) ? [Result] : []);
        var constraints = string.Concat(MethodEmitter.ConstraintLines(method).Concat(lent.Select(parameter => $"where {parameter} : allows ref struct")).Select(line => $" {line}"));
        var arguments = MethodEmitter.ForwardingArguments(method, spell: parameter =>
            inputs.TryGetValue(parameter, out var input) ? Taking(parameter.Type, input, IdentifierSpelling.Of(parameter.Name)) : null);
        var call = $"this.{name}{MethodEmitter.ForwardingTypeArguments(method)}({arguments})";

        writer.WriteBlankLine();
        writer.WriteLine($"{MemberModifierEmitter.Spell(Accessibility.Internal)}{signature}{constraints} "
            + (confined.Returned ? Returning(method.ReturnType, call) : $"=> {GenericReadonlyLoan.RefPrefix(method)}{call};"));
    }

    private static string Taking(IMistType type, string input, string name)
    {
        return IsLent(type) ? Reread(input, TypeNameEmitter.Emit(type), name) : $"({TypeNameEmitter.Emit(type)})(object){name}!";
    }

    private static string Returning(IMistType type, string call)
    {
        return IsLent(type) ? $"{{ var ǀreturned = {call}; return {Reread(TypeNameEmitter.Emit(type), Result, "ǀreturned")}; }}" : $"=> ({Result})(object){call}!;";
    }

    private static string Reread(string from, string to, string name)
    {
        var native = TypeNames.Of("System.Runtime.CompilerServices.Unsafe");
        return $"{native}.As<{from}, {to}>(ref {native}.AsRef(in {name}))";
    }

    private static bool IsLent(IMistType type)
    {
        return RefStructs.Is(TypeNameEmitter.Closed(type));
    }

    private static (List<Parameter> Parameters, bool Returned)? Confined(ConcreteType type, RestatedDefault copy)
    {
        return Confined(type, copy.Method, DefaultMemberDuplication.Closing(type, copy));
    }

    private static (List<Parameter> Parameters, bool Returned)? Confined(ConcreteType type, Method member)
    {
        return Confined(type, member, Closing(type, member.DeclaringType));
    }

    private static bool Confines(ConcreteType type, Property property)
    {
        return IsConfined(type, Closing(type, property.DeclaringType), property.Type);
    }

    private static TypeSubstitution Closing(ConcreteType type, MemberType? declaring)
    {
        return ConformanceAnalyzer.ReceiverChain(type).First(link => ReferenceEquals(link.Type, declaring)).Substitution;
    }

    private static bool IsConfined(ConcreteType type, TypeSubstitution closing, IMistType named)
    {
        return !UnionSpecialization.Admits(closing.Apply(named, interner: null), Accessibility.Internal, type);
    }

    private static (List<Parameter> Parameters, bool Returned)? Confined(ConcreteType type, Method method, TypeSubstitution closing)
    {
        var parameters = method.ParametersList.FindAll(parameter => IsConfined(type, closing, parameter.Type));
        var returned = IsConfined(type, closing, method.ReturnType);

        return (parameters.Count > 0 || returned)
            && parameters.TrueForAll(parameter => !parameter.IsFlattened && !LendingConvention.PassesLocation(parameter)
                && !BorrowedCarrier.PassesLoan(parameter, method) && !ArgumentKeywords.BorrowsByRef(parameter, method) && !AsyncLentLocations.TakesCell(method, parameter))
            && !(returned && method.Modifiers.IsRef)
            && MethodEmitter.SignatureTypes(method).Skip(method.ParametersList.Count + 1).All(constraint => !IsConfined(type, closing, constraint))
            ? (parameters, returned) : null;
    }

    private static Method? Slot(Method method)
    {
        var slot = method.SourceDeclaration ?? method;
        return slot is { Body: not null, Modifiers.IsStatic: false, DeclaringType: AbstractType }
            && !AbstractDispatch.Dispatched(slot) && IsForwardable(slot) ? slot : null;
    }

    private static bool IsRelayed(Method method)
    {
        return method is { ImplementedClosing: not null, Modifiers.IsStatic: false } && IsForwardable(method) && !AsyncStructReceiver.HasStorageForm(method);
    }

    private static bool IsRelayed(Property property)
    {
        return property is { ImplementedClosing: not null, Modifiers: { IsStatic: false, IsRef: false } }
            && !AsyncPromotion.IsPromoted(property.Getter) && !AsyncPromotion.IsPromoted(property.Setter);
    }

    private static bool IsViewed(ConcreteType type, Property property)
    {
        return property.Setter is { IsInit: false } && !IsLent(type);
    }

    private static bool IsForwardable(Method method)
    {
        return !UnionSpecialization.Specializes(method) && !method.TypeParametersList.Exists(parameter => parameter.IsPack)
            && !AsyncPromotion.IsPromoted(method) && !AsyncStructReceiver.NeedsCell(method);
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

    private static string RelayName(object qualified)
    {
        return $"{QualifiedCall.HiddenName(qualified)}_confined";
    }

    private static string RelayName(RestatedDefault copy)
    {
        var owner = (AbstractType)copy.Method.DeclaringType!;
        var identity = $"{owner.FullyQualifiedName}_{owner.MethodsList.IndexOf(copy.Method)}_{copy.GeneratedName}";
        return IdentifierSpelling.Generated($"__{copy.Method.Name}_confined", string.Concat(identity.Select(letter => char.IsLetterOrDigit(letter) ? letter : '_')));
    }
}