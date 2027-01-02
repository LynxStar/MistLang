using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Model.Scopes;

internal sealed class MethodGroupFacts(IMistType? receiver, TypeInterner? nativeSlotInterner) : IMethodGroupFacts
{
    private readonly IMistType? concrete = receiver is null ? null : DefaultSlots.ConcreteReceiver(receiver);

    public LookupReceiverKind Receiver => concrete switch
    {
        null => LookupReceiverKind.None,
        ConcreteType or ConstructedType { Definition: ConcreteType } => LookupReceiverKind.Concrete,
        TypeParameter or AbstractType or ConstructedType { Definition: AbstractType } => LookupReceiverKind.Open,
        _ => LookupReceiverKind.Other,
    };

    public string? SignatureOf(MethodCandidate candidate)
    {
        return OverloadSignature.Of(Declared(candidate), TypeSubstitution.Empty, null, exactPassing: nativeSlotInterner is not null);
    }

    public string? ClosedSignatureOf(MethodCandidate candidate)
    {
        return OverloadSignature.Of(Declared(candidate), ThroughReceiver(candidate), interner: null);
    }

    public string? PathSignatureOf(MethodCandidate candidate)
    {
        return OverloadSignature.Of(Declared(candidate), TypeSubstitution.ForPath(null, Path(candidate), null), null);
    }

    public IReadOnlyList<string> ConditionsOf(MethodCandidate candidate)
    {
        return [.. OverloadSignature.Conditions(Declared(candidate))];
    }

    public IReadOnlyList<string> ConditionsAlongPath(MethodCandidate candidate)
    {
        return [.. OverloadSignature.Conditions(Declared(candidate), ThroughReceiver(candidate))];
    }

    public bool AreSetApart(MethodCandidate left, MethodCandidate right)
    {
        return InheritedConditions.SetApart(Declared(left), Declared(right)) || InheritedConditions.ApartFromDefault(Declared(left), Declared(right));
    }

    public bool AreRelated(MethodCandidate left, MethodCandidate right)
    {
        return OverloadResolution.Related(Declared(left).DeclaringType, Declared(right).DeclaringType);
    }

    public bool FillsSlot(MethodCandidate candidate)
    {
        return ConformanceAnswers.FillsSlot(CloneDerivation.Empty, concrete!, Declared(candidate));
    }

    public IMistType ClosedOwnerOf(MethodCandidate candidate)
    {
        return ThroughReceiver(candidate).Apply(candidate.Path![^1], interner: null);
    }

    public bool AreSameClosing(IMistType left, IMistType right)
    {
        return ContextKeys.Same(left, right);
    }

    public bool HasCompetingAnswers(MethodCandidate candidate)
    {
        return DefaultSlots.Answering(CloneDerivation.Empty, concrete!, Declared(candidate)).Count > 1;
    }

    public bool NeedsNamedClosing(MethodCandidate candidate, IMistType closing)
    {
        return ConformerOverloads(Declared(candidate), closing)
            || AbstractDefaultCallAnalyzer.Ambiguous(CloneDerivation.Empty, Declared(candidate), concrete!).Count > 0;
    }

    public IReadOnlyList<NativeFill> NativeFillsOf(MethodCandidate candidate)
    {
        return [.. NativeSlotFills.Of((ConcreteType)candidate.Owner!, nativeSlotInterner!)
            .Where(fill => fill.Filler.Member is Method)
            .Select(fill => new NativeFill((Method)fill.Filler.Member, (Method)fill.Slot.Member))];
    }

    public IReadOnlyList<IMethod> HiddenBy(MethodCandidate candidate)
    {
        return [.. NativeSlotFills.HiddenProjectedMethods(Declared(candidate), nativeSlotInterner!)];
    }

    public IMethod? OverriddenBy(MethodCandidate candidate)
    {
        return Declared(candidate) is { NativeOverride: not null } method ? NativeSlotFills.OverriddenMethod(method, nativeSlotInterner!) : null;
    }

    public IMethod AtClosing(IMethod method, IMistType closing)
    {
        return ((Method)method).AtDefaultClosing(closing);
    }

    public IMethod ForConstraintPath(IMethod method)
    {
        return ((Method)method).ForConstraintPath();
    }

    /// <summary>
    /// A class that declares its own overload of a default at the same arity exposes that overload alone under the
    /// name, so a call that selects the default has to say which closing answers it even where only one is left. So does a
    /// call on any type whose own members answer the default's other closings, since the slot alone names all of them.
    /// </summary>
    private bool ConformerOverloads(Method slot, IMistType closing)
    {
        var arity = ValuePack.Expand(slot.ParametersList, TypeSubstitution.ForReceiver(closing as ConstructedType), interner: null).Count;
        var conformer = ConformanceAnalyzer.ReceiverChain(concrete!).FirstOrDefault(link =>
            AbstractInheritance.Reached(link.Type.BaseAbstractTypes, interner: null)
                .Any(reached => ContextKeys.Same(link.Substitution.Apply(reached.Type, interner: null), closing)));

        return conformer.Type is ClassType type && type.MethodsList.Exists(member =>
            member.ImplementedClosing is null && member.Name == slot.Name && member.ParametersList.Count == arity);
    }

    private TypeSubstitution ThroughReceiver(MethodCandidate candidate)
    {
        return TypeSubstitution.ForPath(receiver as ConstructedType, Path(candidate), interner: null);
    }

    private static IReadOnlyList<ConstructedType>? Path(MethodCandidate candidate)
    {
        return (IReadOnlyList<ConstructedType>?)candidate.Path;
    }

    private static Method Declared(MethodCandidate candidate)
    {
        return (Method)candidate.Method;
    }
}