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
    internal static IEnumerable<Finding> NativeFillFindings(
        ConcreteType concrete, TypeInterner interner, Lazy<Signatures> signatures, HashSet<object> judged)
    {
        var fills = NativeSlotFills.Of(concrete, interner).Select(fill => (fill.Filler, Slot: fill.Slot.Name))
            .Concat(ContextCalls.Answers(concrete, interner).Where(answer => IsDotNet(answer.Abstract))
                .Select(answer => (Filler: new SlotMember(answer.Answer.Member), Slot: answer.Slot.Name)))
            .Concat(ContextCalls.PropertyAnswers(concrete, interner).Where(answer => IsDotNet(answer.Abstract))
                .Select(answer => (Filler: answer.Member, Slot: answer.Slot.Name)))
            .Concat(ProjectedEnumeratorFills(concrete));

        foreach(var (filler, slot) in fills)
        {
            if(filler.DeclarationNode is not { } at || judged.Contains(filler.Member))
            {
                continue;
            }

            var signed = signatures.Value;
            var reads = filler.Member is Method method
                ? signed.Of(method).Reads
                : signed.OfGetter(filler.Member).Reads.AddRange(signed.OfSetter(filler.Member).Reads);

            if(reads is not [var read, ..])
            {
                continue;
            }

            _ = judged.Add(filler.Member);
            yield return new Finding(ProgramAnalysisDiagnostics.OwnedContextReadBySlotFill, at, [],
                [new NameValue(filler.Name), new NameValue(slot), DiagnosticSnapshot.Type(read.Type), new NameValue(Through(read, filler, signed))]);
        }
    }

    private static bool IsDotNet(AbstractType abstractType)
    {
        return abstractType.Assembly.Kind == MistAssemblyKind.Ambient
            || abstractType.FullyQualifiedName == WellKnownTypes.IEnumerable.FullyQualifiedName
            || abstractType.FullyQualifiedName == WellKnownTypes.IEnumerator.FullyQualifiedName;
    }

    private static IEnumerable<(SlotMember Filler, string Slot)> ProjectedEnumeratorFills(ConcreteType concrete)
    {
        if(!ClrCallbacks.Implements(concrete, MistType.StripArity(WellKnownTypes.IEnumerator.FullyQualifiedName)))
        {
            yield break;
        }

        foreach(var name in (string[])["Dispose", "Reset"])
        {
            if(ClrCallbacks.Answering(concrete, name, 0) is { } member)
            {
                yield return (new SlotMember(member), name);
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