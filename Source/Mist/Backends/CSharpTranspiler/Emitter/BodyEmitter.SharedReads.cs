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
/// <see cref="ClosingProperties"/>' indexer, or through a cast to one closing, are one member, nor that a read beside a pattern repeats one inside it.
/// Where patterns read such a member, each member they read more than once is read into a cell, found by its path from the tested
/// value. The cells are declared in the tested expression itself: an <c>is var</c> always matches, so C# has them assigned
/// in every arm, and no position that takes only an expression is lost. A refinement needs none, reading only members that
/// cannot change (MIST0175). C# runs a struct's getters on the struct it tests, so its members stay in the pattern until a
/// closing's read comes before one of its getters; then all of them are read into cells, on that struct or on one copy of it.
/// <para>
/// A member that is itself a struct has its own members read on its cell, so a later arm sees what a getter wrote there. C#
/// lets a ref struct be assigned only to a variable that lives no longer than what it refers to, so the cell of one is
/// declared from a read of the tested value that never runs.
/// </para>
/// <para>
/// C# cannot read a ref struct after an arm's guard has waited, so the arms after the first such arm use only cells.
/// That arm fills them: where it matches, with what they read of the struct; where it does not, by running their tests.
/// </para>
/// </summary>
internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static SharedReads? sharedReads;

    private static bool SplitsPatterns => ClosingProperties.Any || UnsafeReach.IsAbsorbed || QualifiedCall.AnyPropertyConstrainedInCopy();

    private sealed class SharedReads(bool suspends, IReadOnlyList<SwitchArm>? forwarded = null)
    {
        private const string CountPlace = "#";

        private readonly HashSet<object> tested = new(ReferenceEqualityComparer.Instance);

        private readonly Dictionary<(object Node, string Place), string> paths = [];

        private readonly Dictionary<string, Cell> cells = [];

        private readonly Dictionary<object, string> receivers = new(ReferenceEqualityComparer.Instance);

        private readonly HashSet<string> displaced = [];

        private readonly Dictionary<string, Cell> copies = [];

        private readonly HashSet<string> refStructs = [];

        private readonly HashSet<string> refused = [];

        private bool keyed;

        private bool filled;

        private bool named;

        public bool HoldsRefStructs { get; private set; }

        public bool ForwardsArms => forwarded is not null;

        private IEnumerable<Cell> Shared => cells.Values.Where(IsShared).Concat(copies.Where(copy => displaced.Contains(copy.Key)).Select(copy => copy.Value));

        public static SharedReads? Plan(SwitchExpression choice, bool copied, bool forwards = false)
        {
            var arms = PackTuplePatterns.Reached(choice).ToList();
            var suspends = arms.Exists(Suspends);
            return Plan(arms.ConvertAll(arm => arm.Pattern), suspends, !copied && TestedInPlace(choice.Scrutinee), forwards && suspends && RefStructs.Is(choice.Scrutinee.Type) ? arms : null);
        }

        public static bool Suspends(SwitchArm arm)
        {
            return !blockingAwaits && arm.Guard is { } guard && ContainsAwait(guard);
        }

        public static SharedReads? Plan(IReadOnlyList<Pattern> patterns, bool suspends = false, bool inPlace = false, IReadOnlyList<SwitchArm>? forwarded = null)
        {
            if(!SplitsPatterns && !patterns.SelectMany(SlotBases.WithRefinements).OfType<PropertyPattern>().Any(property => property.Subpatterns.Any(subpattern => ReadsRelay(property, subpattern))))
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

                reads.Walk(pattern, "", "");
            }

            if(!reads.keyed)
            {
                return null;
            }

            reads.Displace(patterns, inPlace);
            return reads.Shared.Any() ? reads : null;
        }

        private void NameCells()
        {
            if(named)
            {
                return;
            }

            foreach(var cell in Shared)
            {
                (cell.Seen, cell.Value) = (TemporaryName(), TemporaryName());
            }

            named = true;
        }

        public IDisposable Enter()
        {
            NameCells();
            return new Scope(this);
        }

        public string Cells(string? tested)
        {
            return string.Join(" && ", Shared.Select(cell => $"default(bool) is var {cell.Seen} && {cell.Initial(tested)} is var {cell.Value}"));
        }

        public void Declare(string? tested, CSharpWriter writer)
        {
            NameCells();
            foreach(var cell in Shared)
            {
                writer.WriteLine($"bool {cell.Seen} = false;");
                writer.WriteLine($"{cell.Type} {cell.Value} = {cell.Initial(tested)};");
            }
        }

        public string Hoist(List<HoistedTest> hoisted)
        {
            var tested = HoldsRefStructs ? TemporaryName() : null;
            hoisted.Add(new HoistedTest(Cells(tested), Binds: true));
            return tested is null ? "" : $"var {tested} and ";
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

        public bool ReadsInPlace(IMistType type)
        {
            return (forwarded is not null || HoldsRefStructs) && RefStructs.Is(type);
        }

        public MemberRead Read(Cell cell, string read)
        {
            return cell.InPlace ? new MemberRead(cell.Value, filled && cell.Forwarded ? null : cell.Hold(read), InPlace: true) : new MemberRead(cell.Read(read));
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
                PropertyPattern property => property.Subpatterns.Where(part => Of(part) is not null)
                    .SelectMany(part => held(Of(part)!, UnsharedRead(property, part, location, EmissionDiagnostics.Ambient) ?? location + Access(property, part), part.Pattern)),
                ListPattern list when Of(list, null) is { } count => [count.Hold($"{location}.{CountName(list)}"), .. elements(list, count.Value)],
                NegatedPattern or ConjunctionPattern or DisjunctionPattern => Parts(pattern).SelectMany(part => ForwardedReads(part, location)),
                _ => [],
            };

            IEnumerable<string> elements(ListPattern list, string size)
            {
                return Enumerable.Range(0, list.Elements.Count).Where(i => Of(list, i) is not null)
                    .Select(i => $"({size} < {FixedSize(list)} || ({string.Join(" && ", held(Of(list, i)!, LocatedElement(list, location, size, i), list.Elements[i].Subpattern!))}))");
            }

            IEnumerable<string> held(Cell cell, string read, Pattern tested)
            {
                return cell.Scope is null ? [cell.Hold(read)] : [cell.Hold(read), .. ForwardedReads(tested, cell.Value)];
            }
        }

        public static string Access(PropertyPattern property, PropertySubpattern subpattern)
        {
            return $".{BaseMembers.PatternName(property, subpattern)}";
        }

        private Cell? At(object node, string place)
        {
            return paths.TryGetValue((node, place), out var path) && cells[path] is var cell && IsShared(cell) ? cell : null;
        }

        private bool IsShared(Cell cell)
        {
            return cell.OnlyInPlace ? cell.InPlace : forwarded is not null || (cell.Scope is not null ? HoldsRefStructs : cell.Struct is null ? cell.Reads > 1 : displaced.Contains(cell.Struct));
        }

        private void Displace(IReadOnlyList<Pattern> patterns, bool inPlace)
        {
            HoldsRefStructs = cells.Values.Any(cell => cell.Scope is not null && (forwarded is not null || cell.Reads > 1));
            if(HoldsRefStructs)
            {
                displaced.UnionWith(refStructs);
            }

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
                ReadInPlace();
                return;
            }

            displaced.UnionWith(refused.Where(path => cells.Values.Where(cell => cell.Struct == path).Sum(cell => cell.Reads) > 1));
            using var sharing = new Scope(this);
            int before;
            do
            {
                before = displaced.Count;
                displaced.UnionWith(patterns.SelectMany(DisplacedStructClauses).Select(clause => receivers.GetValueOrDefault(clause)).OfType<string>().ToList());
                ReadInPlace();
            }
            while(displaced.Count > before);
        }

        private void ReadInPlace()
        {
            foreach(var (path, cell) in cells.Where(entry => entry.Value.Scope is null && (entry.Value.Reads > 1 || (entry.Value.Struct is { } within && displaced.Contains(within)))))
            {
                var whole = $"{path}<{cell.Type}>";
                if(displaced.Contains(whole) && copies.Remove(whole))
                {
                    cell.InPlace = true;
                    _ = cell.Struct is null || displaced.Add(cell.Struct);
                }
            }
        }

        private void Walk(Pattern pattern, string path, string? scope)
        {
            _ = tested.Add(pattern.Node);
            switch(pattern)
            {
                case NegatedPattern negated:
                    Walk(negated.Operand, path, scope);
                    break;

                case ConjunctionPattern conjunction:
                    WalkEach(conjunction.Operands, path, scope);
                    break;

                case DisjunctionPattern disjunction:
                    WalkEach(disjunction.Operands, path, scope);
                    break;

                case TuplePattern tuple:
                    for(var i = 0; i < tuple.Elements.Count; i++)
                    {
                        Walk(tuple.Elements[i], $"{path}({i})", scope: null);
                    }

                    break;

                case TypeTestPattern { Binding: not null }:
                    receivers[pattern] = $"{path}<{TypeNameEmitter.Emit(pattern.NarrowedType)}>";
                    break;

                case ListPattern list:
                    WalkList(list, $"{path}<{TypeNameEmitter.Emit(list.NarrowedType)}>", RefStructs.Is(list.NarrowedType) ? scope : null);
                    break;

                case PropertyPattern property when property.NarrowedType is not UnknownType && !UnknownClosings.ReadsMembers(property):
                    WalkMembers(property, $"{path}<{TypeNameEmitter.Emit(property.NarrowedType)}>", RefStructs.Is(property.NarrowedType) ? scope : null);
                    break;
            }
        }

        private void WalkEach(IEnumerable<Pattern> patterns, string path, string? scope)
        {
            foreach(var pattern in patterns)
            {
                Walk(pattern, path, scope);
            }
        }

        private void WalkMembers(PropertyPattern property, string path, string? scope)
        {
            var held = TypeNameEmitter.IsValueKind(property.NarrowedType) ? path : null;
            receivers[property] = path;
            if(scope is not null)
            {
                _ = refStructs.Add(path);
            }

            if(held is not null && !RefStructs.Is(property.NarrowedType) && !IsBoxedStruct(property.NarrowedType))
            {
                _ = copies.TryAdd(path, new Cell(TypeNameEmitter.Emit(property.NarrowedType), held, false));
            }

            foreach(var subpattern in property.Subpatterns.Where(subpattern => !subpattern.IsMemberFailed && PatternCalls.TestsOrBinds(subpattern.Pattern)))
            {
                var through = ClosingProperties.Through(subpattern.Member as PropertyResult, property.NarrowedType, "", EmissionDiagnostics.Ambient);
                var constraint = ReadThrough(property, subpattern);
                var read = path + (through ?? (constraint is null ? "" : $".({constraint.FullyQualifiedName})") + Access(property, subpattern));
                if(UnsafeReach.Refuses(property, subpattern))
                {
                    keyed = true;
                    _ = refused.Add(path);
                }

                keyed |= through is not null || constraint is not null || ReadsRelay(property, subpattern);
                var within = scope is null || !RefStructs.Is(subpattern.MemberType) ? null : scope + Access(property, subpattern);
                var forwards = scope is not null && forwarded is not null;
                if(through is not null || IsRepeatable(property, subpattern) || (forwards && subpattern.Member is not (PropertyResult { Property.Modifiers.IsStatic: true } or FieldResult { Field.Modifiers.IsStatic: true })))
                {
                    Record(subpattern.Node, subpattern.MemberName, read, subpattern.MemberType, subpattern.Pattern, held, forwards, within);
                }

                Walk(subpattern.Pattern, read, within);
            }
        }

        private void WalkList(ListPattern list, string path, string? scope)
        {
            var counted = PatternCalls.CountOf(list) is null || HoldsAcrossWait(list.NarrowedType) ? null : list.CountMember;
            var through = ClosingProperties.Through(counted, list.NarrowedType, "", EmissionDiagnostics.Ambient);
            var constraint = QualifiedCall.ThroughConstraint(list.NarrowedType, counted?.Property);
            keyed |= through is not null || UnsafeReach.Refuses(list) || QualifiedCall.IsConstrainedInCopy(list.NarrowedType, counted?.Property);
            var forwards = scope is not null && forwarded is not null;
            if(counted is not null || (forwards && !AlwaysHolds(list, list.NarrowedType)))
            {
                Record(list.Node, CountPlace, path + (through ?? $"{(constraint is null ? "" : $".({constraint.FullyQualifiedName})")}.{(counted is null ? null : BaseMembers.PatternForwarder(list.NarrowedType, counted)) ?? CountName(list)}"),
                    counted?.Property.Type, tested: null, forwards: forwards);
            }

            for(var i = 0; i < list.Elements.Count; i++)
            {
                if(list.Elements[i] is not { Subpattern: { } part, ScrutineeType: { } type } || !PatternCalls.TestsOrBinds(part))
                {
                    continue;
                }

                var read = path + Place(list, i);
                var within = scope is null || !RefStructs.Is(type) ? null : LocatedElement(list, scope, "0", i);
                var repeats = counted is not null || forwards;
                if(repeats || (within is null && TypeNameEmitter.IsValueKind(type)))
                {
                    Record(list.Node, Place(list, i), read, type, part, forwards: forwards, scope: within, onlyInPlace: !repeats);
                }

                Walk(part, read, within);
            }
        }

        private void Record(object node, string place, string path, IMistType? type, Pattern? tested, string? held = null, bool forwards = false, string? scope = null,
            bool onlyInPlace = false)
        {
            if((type is not null && (AnonymousReach.Mentions(type) || (RefStructs.Is(type) && scope is null)))
                || (tested is not null && (WritesPatternReceiver(tested) || BodyWalker.DescendantsAndSelf(tested).Any(node => node is Pattern { Binding.IsRef: true }))))
            {
                return;
            }

            paths[(node, place)] = path;
            _ = cells.TryAdd(path, new Cell(type is null ? "int" : TypeNameEmitter.Emit(type), held, forwards, scope) { OnlyInPlace = onlyInPlace });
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

        public sealed class Cell(string type, string? held, bool forwarded, string? scope = null)
        {
            public string Type { get; } = type;

            public string? Struct { get; } = held;

            public string? Scope { get; } = scope;

            public bool Forwarded { get; } = forwarded;

            public bool InPlace { get; set; } = scope is not null;

            public bool OnlyInPlace { get; init; }

            public int Reads { get; set; }

            public string Seen { get; set; } = "";

            public string Value { get; set; } = "";

            public string Initial(string? tested)
            {
                return Scope is null || tested is null ? $"default({Type})!" : $"(false ? {tested}{Scope} : default({Type})!)";
            }

            public string Hold(string read)
            {
                return ReadOnce(Seen, Value, read, inPlace: true);
            }

            public string Read(string read)
            {
                return Forwarded && sharedReads?.filled == true ? Value : ReadOnce(Seen, Value, read, inPlace: false);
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
        return IsValueLocal(scrutinee) && TypeNameEmitter.IsValueKind(scrutinee.Type) && TypeNameEmitter.Closed(scrutinee.Type) is not UnionType && !IsBoxedStruct(scrutinee.Type);
    }

    private readonly record struct MemberRead(string Text, string? Hold = null, bool InPlace = false)
    {
        public string Test(string test)
        {
            return Hold is null ? test : $"({Hold} && {test})";
        }
    }

    private sealed record SharedStorage(SharedReads Reads, PatternStorage? Located) : PatternStorage(Located?.Location ?? "");
}