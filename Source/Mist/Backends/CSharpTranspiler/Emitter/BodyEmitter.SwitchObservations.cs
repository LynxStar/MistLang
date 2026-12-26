using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    internal static string ReadOnce(string seen, string value, string access, bool inPlace)
    {
        var capture = $"{value} = {access}";
        var remember = $"({seen} = true)";
        return inPlace
            ? $"({seen} || (({capture}) is var _ && {remember}))"
            : $"({seen} ? {value} : {remember} ? {capture} : {value})";
    }

    private sealed partial class SwitchObservations(bool allowStackStorage = false, bool observesCasts = false, PatternStorage? storage = null, bool keepsWrites = false)
    {
        private readonly List<Observation> reads = [];

        public bool HasReads => Cells.Any();

        private IEnumerable<Observation> Cells => reads.Where(read => !read.Inline);

        public void Declare(CSharpWriter writer)
        {
            foreach(var read in Cells)
            {
                writer.WriteLine($"bool {read.Seen} = false;");
                writer.WriteLine($"{ValueType(read)} {read.Value} = default!;");
            }
        }

        public string Declarations(string subject)
        {
            return string.Join(" && ", Cells.Select(read => $"default(bool) is var {read.Seen} && {Unread(read, subject)} is var {read.Value}"));
        }

        /// <summary>
        /// An untaken read gives the inferred variable the escape scope of the stack-only value it will hold, which
        /// default does not.
        /// </summary>
        private static string Unread(Observation read, string subject)
        {
            return read.Type is { } type && RefStructs.Is(type)
                ? $"(false ? {Value(read.Receiver, subject, unwrapOptional: true)}{read.Access} : default!)"
                : $"default({ValueType(read)})";
        }

        private static string ValueType(Observation read)
        {
            return read.Type is { } type ? TypeNameEmitter.EmitInferable(type) : "int";
        }

        public Decision? Plan(SwitchArm arm, IMistType type, IReadOnlySet<LocalVariable> bindings, bool opensCarrier = false)
        {
            return opensCarrier ? PlanOpened(arm.Pattern, type, bindings) : Plan(arm.Pattern, type, bindings);
        }

        public Decision? PlanOpened(Pattern pattern, IMistType type, IReadOnlySet<LocalVariable> bindings)
        {
            return Plan(pattern, type, bindings, TypeNameEmitter.Closed(type) is UnionType
                ? Within(null, type, "") with { Stored = storage is not null, Loan = storage?.TestedLoan } : null);
        }

        private Decision? Plan(Pattern pattern, IMistType type, IReadOnlySet<LocalVariable> bindings, Observation? input = null)
        {
            return pattern switch
            {
                TypeTestPattern or PropertyPattern or ComparisonPattern or RegexPattern or ListPattern or TuplePattern
                    when CarrierOf(input) is { } union => PlanConstituent(pattern, union, bindings, input!),
                PropertyPattern property => PlanProperty(property, type, bindings, input),
                ConjunctionPattern conjunction => PlanGroup(conjunction.Operands, type, bindings, input, all: true),
                DisjunctionPattern disjunction => PlanGroup(disjunction.Operands, type, bindings, input, all: false),
                NegatedPattern negated => Plan(negated.Operand, type, bindings, input) is { } operand ? new Invert(operand) : null,
                TypeTestPattern test when DeferredSwitchTail.IsSubjectType(test, type, allowBinding: true)
                    && test.Binding?.IsRef != true => TypeNameEmitter.IsValueKind(type) ? Accept(test.Binding, bindings, input) : new Leaf(test, input),
                TypeTestPattern { Refinement: null, MovesScrutinee: false, Captures.Count: 0, Binding: null or { IsRef: false } }
                    when input is not null || (observesCasts && IsReferenceValue(type)) => new Leaf(pattern, input),
                CatchAllPattern catchAll when catchAll.Binding?.IsRef != true => Accept(catchAll.Binding, bindings, input),
                ComparisonPattern or RegexPattern when input is not null || (observesCasts && IsReferenceValue(type)) => new Leaf(pattern, input),
                ListPattern list => PlanList(list, type, bindings, input),
                TuplePattern tuple => PlanTuple(tuple, type, bindings, input),
                _ => null,
            };
        }

        private Decision? PlanTuple(TuplePattern tuple, IMistType type, IReadOnlySet<LocalVariable> bindings, Observation? input)
        {
            var payload = OptionalPayload(input);
            var receiver = payload ?? type;
            if(tuple is { MovesScrutinee: true } or { CorrelatedInput: not null } or { Binding.IsRef: true } ||
                PackTuplePatterns.Lowering(tuple) != (false, null) ||
                TypeNameEmitter.TupleSlots(receiver) is not { } slots || slots.Count != tuple.Elements.Count)
            {
                return null;
            }

            var parts = new List<Decision>();
            if(payload is not null)
            {
                parts.Add(new Present(input));
            }

            if(tuple.Binding is { } binding && bindings.Contains(binding))
            {
                parts.Add(new Bind(binding, input, UnwrapOptional: payload is not null));
            }

            for(var i = 0; i < slots.Count; i++)
            {
                var element = tuple.Elements[i];
                if(element is CatchAllPattern { Binding: null })
                {
                    continue;
                }

                var slot = slots[i];
                if(!CanStore(slot))
                {
                    return null;
                }

                var read = ObserveTupleElement(input, receiver, slot, i);
                if(Plan(element, slot, bindings, read) is not { } test)
                {
                    return null;
                }

                parts.Add(new Demand(read, test));
            }

            return new Group(parts, All: true);
        }

        private Observation ObserveTupleElement(Observation? input, IMistType receiver, IMistType slot, int position, bool located = false)
        {
            return Observe(input, position, Unaliased(TypeNameEmitter.Closed(receiver)), [], slot, () => "." + ValueTupleNesting.Path(position), located);
        }

        private Decision? PlanGroup(IReadOnlyList<Pattern> patterns, IMistType type, IReadOnlySet<LocalVariable> bindings, Observation? input, bool all)
        {
            var parts = new List<Decision>();
            foreach(var pattern in patterns)
            {
                if(Plan(pattern, type, bindings, input) is not { } part)
                {
                    return null;
                }

                parts.Add(part);
                if(all && CarrierOf(input) is { } union && PatternConstituent(pattern) is { } constituent)
                {
                    (type, input) = (constituent, Payload(input!, constituent, union));
                }
            }

            return new Group(parts, all);
        }

        private Decision? PlanProperty(PropertyPattern property, IMistType type, IReadOnlySet<LocalVariable> bindings, Observation? input)
        {
            var payload = OptionalPayload(input);
            var receiver = payload ?? type;
            if(observesCasts && property.NarrowedType is var narrowed && narrowed != receiver &&
                TypeNameEmitter.IsReferenceKind(narrowed) && IsReferenceValue(receiver))
            {
                var cast = Observe(input, narrowed, null, [], narrowed, () => $" as {TypeNameEmitter.EmitInferable(narrowed)}");
                return Plan(property, narrowed, bindings, cast) is { } test ? new Demand(cast, test) : null;
            }

            if(property.NarrowedType != receiver || (OptionalUnion.IsOptional(type) && payload is null) ||
                IsBoxedStruct(receiver) || receiver is UnknownType || property.Binding?.IsRef == true ||
                (property.TypeTest is { } typeTest && !DeferredSwitchTail.IsSubjectType(typeTest, receiver)) ||
                (payload is not null && WritesUnlocated(property, StoredPayload(input!, payload, "") is not null)))
            {
                return null;
            }

            var parts = new List<Decision>();
            if(payload is not null || !TypeNameEmitter.IsValueKind(receiver))
            {
                parts.Add(new Present(input));
            }

            if(property.Binding is { } binding && bindings.Contains(binding))
            {
                parts.Add(new Bind(binding, input, UnwrapOptional: payload is not null));
            }

            foreach(var member in property.Subpatterns)
            {
                if(member.Pattern is CatchAllPattern { Binding: null })
                {
                    continue;
                }

                if(Observe(property, member, input) is not { } read ||
                    Plan(member.Pattern, member.MemberType, bindings, read) is not { } test)
                {
                    return null;
                }

                parts.Add(new Demand(read, test));
            }

            return new Group(parts, All: true);
        }

        private Observation? Observe(PropertyPattern property, PropertySubpattern member, Observation? receiver)
        {
            if(!CanStore(member.MemberType) || member.IsMemberFailed)
            {
                return null;
            }

            if(member.Member is TypeResult { Type: TypeParameter { Name: "Length", IsDependent: true } } or
                PropertyResult { Property: { Name: "Length", IsSupplied: true } } &&
                HasIntrinsicListLength(property.NarrowedType))
            {
                return IntrinsicLength(receiver);
            }

            var located = observesCasts && member.Member is FieldResult && HoldsStruct(member.MemberType, member.Pattern) && WritesPatternReceiver(member.Pattern);
            var receiverType = Unaliased(TypeNameEmitter.Closed(property.NarrowedType));
            var namedTuple = receiverType as NamedTupleType;
            var tuple = namedTuple?.Underlying ?? receiverType as TupleType;
            if(member.Member is FieldResult { Field: var field } && tuple is not null &&
                !tuple.ElementTypes.Any(type => type is SpreadType) && tuple.DeclaredIndex(field, namedTuple?.ElementNames) is { } position)
            {
                return ObserveTupleElement(receiver, receiverType, member.MemberType, position, located);
            }

            var access = ClosingProperties.Through(member.Member as PropertyResult, property.NarrowedType, "", EmissionDiagnostics.Ambient)
                ?? $".{BaseMembers.PatternName(property, member)}";
            return ObserveMember(receiver, member.Member, member.MemberType, access, located);
        }

        private Observation? ObserveMember(Observation? receiver, LookupResult member, IMistType type, string access, bool located = false)
        {
            var identity = member switch
            {
                FieldResult { Field.Modifiers.IsStatic: false } field => (Member: field.Field, field.DeclaringType, field.BaseConstructions),
                PropertyResult { Property.Modifiers: { IsRef: false, IsStatic: false } } result =>
                    (Member: (object)result.Property, result.DeclaringType, result.BaseConstructions),
                _ => default,
            };
            if(identity.Member is null)
            {
                return null;
            }

            return Observe(receiver, identity.Member, identity.DeclaringType, identity.BaseConstructions, type, () => access, located);
        }

        private Observation Observe(Observation? receiver, object member, IMistType? declaringType,
            IReadOnlyList<ConstructedType> baseConstructions, IMistType? type, Func<string> access, bool located = false)
        {
            located &= !OpensCopy(receiver);
            var previous = reads.FirstOrDefault(read => Origin(read.Receiver) == Origin(receiver) &&
                Equals(read.Member, member) && read.Type == type &&
                read.DeclaringType == declaringType && read.BaseConstructions.SequenceEqual(baseConstructions));
            if(previous is not null)
            {
                previous.Inline |= located;
                return ReferenceEquals(previous.Receiver, receiver) ? previous : previous with { Receiver = receiver };
            }

            var read = new Observation(receiver, member, declaringType, baseConstructions, type, access) { Inline = located };
            reads.Add(read);
            return read;
        }

        /// <summary>
        /// The value an optional or a union holds is reached through a copy C# makes at each read, unless its location is known.
        /// A member written in place on such a copy would lose the write before the next member is read, so the arms share one
        /// copy of that member instead.
        /// </summary>
        private static bool OpensCopy(Observation? input)
        {
            var payload = OptionalPayload(input);
            var opened = payload ?? (input is { Member: IMistType, Type: { } constituent } ? constituent : null);
            return opened is not null && TypeNameEmitter.IsValueKind(opened)
                && !(payload is null ? input!.Stored : StoredPayload(input!, payload, "") is not null);
        }

        private static bool HoldsStruct(IMistType type, Pattern pattern)
        {
            return TypeNameEmitter.IsValueKind(type)
                || (TypeNameEmitter.Closed(type) is UnionType && PropertyClauses(pattern).Any(clause => TypeNameEmitter.IsValueKind(clause.NarrowedType)));
        }

        private static ReadCell? Origin(Observation? input)
        {
            while(input is { Member: IMistType })
            {
                input = input.Receiver;
            }

            return input?.Cell;
        }

        private static Decision Accept(LocalVariable? binding, IReadOnlySet<LocalVariable> bindings, Observation? input)
        {
            return binding is not null && bindings.Contains(binding) ? new Bind(binding, input) : new Group([], All: true);
        }

        public static string Render(Decision decision, string? subject, DiagnosticBag diagnostics)
        {
            return decision switch
            {
                Bind bind => $"({Value(bind.Input, subject, bind.UnwrapOptional)} is var {LocalNames.Of(bind.Local)})",
                Leaf leaf => RenderLeaf(leaf, subject, diagnostics),
                Present present => $"({Value(present.Input, subject)} is not null)",
                ListLength length => $"({length.Input.Value} {(length.Exact ? "==" : ">=")} {length.Required})",
                ListShape list => RenderListShape(list, subject, diagnostics),
                Demand demand => RenderDemand(demand, subject, diagnostics),
                Invert invert => $"!({Render(invert.Operand, subject, diagnostics)})",
                Group { Parts.Count: 0, All: var all } => all ? "true" : "false",
                Group group => $"({string.Join(group.All ? " && " : " || ", group.Parts.Select(part => Render(part, subject, diagnostics)))})",
                _ => throw new InvalidOperationException(),
            };
        }

        private static string RenderLeaf(Leaf leaf, string? subject, DiagnosticBag diagnostics)
        {
            using var receiver = Subject(leaf.Input?.Type ?? leaf.Pattern.NarrowedType);
            var value = Value(leaf.Input, subject);
            if(CarrierOf(leaf.Input) is { } union)
            {
                return RenderPatternCondition(leaf.Pattern, value, diagnostics, union);
            }

            return EnumVariantTested(leaf.Pattern) is { } variant
                ? $"({VariantTest(value, variant, diagnostics)})"
                : RenderPatternCondition(leaf.Pattern, value, diagnostics);
        }

        private static string RenderDemand(Demand demand, string? subject, DiagnosticBag diagnostics)
        {
            var read = demand.Read;
            var test = Render(demand.Test, subject, diagnostics);
            if(read.Inline || (subject is null && StackInput(read.Receiver)))
            {
                return test;
            }

            var receiver = Value(read.Receiver, subject, unwrapOptional: true);
            var held = ReadOnce(read.Seen, read.Value, receiver + read.Access, inPlace: true);
            return $"({held} && {test})";
        }

        public static bool StackInput(Observation? input)
        {
            return input is null || (input.Type is { } type && RefStructs.Is(type));
        }

        private static IMistType? OptionalPayload(Observation? input)
        {
            return input?.Type is { } type ? OptionalUnion.InnerType(Unaliased(TypeNameEmitter.Closed(type))) : null;
        }

        private static bool IsReferenceValue(IMistType type)
        {
            return TypeNameEmitter.IsReferenceKind(OptionalUnion.InnerType(type) ?? type);
        }

        private bool CanStore(IMistType type)
        {
            return (allowStackStorage || !RefStructs.Is(type)) && !AnonymousReach.Mentions(type);
        }

        private static string Value(Observation? input, string? subject, bool unwrapOptional = false)
        {
            var value = input is { Stored: true, Receiver: { } carrier } ? StoredPayload(carrier, input.Type!, Value(carrier, subject))!
                : input is { Inline: true } ? Value(input.Receiver, subject, unwrapOptional: true) + input.Access
                : input?.Value ?? subject ?? throw new InvalidOperationException("The switch continuation needs its original receiver.");
            return unwrapOptional && OptionalPayload(input) is { } payload && TypeNameEmitter.IsValueKind(payload)
                ? StoredPayload(input!, payload, value) ?? $"{value}.GetValueOrDefault()" : value;
        }

        public sealed class ReadCell
        {
            public string Seen => field ??= TemporaryName();

            public string Value => field ??= TemporaryName();

            public bool Inline { get; set; }
        }

        public sealed record Observation(Observation? Receiver, object Member, IMistType? DeclaringType,
            IReadOnlyList<ConstructedType> BaseConstructions, IMistType? Type, Func<string> RenderAccess)
        {
            public ReadCell Cell { get; } = new();

            public string Access => RenderAccess();

            public string Seen => Cell.Seen;

            public string Value => Cell.Value;

            public bool Stored { get; init; }

            public string? Loan { get; init; }

            /// <summary>
            /// Every copy of an observation shares this, so an arm that writes the member in place moves the reads the
            /// earlier arms already planned there too.
            /// </summary>
            public bool Inline
            {
                get => Cell.Inline;
                set => Cell.Inline = value;
            }
        }

        public abstract record Decision;

        public sealed record Bind(LocalVariable Local, Observation? Input, bool UnwrapOptional = false) : Decision;

        public sealed record Leaf(Pattern Pattern, Observation? Input) : Decision;

        public sealed record Present(Observation? Input) : Decision;

        public sealed record Demand(Observation Read, Decision Test) : Decision;

        public sealed record Invert(Decision Operand) : Decision;

        public sealed record Group(IReadOnlyList<Decision> Parts, bool All) : Decision;
    }
}