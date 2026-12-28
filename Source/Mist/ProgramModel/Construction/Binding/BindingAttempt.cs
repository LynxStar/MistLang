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
        this BindingContext parent, BuilderContext context, Func<BindingContext, T> bind,
        bool nestedScope = false, bool replayIndexes = false, object? probeOwner = null)
    {
        var child = new BindingContext(parent, nestedScope, replayIndexes);
        var scope = new BodyScope.Changes();
        var attempt = new BindingAttempt<T>(context, () => scope.Collect(child.Scope, () => bind(child)),
            new BodyEffects(parent, child, scope, replayIndexes), probeOwner);

        // Retry requests inform selection even from candidates that lose. Only the winner contributes program effects.
        attempt.Requests.Relay(parent);
        return attempt;
    }

    internal static T Probe<T>(BuilderContext context, Func<T> bind, bool isolateTypes = false, object? probeOwner = null)
    {
        return new BindingAttempt<T>(context, bind, null, probeOwner, isolateTypes).Bound;
    }

    internal sealed class BodyEffects(BindingContext parent, BindingContext child, BodyScope.Changes scope, bool replayIndexes)
    {
        internal BindingRequests Requests => new(child.Flags.WasWanted, child.Enums.WasWanted);

        internal IndexReadings Indexes => child.IndexReadings;

        internal void Apply()
        {
            scope.Apply();
            parent.ArithmeticFacts.Absorb(child.ArithmeticFacts);
            parent.DecimalFacts.Absorb(child.DecimalFacts);
            parent.IntegerConstants.Absorb(child.IntegerConstants);
            parent.IndexReadings.Absorb(Indexes, replayIndexes);
        }
    }
}

internal sealed class BindingAttempt<T>
{
    private readonly Model.ProgramModel model;
    private readonly BindingRecords parent;
    private readonly BindingRecords records;
    private readonly Withheld diagnostics;
    private readonly BindingAttempt.BodyEffects? body;

    internal BindingAttempt(BuilderContext context, Func<T> bind, BindingAttempt.BodyEffects? body, object? probeOwner, bool isolateTypes = false)
    {
        this.body = body;
        model = context.ProgramModel;
        parent = model.Records;
        records = new BindingRecords(isolateTypes ? parent.Interner.Isolated() : parent.Interner) { ProbeOwner = probeOwner };
        T bound = default!;
        diagnostics = context.Diagnostics.Withhold(() => bound = model.Collect(records, bind));
        Bound = bound;
    }

    internal T Bound { get; }

    internal bool Failed => diagnostics.Occurrences.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

    internal BindingRequests Requests => body?.Requests ?? default;

    internal IndexReadings Indexes => body!.Indexes;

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
            diagnostics.Commit();
        }
        else
        {
            diagnostics.Discard();
        }

        body?.Apply();
        parent.Absorb(records);
        records.Interner.Retain(records.Captures);
        return Bound;
    }

    internal T RetainTree()
    {
        EnsurePending();
        diagnostics.Discard();
        records.Interner.Retain(records.Captures);
        return Bound;
    }

    private void EnsurePending()
    {
        if(diagnostics.Decided)
        {
            throw new InvalidOperationException("The binding attempt was already applied.");
        }

        if(!ReferenceEquals(model.Records, parent))
        {
            throw new InvalidOperationException("The attempt must be applied in its parent binding.");
        }
    }
}