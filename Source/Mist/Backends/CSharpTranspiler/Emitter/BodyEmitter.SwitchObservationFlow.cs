namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private sealed partial class SwitchObservationsFlow
    {
        private readonly record struct Exits(HashSet<SwitchObservations.Observation>? Match, HashSet<SwitchObservations.Observation>? Miss);

        private static Exits Trace(SwitchObservations.Decision decision, HashSet<SwitchObservations.Observation> seen,
            bool resumed, ref bool needsSubject)
        {
            switch(decision)
            {
                case SwitchObservations.Bind bind:
                    needsSubject |= resumed && SwitchObservations.StackInput(bind.Input);
                    return new Exits(seen, null);

                case SwitchObservations.Leaf leaf:
                    needsSubject |= resumed && SwitchObservations.StackInput(leaf.Input);
                    return new Exits(seen, seen);

                case SwitchObservations.Present present:
                    needsSubject |= resumed && SwitchObservations.StackInput(present.Input);
                    return new Exits(seen, seen);

                case SwitchObservations.ListLength:
                    return new Exits(seen, seen);

                case SwitchObservations.ListShape list:
                    return Trace(list.Test, seen, resumed, ref needsSubject);

                case SwitchObservations.Demand demand:
                    needsSubject |= resumed && SwitchObservations.StackInput(demand.Read.Receiver) && !seen.Contains(demand.Read);
                    return Trace(demand.Test, [.. seen, demand.Read], resumed, ref needsSubject);

                case SwitchObservations.Invert invert:
                    var inverted = Trace(invert.Operand, seen, resumed, ref needsSubject);
                    return new Exits(inverted.Miss, inverted.Match);

                case SwitchObservations.Group group:
                    var next = seen;
                    HashSet<SwitchObservations.Observation>? skipped = null;
                    foreach(var part in group.Parts)
                    {
                        if(next is null)
                        {
                            break;
                        }

                        var exits = Trace(part, next, resumed, ref needsSubject);
                        skipped = Join(skipped, group.All ? exits.Miss : exits.Match);
                        next = group.All ? exits.Match : exits.Miss;
                    }

                    return group.All ? new Exits(next, skipped) : new Exits(skipped, next);

                default:
                    throw new InvalidOperationException();
            }
        }

        private static HashSet<SwitchObservations.Observation>? Join(
            HashSet<SwitchObservations.Observation>? left, HashSet<SwitchObservations.Observation>? right)
        {
            if(left is null || right is null)
            {
                return left ?? right;
            }

            return left.Where(right.Contains).ToHashSet();
        }

        private static bool CanResume(IReadOnlyList<Arm> arms)
        {
            HashSet<SwitchObservations.Observation>? seen = [];
            var needsSubject = false;
            for(var i = 0; i < arms.Count && seen is not null; i++)
            {
                var arm = arms[i];
                var exits = Trace(arm.Decision, seen, resumed: false, ref needsSubject);
                if(arm.Resume is not null && exits.Match is { } matches)
                {
                    var remaining = matches;
                    for(var j = i + 1; j < arms.Count && remaining is not null; j++)
                    {
                        var next = arms[j];
                        var after = Trace(next.Decision, remaining, resumed: true, ref needsSubject);
                        remaining = next.Source.Guard is null ? after.Miss : Join(after.Match, after.Miss);
                    }
                }

                seen = arm.Source.Guard is null || arm.Resume is not null ? exits.Miss : Join(exits.Match, exits.Miss);
            }

            return !needsSubject;
        }
    }
}