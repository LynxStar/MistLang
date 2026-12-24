using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The companions of default-bodied slots that take a view by value. One C# interface for every closing spells such a slot with
/// the nominal closing, which refuses the other objects a view holds, so the companion takes <c>object</c> and a call handing a
/// view names it. A type that lists the abstract answers the companion again beside each slot, since C# would keep a base's answer.
/// </summary>
internal static class ViewSlots
{
    public static bool Has(Method slot)
    {
        return slot is { Body: not null, TypeParametersList.Count: 0, Modifiers: { IsStatic: false, IsAsync: false, IsRef: false }, DeclaringType: AbstractType contract }
            && UnionSpecialization.TakesViews(contract)
            && OverloadNames.Of(slot) is null && ContextKeyWitnesses.Keys(slot).Count == 0
            && !AbstractDispatch.Dispatched(slot) && !ConstructionLowering.TracksAbstractDispatch(slot) && !SlotOptionals.Closes(slot)
            && !IsOpen(slot.ReturnType) && slot.ParametersList.TrueForAll(parameter => !parameter.Modifier.IsRef) && slot.ParametersList.Exists(parameter => IsOpen(parameter.Type));
    }

    public static string? CallName(Method? method, IMistType? receiver)
    {
        var held = receiver is null ? null : OptionalUnion.InnerType(receiver) ?? receiver;
        return held is not null && (method?.SourceDeclaration ?? method) is { } slot && Has(slot) && SlotLift.Definition(held) is AbstractType
            && AbstractInheritance.Reached([held], interner: null).Any(each => ReferenceEquals(each.Definition, slot.DeclaringType) && TakesView(slot, each.Substitution))
                ? Name(slot) : null;
    }

    public static void EmitContract(Method slot, CSharpWriter writer)
    {
        var arguments = slot.ParametersList.Select(parameter => IsOpen(parameter.Type) ? $"({TypeNameEmitter.Emit(parameter.Type)}){Spelled(parameter)}!" : Spelled(parameter));
        writer.WriteLine($"{Signature(slot, Name(slot))} => {OverloadNames.Spelled(slot)}({string.Join(", ", arguments)});");
    }

    public static void EmitAnswers(
        ConcreteType type, AbstractType contract, string interfaceName, TypeSubstitution closing, Func<Method, Method?> forwarded, CSharpWriter writer, ref bool anyEmitted)
    {
        foreach(var slot in contract.MethodsList.Where(slot => Has(slot) && TakesView(slot, closing)))
        {
            var views = slot.ParametersList.FindAll(parameter => IsView(parameter, closing));
            using var closed = TypeNameEmitter.Substituting(closing, abstractSignature: true);
            var signature = Signature(slot, $"{interfaceName}.{Name(slot)}");
            TypeEmitter.SeparateMember(writer, ref anyEmitted);
            if((forwarded(slot) ?? Restated(type, slot)) is { } answer)
            {
                SlotBridgeBody.Emit(type, answer, writer, signature, OverloadNames.Spelled(answer), arguments(slot, views), slot);
                continue;
            }

            writer.WriteLine($"{signature} => (({interfaceName})this).{OverloadNames.Spelled(slot)}({arguments(slot, views: null)});");
        }

        string arguments(Method slot, List<Parameter>? views)
        {
            return string.Join(", ", slot.ParametersList.Select(parameter => !IsOpen(parameter.Type) ? Spelled(parameter)
                : views?.Contains(parameter) == true ? Spelled(parameter)
                : $"({TypeNameEmitter.EmitNominal(closing.Apply(parameter.Type, interner: null))}){Spelled(parameter)}!"));
        }
    }

    private static bool TakesView(Method slot, TypeSubstitution closing)
    {
        return slot.ParametersList.Exists(parameter => IsView(parameter, closing));
    }

    private static bool IsView(Parameter parameter, TypeSubstitution closing)
    {
        return IsOpen(parameter.Type) && UnknownClosings.Of(closing.Apply(parameter.Type, interner: null)) is not null;
    }

    private static Method? Restated(ConcreteType type, Method slot)
    {
        return DefaultMemberDuplication.For(type, DefaultMemberDuplication.Emitted(type))
            .Find(entry => ReferenceEquals(entry.Method, slot) && entry is { Explicit: false, RoutedClosing: false, GeneratedName: null })?.Method;
    }

    private static string Signature(Method slot, string name)
    {
        var parameters = slot.ParametersList.Select(parameter => $"{(IsOpen(parameter.Type) ? "object?" : TypeNameEmitter.Emit(parameter.Type))} {Spelled(parameter)}");
        return $"{MethodEmitter.EmitReturnType(slot)} {name}({string.Join(", ", parameters)})";
    }

    private static string Name(Method slot)
    {
        return IdentifierSpelling.Generated(slot.Name, $"view{((AbstractType)slot.DeclaringType!).MethodsList.IndexOf(slot)}");
    }

    private static string Spelled(Parameter parameter)
    {
        return IdentifierSpelling.Of(parameter.Name);
    }

    private static bool IsOpen(IMistType type)
    {
        return TypeParameterReach.Carried(type).Count > 0;
    }
}