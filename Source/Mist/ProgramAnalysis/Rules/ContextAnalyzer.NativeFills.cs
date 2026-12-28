using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class ContextAnalyzer
{
    internal static IEnumerable<Finding> NativeFillFindings(IEnumerable<SlotFill> fills, Lazy<Signatures> signatures, HashSet<object> judged)
    {
        foreach(var fill in fills)
        {
            if(!judged.Contains(fill.Filler.Member) && NativeFillFinding(fill, signatures) is { } finding)
            {
                _ = judged.Add(fill.Filler.Member);
                yield return finding;
            }
        }
    }

    internal static Finding? NativeFillFinding(SlotFill fill, Lazy<Signatures> signatures)
    {
        var filler = fill.Filler;

        if(filler.DeclarationNode is not { } at)
        {
            return null;
        }

        var signed = signatures.Value;
        ContextRead? firstRead = filler.Member switch
        {
            Method method when signed.Of(method).Reads is [var call, ..] => call,
            _ when fill.Getter is not null && signed.OfGetter(filler.Member).Reads is [var getter, ..] => getter,
            _ when fill.Setter is not null && signed.OfSetter(filler.Member).Reads is [var setter, ..] => setter,
            _ => null,
        };

        return firstRead is { } read
            ? new Finding(ProgramAnalysisDiagnostics.OwnedContextReadBySlotFill, at, [],
                [new NameValue(filler.Name), new NameValue(fill.Slot.Name), DiagnosticSnapshot.Type(read.Type), new NameValue(Through(read, filler, signed))])
            : null;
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