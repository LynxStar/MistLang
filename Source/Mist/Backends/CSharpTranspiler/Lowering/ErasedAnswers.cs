using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Members C# would take as the implementation of a default they do not answer, because the two Mist signatures differ
/// only in what the emitted C# leaves out, such as an array's length, or only in their constraints
/// (<see cref="ConformanceAnswers.AddsOverload"/>).
/// </summary>
internal static class ErasedAnswers
{
    public static bool TakeOver(ConcreteType type, Method slot, TypeSubstitution substitution)
    {
        return slot is { Body: not null, Modifiers.IsStatic: false }
            && ConformanceAnalyzer.ReceiverChain(type).Any(link => link.Type.MethodsList.Exists(member =>
                (member.Modifiers.Accessibility != Accessibility.Private || type is StructType || ReferenceEquals(link.Type, type))
                && (Takes(slot, substitution, member, link.Substitution)
                    || (InterfaceHiding.SameMethodSignature(slot, substitution, member, link.Substitution)
                        && ConformanceAnswers.AddsOverload(slot, member, substitution, link.Substitution, type)))));
    }

    public static bool Takes(Method slot, TypeSubstitution slotSubstitution, Method member, TypeSubstitution substitution)
    {
        return member is { ImplementedClosing: null, Modifiers.IsStatic: false }
            && slot.Name == member.Name
            && OverloadSignature.Of(slot, slotSubstitution, interner: null, exactPassing: true) is { } wanted
            && OverloadSignature.Of(member, substitution, interner: null, exactPassing: true) is { } written && wanted != written
            && OverloadNames.Spelled(slot) == OverloadNames.Spelled(member)
            && (ReadsAlike(slot, slotSubstitution, member, substitution) || InterfaceHiding.SameOverload(slot, slotSubstitution, member, substitution));
    }

    /// <summary>
    /// Whether C# could resolve a struct's calls by one name differently from the binder, because an overload beside the
    /// default, or the default itself, leaves a slot out of its C# signature. A generic struct meets that only at some closings.
    /// </summary>
    public static bool Rechosen(StructType type, Method slot, IEnumerable<Method> publicDefaults)
    {
        return ConformanceAnalyzer.ReceiverChain(type).SelectMany(link => link.Type.MethodsList).Concat(publicDefaults).Any(method =>
            AbsorbedOverloads.Rivals(method, slot) && ErasedSlots.Rechosen(method, slot) && OverloadNames.Spelled(method) == OverloadNames.Spelled(slot));
    }

    private static bool ReadsAlike(Method slot, TypeSubstitution slotSubstitution, Method member, TypeSubstitution substitution)
    {
        using var signing = TypeNameEmitter.Signing();
        return InterfaceHiding.SameMethodSignature(slot, slotSubstitution, member, substitution);
    }

    /// <summary>
    /// The closing a call on a class reaches a default through where the class that lists it keeps no public copy, since
    /// an inherited member has the copy's C# signature.
    /// </summary>
    public static IMistType? Closing(IMistType? receiver, Method? selected)
    {
        if(receiver is null || (selected?.SourceDeclaration ?? selected) is not { Body: not null, Modifiers.IsStatic: false, DeclaringType: AbstractType } slot
            || DefaultSlots.ConcreteReceiver(receiver) is not { } concrete
            || (concrete is ConstructedType constructed ? constructed.Definition : concrete) is not ClassType { BaseType: not null })
        {
            return null;
        }

        foreach(var (type, _, substitution) in ConformanceAnalyzer.ReceiverChain(concrete))
        {
            if(DefaultMemberDuplication.For(type, type.MethodsList).Find(entry => !entry.RoutedClosing && ReferenceEquals(entry.Method, slot)) is { } copy)
            {
                return copy.Explicit && TakeOver(type, slot, DefaultMemberDuplication.Closing(type, copy)) ? substitution.Apply(copy.Closing, interner: null) : null;
            }
        }

        return null;
    }
}