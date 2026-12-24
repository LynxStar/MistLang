using Mist.Backends.CSharpTranspiler.Lowering;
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
/// The slots of a class whose answer C# would not reach by its own interface mapping, each forwarded explicitly to the
/// member <see cref="ConformanceAnswers.Method"/> chose. C# maps an interface member, for a class that lists the interface,
/// to the first public member of the same name and C# signature it meets from the class upward, and otherwise keeps what a
/// base class or the interface's own body gives. The same walk is made here over the names and signatures the emitter
/// writes, so the comparison holds whatever makes the two differ: a length or a nullable annotation C# drops, a result a
/// promoted body changes, a hidden parameter a slot carries. Where the walk does not end at the chosen member the class
/// says so itself, since nothing a derived class or a later overload adds can then change the answer. A slot another
/// emitter has already answered in this class body is left alone, as is an abstract the program did not write.
/// </summary>
internal static class ChosenAnswerEmitter
{
    public static void Emit(ClassType type, int bodyStart, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted,
        IReadOnlyCollection<(Method Slot, string Signature)> explicitDispatchers, IReadOnlyList<IMistType> reimplemented, VariadicUseRegistry? uses)
    {
        var listed = ConformanceAnalyzer.ReachedTypes(SlotLift.Reached(type).Concat(reimplemented), interner: null, type)
            .Where(entry => entry.Abstract.Assembly?.Kind != MistAssemblyKind.Ambient
                && type.DerivedCloneConformance?.FullyQualifiedName != entry.Type.FullyQualifiedName)
            .DistinctBy(entry => entry.Type.FullyQualifiedName, StringComparer.Ordinal)
            .ToList();

        if(listed.Count == 0)
        {
            return;
        }

        var fillers = ConformanceAnalyzer.Fillers(type).ToList();
        var chain = ConformanceAnalyzer.ReceiverChain(type).Select(link => new Link(link.Type, link.Substitution)).ToList();
        var bridged = new HashSet<string>(StringComparer.Ordinal);
        string? written = null;

        foreach(var (reached, definition, substitution) in listed)
        {
            var interfaceName = TypeNameEmitter.Emit(SlotLift.Base(reached, type) ?? reached);

            foreach(var slot in definition.MethodsList)
            {
                if(slot.Modifiers.IsStatic || explicitDispatchers.Any(dispatch => ReferenceEquals(dispatch.Slot, slot))
                    || SlotBridgeEmitter.Owns(type, reached, slot, substitution) || PackSlotBridgeEmitter.Arguments(slot, substitution) is not null
                    || ConformanceAnswers.Method(slot, substitution, fillers, mappings: null, interner: null, type, reached) is not { Member: { ImplementedClosing: null } member } answer
                    || ConformanceAnswers.Mapped(type, reached, slot, substitution, member, interner: null) is not null
                    || CSharpChooses(type, chain, slot, answer))
                {
                    continue;
                }

                written ??= writer.ToString()[bodyStart..];

                foreach(var arguments in UnionSpecialization.CopiesOf(slot, member))
                {
                    using var copy = TypeEmitter.Copying(slot, member, arguments);
                    if(!SlotBridgeBody.Signatures(type, slot, member, interfaceName, substitution, uses).Exists(written.Contains))
                    {
                        SlotBridgeBody.EmitForwarder(type, slot, member, interfaceName, substitution, bridged, writer, diagnostics, ref anyEmitted, uses: uses);
                    }
                }
            }
        }
    }

    private static bool CSharpChooses(ClassType type, List<Link> chain, Method slot, ConformanceAnswers.MethodAnswer answer)
    {
        if(AbstractDispatch.Dispatched(slot))
        {
            return false;
        }

        var name = OverloadNames.Spelled(slot);
        var wanted = Signature(slot, answer.Target);

        foreach(var link in chain)
        {
            var matching = link.Type.MethodsList
                .Where(method => method is { ImplementedClosing: null, Modifiers: { IsStatic: false, Accessibility: Accessibility.Public } }
                    && Declared(method) == name && !AsyncPromotion.IsPromoted(method) && Signature(method, link.Substitution) == wanted)
                .Concat(link.Copies
                    .Where(copy => OverloadNames.Spelled(copy.Method) == name
                        && Signature(copy.Method, link.Substitution.Extend(DefaultMemberDuplication.Closing(link.Type, copy))) == wanted)
                    .Select(copy => copy.Method))
                .ToList();

            if(matching.Count > 0)
            {
                return matching is [var only] && ReferenceEquals(only, answer.Member) && !MemberAccessibility.Confines(only, type);
            }
        }

        return false;
    }

    private static string Declared(Method method)
    {
        return UnionSpecialization.Current() is { } copy && UnionSpecialization.CollidingName(method, copy) is { } renamed ? renamed : OverloadNames.Spelled(method);
    }

    private static string Signature(Method method, TypeSubstitution substitution)
    {
        using var closed = TypeNameEmitter.Substituting(substitution);
        using var unannotated = TypeNameEmitter.Oblivious();
        return $"{TypeNameEmitter.Emit(method.ReturnType)}({ValueRouteEmitter.Spelled(method)})";
    }

    private sealed class Link(ConcreteType type, TypeSubstitution substitution)
    {
        public ConcreteType Type => type;

        public TypeSubstitution Substitution => substitution;

        public List<RestatedDefault> Copies => field ??= DefaultMemberDuplication.For(type, type.MethodsList)
            .FindAll(copy => copy is { Explicit: false, GeneratedName: null, RoutedClosing: false });
    }
}