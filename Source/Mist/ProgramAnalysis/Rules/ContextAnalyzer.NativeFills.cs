using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class ContextAnalyzer
{
    internal readonly record struct NativeFill(SlotMember Filler, string SlotName, SlotMember? AccessorSlot = null);

    internal static IEnumerable<Finding> NativeFillFindings(CloneDerivation clones,
        ConcreteType concrete, TypeInterner interner, Lazy<Signatures> signatures, HashSet<object> judged)
    {
        var fills = NativeSlotFills.Of(concrete, interner).Select(fill => new NativeFill(fill.Filler, fill.Slot.Name, fill.Slot))
            .Concat(ContextCalls.Answers(clones, concrete, interner).Where(answer => IsDotNet(answer.Abstract))
                .Select(answer => new NativeFill(new SlotMember(answer.Answer.Member), answer.Slot.Name)))
            .Concat(ContextCalls.PropertyAnswers(clones, concrete, interner).Where(answer => IsDotNet(answer.Abstract))
                .Select(answer => new NativeFill(answer.Member, answer.Slot.Name, answer.Slot)))
            .Concat(StaticInterfaceFills(clones, concrete, interner));

        foreach(var fill in fills)
        {
            if(!judged.Contains(fill.Filler.Member) && NativeFillFinding(fill, signatures) is { } finding)
            {
                _ = judged.Add(fill.Filler.Member);
                yield return finding;
            }
        }
    }

    private static IEnumerable<NativeFill> StaticInterfaceFills(CloneDerivation clones, ConcreteType concrete, TypeInterner interner)
    {
        var chain = ConformanceAnalyzer.ReceiverChain(concrete).ToList();
        foreach(var (_, contract, substitution, _, _) in ContextCalls.Reaches(concrete, interner).Where(reach => IsDotNet(reach.Abstract)))
        {
            var slots = contract.MethodsList.Concat(contract.OperatorsList).Concat(contract.CastOperatorsList);
            foreach(var slot in slots.Where(method => method.IsClrStaticInterfaceSlot))
            {
                if(StaticAnswer(clones, slot, substitution, chain, interner).Member is { } method)
                {
                    yield return new NativeFill(new SlotMember(method), slot.Name);
                }
            }

            var properties = chain.SelectMany(entry => entry.Type.PropertiesList.Where(property => IsPublicStatic(property.Modifiers))
                .Select(property => (Member: property, entry.Substitution)));
            foreach(var slot in contract.PropertiesList.Where(property => IsStaticSlot(property.Getter) || IsStaticSlot(property.Setter)))
            {
                if(properties.FirstOrDefault(candidate => candidate.Member.Name == slot.Name
                    && SlotSignatures.SameReturnPassing(slot.Modifiers, candidate.Member.Modifiers)
                    && AnswersStaticAccessor(slot.Getter, candidate.Member.Getter)
                    && AnswersStaticAccessor(slot.Setter, candidate.Member.Setter)
                    && SlotSignatures.AgreeForClrDispatch(
                        substitution.Apply(slot.Type, interner), candidate.Substitution.Apply(candidate.Member.Type, interner))).Member is { } property)
                {
                    yield return new NativeFill(new SlotMember(property), slot.Name, new SlotMember(slot));
                }
            }
        }
    }

    internal static (Method? Member, ConcreteType Owner, TypeSubstitution Closing) StaticAnswer(CloneDerivation clones,
        Method slot, TypeSubstitution substitution, IEnumerable<(ConcreteType Type, IMistType Reached, TypeSubstitution Substitution)> chain, TypeInterner interner)
    {
        return chain.SelectMany(entry => entry.Type.MethodsList.Concat(entry.Type.OperatorsList).Concat(entry.Type.CastOperatorsList)
                .Where(method => IsPublicStatic(method.Modifiers)).Select(method => ((Method?)method, entry.Type, entry.Substitution)))
            .FirstOrDefault(candidate => MatchesStaticMethod(slot, candidate.Item1!)
                && SlotSignatures.AnswersForClrDispatch(clones, slot, candidate.Item1!, substitution, candidate.Substitution, interner));
    }

    private static bool MatchesStaticMethod(Method slot, Method member)
    {
        return (slot, member) switch
        {
            (CastOperator left, CastOperator right) => left.IsImplicit == right.IsImplicit,
            (Operator left, Operator right) => left.Kind == right.Kind,
            _ => slot.GetType() == member.GetType() && slot.Name == member.Name,
        };
    }

    private static bool IsPublicStatic(MemberModifiers modifiers)
    {
        return modifiers is { Accessibility: Accessibility.Public, IsStatic: true };
    }

    private static bool IsStaticSlot(PropertyAccessor? accessor)
    {
        return accessor is { IsClrStaticInterfaceSlot: true };
    }

    private static bool AnswersStaticAccessor(PropertyAccessor? slot, PropertyAccessor? member)
    {
        return slot is not { IsClrStaticInterfaceSlot: true } || (member is { Accessibility: Accessibility.Public } && member.IsInit == slot.IsInit);
    }

    private static bool ExposesAccessor(PropertyAccessor? accessor, SlotMember? slot)
    {
        return accessor is not null && (slot?.Modifiers.IsStatic != true || IsStaticSlot(accessor));
    }

    internal static Finding? NativeFillFinding(NativeFill fill, Lazy<Signatures> signatures)
    {
        var (filler, slotName, accessorSlot) = fill;

        if(filler.DeclarationNode is not { } at)
        {
            return null;
        }

        var signed = signatures.Value;
        ContextRead? firstRead = filler.Member switch
        {
            Method method when signed.Of(method).Reads is [var call, ..] => call,
            _ when ExposesAccessor(accessorSlot?.Getter, accessorSlot) && filler.Getter is not null && signed.OfGetter(filler.Member).Reads is [var getter, ..] => getter,
            _ when ExposesAccessor(accessorSlot?.Setter, accessorSlot) && filler.Setter is not null && signed.OfSetter(filler.Member).Reads is [var setter, ..] => setter,
            _ => null,
        };

        return firstRead is { } read
            ? new Finding(ProgramAnalysisDiagnostics.OwnedContextReadBySlotFill, at, [],
                [new NameValue(filler.Name), new NameValue(slotName), DiagnosticSnapshot.Type(read.Type), new NameValue(Through(read, filler, signed))])
            : null;
    }

    private static bool IsDotNet(AbstractType abstractType)
    {
        return abstractType.Assembly.Kind == MistAssemblyKind.Ambient;
    }

    private static string Through(ContextRead read, SlotMember filler, Signatures signatures)
    {
        var through = read.Through;

        while(through is AsyncBlockExpression block
            && signatures.Of(block).Reads.FirstOrDefault(inner => ContextKeys.Same(inner.Type, read.Type)) is { Through: { } nearer })
        {
            through = nearer;
        }

        return through switch
        {
            Constructor { DeclaringType: { } owner } => $"the constructor of {TypeDisplay.Mist(owner)}",
            Operator op => $"operator {op.Symbol}",
            CastOperator cast => $"{(cast.IsImplicit ? "implicit" : "explicit")} operator {TypeDisplay.Mist(cast.TargetType)}",
            Method or Property or Indexer => new SlotMember(through).Name,
            Field field => field.Name,
            ConcreteType type => MistType.StripArity(type.Name),
            AsyncBlockExpression => "the async block",
            _ => filler.Name,
        };
    }
}