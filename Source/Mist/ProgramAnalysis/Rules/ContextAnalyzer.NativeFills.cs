using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class ContextAnalyzer
{
    internal readonly record struct NativeFill(SlotMember Filler, string SlotName, SlotMember? AccessorSlot = null);

    internal static IEnumerable<Finding> NativeFillFindings(
        ConcreteType concrete, TypeInterner interner, Lazy<Signatures> signatures, HashSet<object> judged)
    {
        var fills = NativeSlotFills.Of(concrete, interner).Select(fill => new NativeFill(fill.Filler, fill.Slot.Name, fill.Slot))
            .Concat(ContextCalls.Answers(concrete, interner).Where(answer => IsDotNet(answer.Abstract))
                .Select(answer => new NativeFill(new SlotMember(answer.Answer.Member), answer.Slot.Name)))
            .Concat(ContextCalls.PropertyAnswers(concrete, interner).Where(answer => IsDotNet(answer.Abstract))
                .Select(answer => new NativeFill(answer.Member, answer.Slot.Name, answer.Slot)))
            .Concat(ProjectedEnumeratorFills(concrete));

        foreach(var fill in fills)
        {
            if(!judged.Contains(fill.Filler.Member) && NativeFillFinding(fill, signatures) is { } finding)
            {
                _ = judged.Add(fill.Filler.Member);
                yield return finding;
            }
        }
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
            _ when accessorSlot?.Getter is not null && filler.Getter is not null && signed.OfGetter(filler.Member).Reads is [var getter, ..] => getter,
            _ when accessorSlot?.Setter is not null && filler.Setter is not null && signed.OfSetter(filler.Member).Reads is [var setter, ..] => setter,
            _ => null,
        };

        return firstRead is { } read
            ? new Finding(ProgramAnalysisDiagnostics.OwnedContextReadBySlotFill, at, [],
                [new NameValue(filler.Name), new NameValue(slotName), DiagnosticSnapshot.Type(read.Type), new NameValue(Through(read, filler, signed))])
            : null;
    }

    private static bool IsDotNet(AbstractType abstractType)
    {
        return abstractType.Assembly.Kind == MistAssemblyKind.Ambient
            || abstractType.FullyQualifiedName == WellKnownTypes.IEnumerable.FullyQualifiedName
            || abstractType.FullyQualifiedName == WellKnownTypes.IEnumerator.FullyQualifiedName;
    }

    private static IEnumerable<NativeFill> ProjectedEnumeratorFills(ConcreteType concrete)
    {
        if(!ClrCallbacks.Implements(concrete, MistType.StripArity(WellKnownTypes.IEnumerator.FullyQualifiedName)))
        {
            yield break;
        }

        foreach(var name in (string[])["Dispose", "Reset"])
        {
            if(ClrCallbacks.Answering(concrete, name, arity: 0, typeArity: 0) is { } member)
            {
                yield return new NativeFill(new SlotMember(member), name);
            }
        }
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