using Mist.Common.Diagnostics;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class LeaseWriteAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        var tiers = new ThisTiers();
        var readings = new Dictionary<object, LeaseWrites>(ReferenceEqualityComparer.Instance);

        foreach(var node in context.Nodes)
        {
            if(context.RootOf(node) is not { } root)
            {
                continue;
            }

            foreach(var write in LeaseWrites.Of(node, context.MemberOf(node), context.Model.Clones))
            {
                if(!readings.TryGetValue(root, out var reading))
                {
                    reading = new LeaseWrites(root, tiers);
                    readings[root] = reading;
                }

                if(reading.Through(write.Location) is { } lease)
                {
                    context.Report(
                        ProgramAnalysisDiagnostics.WriteThroughReadingLease, write.Location.Node, [write.Location],
                        new EnumValue(write.Action), new NameValue(OwnershipFlow.Spelled(write.Location) ?? "the location"),
                        new NameValue(lease.Lease), new EnumValue(lease.Tier));
                }
            }
        }
    }
}