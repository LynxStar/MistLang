using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

internal sealed partial class ScopeReleases
{
    private IEnumerable<ExitValue> Temporaries()
    {
        var lent = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        var arguments = nodes.SelectMany(handoffs.ArgumentLoansAt);
        foreach(var (value, parameter) in chain is null ? arguments : arguments.Concat(chain.Handoffs.ArgumentLoansAt(chain.Call)))
        {
            _ = lent.Add(value);
            yield return ExitValue.Temporary($"lent {parameter.Name}", value);
        }

        var pending = nodes.OfType<ExpressionStatement>().SelectMany(statement => EndedValues.AwaitedAtExit(graphs, statement.Expression))
            .Where(started => !Plan.Discarded.Contains(started));
        if(EndedValues.AwaitedBy(graphs, root) is { } awaited)
        {
            pending = pending.Append(EndedValues.Owed(graphs, awaited));
        }

        foreach(var task in pending)
        {
            yield return ExitValue.Temporary("discarded task", task, awaitable: true, results: EndedValues.OwesResult(graphs, task));
        }

        foreach(var operand in Held())
        {
            yield return ExitValue.Temporary("held operand", operand);
        }

        var expressed = start as Expression;
        var heldBody = expressed is not null && (root is LambdaExpression || AccessorBody(member, expressed));
        var receivers = nodes.Where(node => node is Statement || (heldBody && ReferenceEquals(node, start))).SelectMany(handoffs.ReceiversAt);
        var choices = nodes.OfType<SwitchExpression>().ToList();
        var switchOwners = choices.Count == 0 ? [] : choices.Select(Plan.SwitchFieldOwner).OfType<Expression>();
        foreach(var receiver in receivers.Concat(switchOwners).DistinctBy<Expression, object>(Operands.Unwrapped, ReferenceEqualityComparer.Instance).Where(receiver => !lent.Contains(receiver)))
        {
            _ = lent.Add(Operands.Unwrapped(receiver));
            yield return ExitValue.Temporary("lent receiver", receiver);
        }

        var fresh = nodes.SelectMany(node => FreshReceivers.At(graphs, node)).Concat(chain is null ? [] : FreshReceivers.Within(graphs, chain.Call));
        foreach(var receiver in fresh.Where(lent.Add))
        {
            var started = Plan.TaskOf(receiver) is not null;
            yield return ExitValue.Temporary("fresh receiver", receiver, started, started && EndedValues.OwesResult(graphs, receiver));
        }

        foreach(var payload in Payloads(lent))
        {
            yield return ExitValue.Temporary("propagated result", payload);
        }

        var discardedLambda = root is LambdaExpression lambda && EndedValues.DiscardedBy(lambda) is not null;
        if(!discardedLambda && (expressed is null || EndedValues.DiscardedRoot(member, expressed) is null)
            && !nodes.Any(node => EndedValues.DiscardedBy(node) is not null || node is IsPatternExpression or SwitchArm))
        {
            yield break;
        }

        var scoped = nodes.ToHashSet(ReferenceEqualityComparer.Instance);
        var ended = Plan.Discarded.Where(scoped.Contains)
            .Concat(discardedLambda ? EndedValues.EndingAt(graphs, root).Select(end => end.Value) : []);
        foreach(var value in ended.Select(discarded => EndedValues.Owed(graphs, discarded)))
        {
            yield return ExitValue.Temporary("discarded result", value, awaitable: true, results: EndedValues.OwesResult(graphs, value));
        }

        var tested = LentValues.HeldScrutinees(graphs, nodes).Where(scrutinee => !lent.Contains(scrutinee));
        foreach(var match in Plan.MatchedReleases(choices, tested, scoped).SelectMany(release => release.Alternatives))
        {
            yield return match;
        }
    }

    private IEnumerable<Expression> Held()
    {
        foreach(var operand in nodes.SelectMany(handoffs.HeldAt))
        {
            if(Plan.HoldsOperand(operand))
            {
                yield return operand;
            }
        }

        if(chain is not null)
        {
            foreach(var operand in chain.Handoffs.HeldAt(chain.Call).Where(chain.Plan.HoldsOperand))
            {
                yield return operand;
            }
        }
    }

    private IEnumerable<Expression> Payloads(HashSet<Expression> lent)
    {
        HashSet<Expression>? exposed = null;
        foreach(var read in nodes.OfType<Expression>())
        {
            if(lent.Contains(read) || !ReleaseCalls.DropsAtScopeExit(read.Type)
                || LentValues.ResultCarrierOf(graphs, read) is not { } carrier || lent.Contains(carrier)
                || Plan.Discarded.Contains(read) || Plan.ReleaseOf(carrier) == LifetimeRelease.None)
            {
                continue;
            }

            if(Plan.EndsPayload(read, carrier) || (exposed ??= Exposed()).Contains(read))
            {
                yield return read;
            }
        }
    }

    private HashSet<Expression> Exposed()
    {
        var offsets = new ProvenOffsets(start);
        return nodes.SelectMany(node => HeldOperands.Exposed(graphs, node, offsets)).Select(taken => HandoffValues.Payload(graphs, taken))
            .ToHashSet<Expression>(ReferenceEqualityComparer.Instance);
    }

    private static bool AccessorBody(object? member, Expression body)
    {
        var (getter, setter) = member switch
        {
            Property property => (property.Getter, property.Setter),
            Indexer indexer => (indexer.Getter, indexer.Setter),
            PropertyAccessor accessor => (accessor, null),
            _ => (null, null),
        };

        return ReferenceEquals(getter?.ExpressionBody, body) || ReferenceEquals(setter?.ExpressionBody, body);
    }
}