using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class LeaseWriteAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        var tiers = new ThisTiers();
        var readings = new Dictionary<object, LeaseWrites>(ReferenceEqualityComparer.Instance);
        var statements = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
        foreach(var assignment in context.Nodes.OfType<AssignmentExpression>())
        {
            if(Exchanges.TakeOf(assignment) is { } take)
            {
                statements[take] = assignment;
            }
        }

        var reported = new HashSet<(object, string)>();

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

                if(reading.Through(write.Location) is { } lease && reported.Add((statements.GetValueOrDefault(node) ?? node, lease.Lease)))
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