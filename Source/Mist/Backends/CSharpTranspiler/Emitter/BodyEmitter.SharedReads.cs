using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// C# reads a member once however many arms or alternatives test it, but it cannot see that two reads through
/// <see cref="ClosingProperties"/>' indexer are one member, nor that a read beside a pattern repeats one inside it. Where
/// patterns read such a member, each member they read more than once is read into a cell, found by its path from the tested
/// value. The cells are declared in the tested expression itself: an <c>is var</c> always matches, so C# has them assigned
/// in every arm, and no position that takes only an expression is lost. A refinement needs none, reading only members that
/// cannot change (MIST0175). C# runs a struct's getters on the struct it tests, so its members stay in the pattern until a
/// closing's read comes before one of its getters; then all of them are read into cells, on that struct or on one copy of it.
/// <para>
/// C# cannot read a ref struct after an arm's guard has waited, so the arms after the first such arm use only cells.
/// That arm fills them: where it matches, with what they read of the struct; where it does not, by running their tests.
/// </para>
/// </summary>
internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static SharedReads? sharedReads;

    private sealed class SharedReads(bool suspends, IReadOnlyList<SwitchArm>? forwarded = null)
    {
        private const string CountPlace = "#";

        private readonly HashSet<object> tested = new(ReferenceEqualityComparer.Instance);

        private readonly Dictionary<(object Node, string Place), string> paths = [];

        private readonly Dictionary<string, Cell> cells = [];

        private readonly Dictionary<object, string> receivers = new(ReferenceEqualityComparer.Instance);

        private readonly HashSet<string> displaced = [];

        private readonly Dictionary<string, Cell> copies = [];

        private bool keyed;

        private bool filled;

        public string Cells => string.Join(" && ", Shared.Select(cell => $"default(bool) is var {cell.Seen} && default({cell.Type})! is var {cell.Value}"));

        private IEnumerable<Cell> Shared => cells.Values.Where(IsShared).Concat(copies.Where(copy => displaced.Contains(copy.Key)).Select(copy => copy.Value));

        public static SharedReads? Plan(SwitchExpression choice, bool forwards = false)
        {
            var arms = PackTuplePatterns.Reached(choice.Arms).ToList();
            var suspends = arms.Exists(Suspends);
            return Plan(arms.ConvertAll(arm => arm.Pattern), suspends, TestedInPlace(choice.Scrutinee), forwards && suspends && RefStructs.Is(choice.Scrutinee.Type) ? arms : null);
        }

        public static bool Suspends(SwitchArm arm)
        {
            return !blockingAwaits && arm.Guard is { } guard && ContainsAwait(guard);
        }

        public static SharedReads? Plan(IReadOnlyList<Pattern> patterns, bool suspends = false, bool inPlace = false, IReadOnlyList<SwitchArm>? forwarded = null)
        {
            if(!ClosingProperties.Any)
            {
                return null;
            }

            using var quiet = EmissionDiagnostics.Enter(new DiagnosticBag());
            var reads = new SharedReads(suspends, forwarded);
            foreach(var pattern in patterns)
            {
                if(sharedReads?.tested.Contains(pattern.Node) == true)
                {
                    return null;
                }

                reads.Walk(pattern, "");
            }

            if(!reads.keyed)
            {
                return null;
            }

            reads.Displace(patterns, inPlace);
            if(!reads.Shared.Any())
            {
                return null;
            }

            foreach(var cell in reads.Shared)
            {
                (cell.Seen, cell.Value) = (TemporaryName(), TemporaryName());
            }

            return reads;
        }

        public IDisposable Enter()
        {
            return new Scope(this);
        }

        public void Declare(CSharpWriter writer)
        {
            foreach(var cell in Shared)
            {
                writer.WriteLine($"bool {cell.Seen} = false;");
                writer.WriteLine($"{cell.Type} {cell.Value} = default!;");
            }
        }

        public Cell? Of(PropertySubpattern subpattern)
        {
            return At(subpattern.Node, subpattern.MemberName);
        }

        public Cell? Of(ListPattern list, int? element)
        {
            return At(list.Node, element is { } index ? Place(list, index) : CountPlace);
        }

        public Cell? Copy(Pattern clause)
        {
            return receivers.TryGetValue(clause, out var path) && displaced.Contains(path) ? copies.GetValueOrDefault(path) : null;
        }

        public bool Shares(ListPattern list)
        {
            return Of(list, null) is not null || Enumerable.Range(0, list.Elements.Count).Any(i => Of(list, i) is not null);
        }

        public bool Forwards(IMistType type)
        {
            return forwarded is not null && RefStructs.Is(type);
        }

        public string RenderForwarded(SwitchArm arm, string location, IMistType type, DiagnosticBag diagnostics)
        {
            var arms = forwarded!.ToList();
            var (at, waits) = (arms.IndexOf(arm), arms.FindIndex(Suspends));
            filled = at > waits;
            var test = RenderLocatedPattern(arm.Pattern, location, type, diagnostics);
            filled = false;
            return at != waits ? test : following(at + 1) is { } rest ? $"({waiting(at, test)} || ({rest} && false))" : test;

            string waiting(int index, string matched)
            {
                var needed = arms.Skip(index + 1).SelectMany(later => ForwardedReads(later.Pattern, location)).Distinct().ToList();
                return needed.Count == 0 ? matched : $"({matched} && {string.Join(" && ", needed)})";
            }

            string? following(int next)
            {
                if(next == arms.Count)
                {
                    return null;
                }

                var bindings = BodyWalker.DescendantsAndSelf(arms[next].Pattern).OfType<Pattern>().Select(part => part.Binding).OfType<LocalVariable>();
                using var names = LocalNames.RenamePatternBindings([.. bindings.Distinct().Select(binding => (binding, TemporaryName()))]);
                var tested = waiting(next, RenderLocatedPattern(arms[next].Pattern, location, type, diagnostics));
                var goesOn = arms[next].Guard is not null && !Suspends(arms[next]);
                return following(next + 1) is not { } rest ? tested : goesOn ? $"(({tested} && false) || {rest})" : $"({tested} || {rest})";
            }
        }

        private IEnumerable<string> ForwardedReads(Pattern pattern, string location)
        {
            return pattern switch
            {
                PropertyPattern property => property.Subpatterns.Select(part => Of(part)?.Hold(location + Access(property, part))).OfType<string>(),
                ListPattern list when Of(list, null) is { } count => [count.Hold($"{location}.{CountName(list)}"), .. elements(list, count.Value)],
                NegatedPattern or ConjunctionPattern or DisjunctionPattern => Parts(pattern).SelectMany(part => ForwardedReads(part, location)),
                _ => [],
            };

            IEnumerable<string> elements(ListPattern list, string size)
            {
                return Enumerable.Range(0, list.Elements.Count).Where(i => Of(list, i) is not null)
                    .Select(i => $"({size} < {FixedSize(list)} || {Of(list, i)!.Hold(LocatedElement(list, location, size, i))})");
            }
        }

        public static string Access(PropertyPattern property, PropertySubpattern subpattern)
        {
            return $".{BaseMembers.PatternForwarder(property, subpattern) ?? IdentifierSpelling.Of(subpattern.MemberName)}";
        }

        private Cell? At(object node, string place)
        {
            return paths.TryGetValue((node, place), out var path) && cells[path] is var cell && IsShared(cell) ? cell : null;
        }

        private bool IsShared(Cell cell)
        {
            return forwarded is not null || (cell.Struct is null ? cell.Reads > 1 : displaced.Contains(cell.Struct));
        }

        private void Displace(IReadOnlyList<Pattern> patterns, bool inPlace)
        {
            if(inPlace)
            {
                foreach(var path in patterns.SelectMany(PropertyClauses).Select(clause => receivers.GetValueOrDefault(clause)).OfType<string>())
                {
                    _ = displaced.Add(path);
                    _ = copies.Remove(path);
                }
            }

            if(forwarded is not null)
            {
                displaced.UnionWith(receivers.Values);
                return;
            }

            using var sharing = Enter();
            int before;
            do
            {
                before = displaced.Count;
                displaced.UnionWith(patterns.SelectMany(DisplacedStructClauses).Select(clause => receivers.GetValueOrDefault(clause)).OfType<string>().ToList());
            }
            while(displaced.Count > before);
        }

        private void Walk(Pattern pattern, string path)
        {
            _ = tested.Add(pattern.Node);
            switch(pattern)
            {
                case NegatedPattern negated:
                    Walk(negated.Operand, path);
                    break;

                case ConjunctionPattern conjunction:
                    WalkEach(conjunction.Operands, path);
                    break;

                case DisjunctionPattern disjunction:
                    WalkEach(disjunction.Operands, path);
                    break;

                case TuplePattern tuple:
                    for(var i = 0; i < tuple.Elements.Count; i++)
                    {
                        Walk(tuple.Elements[i], $"{path}({i})");
                    }

                    break;

                case ListPattern list:
                    WalkList(list, $"{path}<{TypeNameEmitter.Emit(list.NarrowedType)}>");
                    break;

                case PropertyPattern property when property.NarrowedType is not UnknownType && !UnknownClosings.ReadsMembers(property):
                    WalkMembers(property, $"{path}<{TypeNameEmitter.Emit(property.NarrowedType)}>");
                    break;
            }
        }

        private void WalkEach(IEnumerable<Pattern> patterns, string path)
        {
            foreach(var pattern in patterns)
            {
                Walk(pattern, path);
            }
        }

        private void WalkMembers(PropertyPattern property, string path)
        {
            var held = TypeNameEmitter.IsValueKind(property.NarrowedType) ? path : null;
            receivers[property] = path;
            if(held is not null && !RefStructs.Is(property.NarrowedType) && !IsBoxedStruct(property.NarrowedType))
            {
                _ = copies.TryAdd(path, new Cell(TypeNameEmitter.Emit(property.NarrowedType), held, false));
            }

            foreach(var subpattern in property.Subpatterns.Where(subpattern => !subpattern.IsMemberFailed && PatternCalls.TestsOrBinds(subpattern.Pattern)))
            {
                var through = ClosingProperties.Through(subpattern.Member as PropertyResult, property.NarrowedType, "", EmissionDiagnostics.Ambient);
                var read = path + (through ?? Access(property, subpattern));
                keyed |= through is not null;
                if(through is not null || IsRepeatable(property, subpattern))
                {
                    Record(subpattern.Node, subpattern.MemberName, read, subpattern.MemberType, subpattern.Pattern, held, Forwards(property.NarrowedType));
                }

                Walk(subpattern.Pattern, read);
            }
        }

        private void WalkList(ListPattern list, string path)
        {
            var counted = PatternCalls.CountOf(list) is null || HoldsAcrossWait(list.NarrowedType) ? null : list.CountMember;
            var through = ClosingProperties.Through(counted, list.NarrowedType, "", EmissionDiagnostics.Ambient);
            keyed |= through is not null;
            var forwards = Forwards(list.NarrowedType);
            if(counted is not null || (forwards && !AlwaysHolds(list, list.NarrowedType)))
            {
                Record(list.Node, CountPlace, path + (through ?? $".{(counted is null ? null : BaseMembers.PatternForwarder(list.NarrowedType, counted)) ?? CountName(list)}"),
                    counted?.Property.Type, tested: null, forwards: forwards);
            }

            for(var i = 0; i < list.Elements.Count; i++)
            {
                if(list.Elements[i] is not { Subpattern: { } part, ScrutineeType: { } type } || !PatternCalls.TestsOrBinds(part))
                {
                    continue;
                }

                var read = path + Place(list, i);
                if(counted is not null || forwards)
                {
                    Record(list.Node, Place(list, i), read, type, part, forwards: forwards);
                }

                Walk(part, read);
            }
        }

        private void Record(object node, string place, string path, IMistType? type, Pattern? tested, string? held = null, bool forwards = false)
        {
            if((type is not null && (AnonymousReach.Mentions(type) || RefStructs.Is(type)))
                || (tested is not null && (WritesPatternReceiver(tested) || BodyWalker.DescendantsAndSelf(tested).Any(node => node is Pattern { Binding.IsRef: true }))))
            {
                return;
            }

            paths[(node, place)] = path;
            _ = cells.TryAdd(path, new Cell(type is null ? "int" : TypeNameEmitter.Emit(type), held, forwards));
            cells[path].Reads++;
        }

        private bool IsRepeatable(PropertyPattern property, PropertySubpattern subpattern)
        {
            return !HoldsAcrossWait(property.NarrowedType) && InstanceSlotReads.Through(property, subpattern) is null
                && TypeNameEmitter.TupleSlots(property.NarrowedType) is null
                && subpattern.Member is PropertyResult { Property.Modifiers.IsStatic: false } or FieldResult { Field.Modifiers.IsStatic: false };
        }

        private bool HoldsAcrossWait(IMistType type)
        {
            return suspends && forwarded is null && RefStructs.Is(type);
        }

        private static string Place(ListPattern list, int element)
        {
            var slice = SlicePosition(list);
            var suffix = list.Elements.Count - element - 1;
            return element == slice ? $"[{element}..{suffix}]" : slice >= 0 && element > slice ? $"[^{suffix + 1}]" : $"[{element}]";
        }

        public sealed class Cell(string type, string? held, bool forwarded)
        {
            public string Type { get; } = type;

            public string? Struct { get; } = held;

            public int Reads { get; set; }

            public string Seen { get; set; } = "";

            public string Value { get; set; } = "";

            public string Hold(string read)
            {
                return $"({Seen} || (({Value} = {read}) is var _ && ({Seen} = true)))";
            }

            public string Read(string read)
            {
                return forwarded && sharedReads?.filled == true ? Value : $"({Seen} ? {Value} : ({Seen} = true) ? {Value} = {read} : {Value})";
            }
        }

        private sealed class Scope : IDisposable
        {
            private readonly SharedReads? previous = sharedReads;

            public Scope(SharedReads reads)
            {
                sharedReads = reads;
            }

            public void Dispose()
            {
                sharedReads = previous;
            }
        }
    }

    private static bool TestedInPlace(Expression scrutinee)
    {
        return scrutinee is LocalReferenceExpression { Local: { IsRef: false, Parameter: null or { Modifier.Direction: ByRefDirection.None } } }
            && TypeNameEmitter.IsValueKind(scrutinee.Type) && TypeNameEmitter.Closed(scrutinee.Type) is not UnionType && !IsBoxedStruct(scrutinee.Type);
    }

    private sealed record SharedStorage(SharedReads Reads, PatternStorage? Located) : PatternStorage(Located?.Location ?? "");
}