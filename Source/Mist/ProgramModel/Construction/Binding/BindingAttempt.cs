using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Binding;

internal readonly record struct BindingRequests(bool Flags, bool Enums)
{
    internal void Relay(BindingContext parent)
    {
        parent.Flags.WasWanted |= Flags;
        parent.Enums.WasWanted |= Enums;
    }
}

internal static class BindingAttempt
{
    internal static BindingAttempt<T> Attempt<T>(
        this BindingContext parent, BuilderContext context, Func<BindingContext, BuilderContext, T> bind,
        bool nestedScope = false, bool replayIndexes = false, object? probeOwner = null)
    {
        var trial = new BuilderContext(context, probeOwner);
        var child = parent.Fork(out var changes, nestedScope, replayIndexes);
        var bound = bind(child, trial);
        var attempt = new BindingAttempt<T>(bound, context, trial, parent, child, changes, replayIndexes);

        // Retry requests inform selection even from candidates that lose. Only the winner contributes program effects.
        attempt.Requests.Relay(parent);
        return attempt;
    }

    internal static T Probe<T>(BuilderContext context, Func<BuilderContext, T> bind, bool isolateTypes = false, object? probeOwner = null)
    {
        return bind(new BuilderContext(context, probeOwner, isolateTypes));
    }
}

internal sealed class BindingAttempt<T>(
    T bound, BuilderContext context, BuilderContext trial, BindingContext parent, BindingContext child,
    BodyScope.Changes changes, bool replayIndexes)
{
    private readonly BindingRecords destination = context.ProgramModel.Records;
    private readonly BindingRecords records = trial.ProgramModel.Records;

    internal T Bound { get; } = bound;

    internal Withheld Reports { get; } = context.Diagnostics.ReportsFrom(trial.Diagnostics);

    internal bool Failed => Reports.Occurrences.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

    internal BindingRequests Requests => new(child.Flags.WasWanted, child.Enums.WasWanted);

    internal IndexReadings Indexes => child.IndexReadings;

    internal void Deconstruct(out T bound, out bool failed)
    {
        bound = Bound;
        failed = Failed;
    }

    internal T Apply(bool report = true)
    {
        EnsurePending();
        if(report)
        {
            Reports.Commit();
        }
        else
        {
            Reports.Discard();
        }

        changes.Apply();
        parent.ArithmeticFacts.Absorb(child.ArithmeticFacts);
        parent.DecimalFacts.Absorb(child.DecimalFacts);
        parent.IntegerConstants.Absorb(child.IntegerConstants);
        parent.IndexReadings.Absorb(Indexes, replayIndexes);
        destination.Absorb(records);
        destination.Interner.Retain(records.Captures);
        return Bound;
    }

    internal T RetainTree()
    {
        EnsurePending();
        Reports.Discard();
        destination.Interner.Retain(records.Captures);
        return Bound;
    }

    private void EnsurePending()
    {
        if(Reports.Decided)
        {
            throw new InvalidOperationException("The binding attempt was already applied.");
        }
    }
}