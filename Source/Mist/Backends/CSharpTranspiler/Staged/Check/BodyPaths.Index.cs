using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Convert = Mist.Backends.CSharpTranspiler.Staged.Data.Convert;

namespace Mist.Backends.CSharpTranspiler.Staged.Check;

internal sealed partial class BodyPaths
{
    private sealed record Duty(object Key, string Name, LoweredLocal? Flag, bool OwnFlag, int Slot)
    {
        public bool WholeBody => Key is not LoweredLocal { Kind: not (LoweredLocalKind.Self or LoweredLocalKind.Parameter) };
    }

    private sealed record Expected(object? Owner, LoweredLocal? Flag, bool Conditional);

    private readonly Dictionary<LoweredLocal, int> slots = [];

    private readonly Dictionary<LoweredStatement, int> order = [];

    private readonly Dictionary<LoweredLocal, int> declaredAt = [];

    private readonly Dictionary<LoweredLocal, int> lastRead = [];

    private readonly Dictionary<LoweredBlock, List<LoweredLocal>> declared = [];

    private readonly Stack<(int Start, HashSet<LoweredLocal> Read)> loops = new();

    private readonly List<(Release Step, LoweredLocal? Guard)> releases = [];

    private readonly List<Store> flagStores = [];

    private readonly List<Declare> declarations = [];

    private readonly Dictionary<object, LoweredLocal> flags = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<LoweredLocal, (bool Present, LoweredLocal Subject)> presence = [];

    private readonly Dictionary<LoweredLocal, LoweredLocal> copies = [];

    private readonly Dictionary<object, Duty> held = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<LoweredLocal, Duty> own = [];

    private readonly Dictionary<LoweredLocal, Place> sources = [];

    private readonly HashSet<LoweredLocal> yielded = [];

    private readonly List<LoweredFunction> functions = [];

    private void Index(LoweredBlock block, LoweredLocal? guard, bool ending)
    {
        var locals = new List<LoweredLocal>();
        declared[block] = locals;
        foreach(var step in block.Statements)
        {
            order[step] = order.Count;
            if(ending)
            {
                _ = cleanup.Add(step);
            }

            switch(step)
            {
                case LoweredBlock inner:
                    Index(inner, guard, ending);
                    break;

                case Declare declare:
                    Introduce(declare, locals, ending);
                    break;

                case Store store:
                    Mention(store.Target, step);
                    Mention(store.Value, step);
                    if(store.Target is LocalPlace { Local.Kind: LoweredLocalKind.OwnershipFlag })
                    {
                        flagStores.Add(store);
                    }

                    break;

                case Evaluate evaluate:
                    Mention(evaluate.Operation, step);
                    break;

                case DelegateConstruction chain:
                    Mention(chain.Arguments, step);
                    break;

                case Branch branch:
                    Mention(branch.Condition, step);
                    Index(branch.Then, branch.Condition is LocalValue { Local: { Kind: LoweredLocalKind.OwnershipFlag } flag } ? flag : guard, ending);
                    if(branch.Otherwise is { } otherwise)
                    {
                        Index(otherwise, guard, ending);
                    }

                    break;

                case Loop loop:
                    Repeat(loop, guard, ending);
                    break;

                case Return returned:
                    Mention(returned.Value, step);
                    break;

                case Release released:
                    Mention(released.Target, step);
                    releases.Add((released, guard));
                    Index(released.Action, null, true);
                    break;

                case OnExit exit:
                    Index(exit.During, guard, ending);
                    Index(exit.Cleanup, guard, ending);
                    break;

                case Suspend wait:
                    Mention(wait.Work, step);
                    if(wait.Result is { } result)
                    {
                        declaredAt[result] = order[step];
                        locals.Add(result);
                        _ = SlotOf(result);
                        Yield(result, ending);
                    }

                    break;

                case Break or Continue or Unreachable:
                    break;

                default:
                    throw new InvalidOperationException($"BodyPaths has no row for the step {step.GetType().Name}.");
            }
        }
    }

    private void Yield(LoweredLocal local, bool ending)
    {
        if(ending && duties.EndsYield(local.Type))
        {
            _ = yielded.Add(local);
        }
    }

    private void Introduce(Declare declare, List<LoweredLocal> locals, bool ending)
    {
        var local = declare.Local;
        _ = SlotOf(local);
        declaredAt[local] = order[declare];
        locals.Add(local);
        declarations.Add(declare);
        Yield(local, ending);
        if(local is { Kind: LoweredLocalKind.OwnershipFlag, Origin: { } owner })
        {
            _ = flags.TryAdd(owner, local);
        }

        switch(declare.Initial)
        {
            case Test { Kind: TestKind.IsPresent or TestKind.IsAbsent, Value: LocalValue subject } test:
                presence[local] = (test.Kind == TestKind.IsPresent, subject.Local);
                break;

            case Copy { Value: LocalValue source }:
                copies[local] = source.Local;
                break;

            case Read read:
                sources[local] = read.Place;
                break;
        }

        if(declare.Initial is { } initial)
        {
            Mention(initial, declare);
        }
    }

    private void Repeat(Loop loop, LoweredLocal? guard, bool ending)
    {
        var start = order[loop];
        loops.Push((start, []));
        Index(loop.Body, guard, ending);
        var (_, read) = loops.Pop();
        foreach(var local in read)
        {
            if(declaredAt.GetValueOrDefault(local, -1) < start)
            {
                lastRead[local] = Math.Max(lastRead.GetValueOrDefault(local, -1), order.Count - 1);
            }

            if(loops.TryPeek(out var outer))
            {
                _ = outer.Read.Add(local);
            }
        }
    }

    private int SlotOf(LoweredLocal local)
    {
        if(!slots.TryGetValue(local, out var slot))
        {
            slots.Add(local, slot = slots.Count);
        }

        return slot;
    }

    private void Mention(Operand? operand, LoweredStatement step)
    {
        switch(operand)
        {
            case LocalValue value:
                Mention(value.Local, step);
                break;

            case LocalPlace place:
                Mention(place.Local, step);
                break;

            case MemberPlace member:
                Mention(member.Holder, step);
                break;

            case StaticPlace storage:
                foreach(var key in storage.Keys)
                {
                    Mention(key, step);
                }

                break;

            case ElementPlace element:
                Mention(element.Holder, step);
                Mention(element.Index, step);
                break;

            case PayloadPlace payload:
                Mention(payload.Optional, step);
                foreach(var proof in presence.Keys.Where(test => Proves(test, payload.Optional)))
                {
                    Mention(proof, step);
                }

                break;

            case ChosenPlace chosen:
                Mention(chosen.Choice, step);
                foreach(var candidate in chosen.Places)
                {
                    Mention(candidate, step);
                }

                break;
        }
    }

    private bool Proves(LoweredLocal test, Place optional)
    {
        var subject = presence[test].Subject;
        return (optional is LocalPlace place && place.Local == subject) || (sources.TryGetValue(subject, out var read) && SamePlace(read, optional));
    }

    private static bool SamePlace(Operand left, Operand right)
    {
        return (left, right) switch
        {
            (LocalPlace a, LocalPlace b) => a.Local == b.Local,
            (LocalValue a, LocalValue b) => a.Local == b.Local,
            (Constant a, Constant b) => Equals(a.Value, b.Value),
            (MemberPlace a, MemberPlace b) => ReferenceEquals(a.Member, b.Member) && SamePlace(a.Holder, b.Holder),
            (StaticPlace a, StaticPlace b) => ReferenceEquals(a.Member, b.Member) && a.Keys.Count == b.Keys.Count
                && a.Keys.Zip(b.Keys).All(pair => SamePlace(pair.First, pair.Second)),
            (ElementPlace a, ElementPlace b) => SamePlace(a.Holder, b.Holder) && SamePlace(a.Index, b.Index),
            _ => false,
        };
    }

    private void Mention(LoweredLocal local, LoweredStatement step)
    {
        _ = SlotOf(local);
        lastRead[local] = Math.Max(lastRead.GetValueOrDefault(local, -1), order[step]);
        if(loops.TryPeek(out var loop))
        {
            _ = loop.Read.Add(local);
        }
    }

    private void Mention(IReadOnlyList<LoweredArgument> arguments, LoweredStatement step)
    {
        foreach(var argument in arguments)
        {
            Mention(argument.Value, step);
        }
    }

    private void Mention(Operation operation, LoweredStatement step)
    {
        foreach(var operand in Operands(operation))
        {
            Mention(operand, step);
        }

        if(StepWalk.FunctionOf(operation) is { } function)
        {
            functions.Add(function);
            foreach(var capture in function.Captures)
            {
                Mention(capture, step);
            }
        }
    }

    private static IEnumerable<Operand> Operands(Operation operation)
    {
        return operation switch
        {
            StorageDefault or MakeFunction or Start => [],
            Attempt attempt => [attempt.Function, .. attempt.Arguments],
            Invoke invoke => [invoke.Function, .. invoke.Arguments.Select(argument => argument.Value)],
            Copy copy => [copy.Value],
            Read read => [read.Place],
            UnaryOperation unary => [unary.Operand],
            BinaryOperation binary => [binary.Left, binary.Right],
            Call call => [.. call.Receiver is { } receiver ? new[] { receiver } : [], .. call.Arguments.Select(argument => argument.Value)],
            GetProperty get => get.Receiver is { } holder ? [holder] : [],
            Construct construct => construct.Arguments.Select(argument => argument.Value),
            Convert convert => [convert.Value],
            Clone clone => [clone.Value],
            Test test => [test.Value],
            AllocateArray allocation => [allocation.Size],
            ArrayLength length => [length.Array],
            _ => throw new InvalidOperationException($"BodyPaths has no row for the operation {operation.GetType().Name}."),
        };
    }

    private void Plan()
    {
        foreach(var (release, guard) in releases)
        {
            if(KeyOf(release.Target) is not { } key)
            {
                report(BodyRule.ReleasedExactlyOnce, $"a Release names a {release.Target.GetType().Name} that is neither a local nor storage of the receiver");
                continue;
            }

            var name = NameOf(key);
            var expected = ExpectedOf(release, key);
            if(expected is null)
            {
                report(BodyRule.ReleasedExactlyOnce, $"{name} is released though the request owes no release there");
            }
            else if(expected.Conditional && guard is null)
            {
                report(BodyRule.ReleasedExactlyOnce, $"{name} is released without a test of its ownership flag");
            }
            else if(!expected.Conditional && guard is not null)
            {
                report(BodyRule.ReleasedExactlyOnce, $"{name} is released under an ownership flag though the request owes the release on every way out");
            }
            else if(!ReferenceEquals(expected.Flag, guard))
            {
                report(BodyRule.ReleasedExactlyOnce, $"{name} is released under the ownership flag of another value");
            }

            if(!held.ContainsKey(key))
            {
                var ownFlag = guard is not null && expected?.Owner is { } owner && ReferenceEquals(guard.Origin, owner);
                var duty = new Duty(key, name, guard, ownFlag, slots.Count + held.Count);
                held.Add(key, duty);
                if(ownFlag)
                {
                    _ = own.TryAdd(guard!, duty);
                }
            }
        }

        Omissions();
        foreach(var store in flagStores)
        {
            var flag = ((LocalPlace)store.Target).Local;
            if(flag.Origin is not { } owner || !Planned(store, owner))
            {
                report(BodyRule.ReleasedExactlyOnce, $"the ownership flag {flag.Name} is written where the request marks no change of owner");
            }
        }
    }

    private Expected? ExpectedOf(Release release, object key)
    {
        if(request.OwnedReceiver is { } receiver && ReferenceEquals(release.Origin, receiver))
        {
            return ReferenceEquals(key, body.Self) && duties.OfReceiver() is { IsOwed: true } owned ? ExpectedHold(owned.IsGuarded, receiver) : null;
        }

        if(key is LoweredLocal yield && yielded.Contains(yield))
        {
            return new Expected(null, null, false);
        }

        if(key is not LoweredLocal local)
        {
            var stored = duties.Storage.Where(slot => ReferenceEquals(slot.Slot.Member, key) && ReferenceEquals(release.Origin, key)).ToList();
            return stored.Count == 0 ? null : ExpectedHold(stored[0].Release.IsGuarded, key);
        }

        switch(release.Origin)
        {
            case WithBlockStatement scope when ReferenceEquals(local.Origin, scope):
                var installation = duties.Installation(scope);
                return installation.Release.IsOwed ? ExpectedHold(installation.Release.IsGuarded, installation.Owner) : null;

            case LocalDeclarationStatement declaration when ReferenceEquals(local.Origin, declaration.Local):
                return duties.Local(declaration).Release is { IsOwed: true } heldLocal ? ExpectedHold(heldLocal.IsGuarded, declaration.Local) : null;

            case Parameter parameter when ReferenceEquals(local.Origin, parameter):
                return duties.Of(parameter) is { IsOwed: true } heldParameter ? ExpectedHold(heldParameter.IsGuarded, parameter) : null;

            case AssignmentExpression assignment when duties.ReplacementOf(assignment) is { } replacement:
                var flag = replacement is { Conditional: true, Owner: { } replaced } ? flags.GetValueOrDefault(replaced) : null;
                return new Expected(null, flag, flag is not null);

            case Expression expression when duties.OfHeld(expression) is { IsOwed: true } owed:
                return ExpectedHold(owed.IsGuarded, expression);

            case Expression expression when duties.EndsAtStatement(expression):
                return new Expected(null, null, false);

            case Expression expression when duties.Lends(expression):
                return ExpectedHold(true, expression);

            default:
                return null;
        }
    }

    private Expected ExpectedHold(bool guarded, object owner)
    {
        return new Expected(owner, guarded ? flags.GetValueOrDefault(owner) : null, guarded);
    }

    private void Omissions()
    {
        foreach(var local in yielded.Where(local => !held.ContainsKey(local)))
        {
            report(BodyRule.ReleasedExactlyOnce, $"{local.Name} is never released");
        }

        if(body.Self is { } self && duties.OfReceiver().IsOwed && !held.ContainsKey(self))
        {
            report(BodyRule.ReleasedExactlyOnce, "the receiver is never released");
        }

        foreach(var parameter in body.Parameters)
        {
            if(parameter.Origin is Parameter declaration && duties.Of(declaration).IsOwed && !held.ContainsKey(parameter))
            {
                report(BodyRule.ReleasedExactlyOnce, $"{parameter.Name} is never released");
            }
        }

        foreach(var declare in declarations)
        {
            if(declare.Local is { Kind: LoweredLocalKind.Declared, Origin: WithBlockStatement scope } installed && duties.Installation(scope).Release.IsOwed && !held.ContainsKey(installed))
            {
                report(BodyRule.ReleasedExactlyOnce, $"{installed.Name} is never released");
            }

            if(declare is { Origin: LocalDeclarationStatement statement, Local: { Origin: LocalVariable variable } local }
                && ReferenceEquals(statement.Local, variable) && duties.Local(statement).Release.IsOwed && !held.ContainsKey(local))
            {
                report(BodyRule.ReleasedExactlyOnce, $"{local.Name} is never released");
            }
        }

        foreach(var (slot, _, _) in duties.Storage)
        {
            if(body.Self is not null && !held.ContainsKey(slot.Member))
            {
                report(BodyRule.ReleasedExactlyOnce, $"{NameOf(slot.Member)} is never released");
            }
        }
    }

    private bool Planned(Store store, object owner)
    {
        return store.Value switch
        {
            Constant { Value: bool owned } => duties.Marks(store.Origin, owner, owned)
                || (owned ? duties.StoresInto(store.Origin, owner) : duties.Delivers(store.Origin, owner))
                || (owned && (duties.Rearms(store.Origin, owner) || duties.Fills(store.Origin, owner) || (ReferenceEquals(store.Origin, owner) && duties.Lends(owner))))
                || (duties.Swapped(store.Origin, owner) is { } settled && (owned ? settled.Holding.IsOwned : settled.Holding.IsUnowned)),
            LocalValue carried => duties.Swapped(store.Origin, owner) is { Source: { } source, Holding.IsConditional: true }
                && copies.GetValueOrDefault(carried.Local) is { } copied && ReferenceEquals(copied, flags.GetValueOrDefault(source)),
            _ => false,
        };
    }

    private static object? KeyOf(Place place)
    {
        return place switch
        {
            LocalPlace local => local.Local,
            MemberPlace { Holder: LocalPlace { Local.Kind: LoweredLocalKind.Self } or LocalValue { Local.Kind: LoweredLocalKind.Self } } member => member.Member,
            _ => null,
        };
    }

    private static string NameOf(object key)
    {
        return key switch
        {
            LoweredLocal { Kind: LoweredLocalKind.Self } => "the receiver",
            LoweredLocal local => local.Name,
            Field field => $"the field {field.Name}",
            Property property => $"the property {property.Name}",
            _ => "a value",
        };
    }

    private static bool Tracks(LoweredLocal local)
    {
        return local.IsTemporary && TypeClasses.Is(local.Type, WellKnownTypes.Boolean);
    }
}