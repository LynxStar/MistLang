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
    private sealed partial class SwitchObservations(bool allowStackStorage = false, bool narrows = false)
    {
        private readonly List<Observation> reads = [];

        private readonly List<Observation> narrowings = [];

        public bool HasReads => reads.Count != 0;

        public void Declare(CSharpWriter writer)
        {
            foreach(var read in reads)
            {
                writer.WriteLine($"bool {read.Seen} = false;");
                writer.WriteLine($"{Spelled(read)} {read.Value} = default!;");
            }
        }

        public string Cells()
        {
            return string.Join(" && ", reads.Select(read => $"default(bool) is var {read.Seen} && default({Spelled(read)})! is var {read.Value}"));
        }

        private static string Spelled(Observation read)
        {
            return read.Type is { } type ? TypeNameEmitter.EmitInferable(type) : "int";
        }

        public Decision? Plan(Pattern pattern, IMistType type)
        {
            return Plan(pattern, type, new HashSet<LocalVariable>());
        }

        public Decision? Plan(SwitchArm arm, IMistType type, IReadOnlySet<LocalVariable> bindings)
        {
            return Plan(arm.Pattern, type, bindings);
        }

        private Decision? Plan(Pattern pattern, IMistType type, IReadOnlySet<LocalVariable> bindings, Observation? input = null)
        {
            return pattern switch
            {
                PropertyPattern property => PlanProperty(property, type, bindings, input),
                ConjunctionPattern conjunction => PlanGroup(conjunction.Operands, type, bindings, input, all: true),
                DisjunctionPattern disjunction => PlanGroup(disjunction.Operands, type, bindings, input, all: false),
                NegatedPattern negated => Plan(negated.Operand, type, bindings, input) is { } operand ? new Invert(operand) : null,
                TypeTestPattern test when DeferredSwitchTail.IsSubjectType(test, type, allowBinding: true)
                    && test.Binding?.IsRef != true => TypeNameEmitter.IsValueKind(type) ? Accept(test.Binding, bindings, input) : new Leaf(test, input),
                TypeTestPattern { Refinement: null, MovesScrutinee: false, Captures.Count: 0, Binding: null or { IsRef: false } }
                    when input is not null => new Leaf(pattern, input),
                TypeTestPattern test when narrows && Tests(test) => new Narrow(test, type),
                CatchAllPattern catchAll when catchAll.Binding?.IsRef != true => Accept(catchAll.Binding, bindings, input),
                ComparisonPattern or RegexPattern when input is not null => new Leaf(pattern, input),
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

        private Observation ObserveTupleElement(Observation? input, IMistType receiver, IMistType slot, int position)
        {
            return Observe(input, position, Unaliased(TypeNameEmitter.Closed(receiver)), [], slot, "." + ValueTupleNesting.Path(position));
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

                if(all && part is Narrow { Test.NarrowedType: var narrowed })
                {
                    if(Narrowed(narrowed) is not { } held)
                    {
                        return null;
                    }

                    (type, input) = (narrowed, held);
                }
            }

            return new Group(parts, all);
        }

        private static bool Tests(TypeTestPattern test)
        {
            return test is { Refinement: null, TestsAbsence: false, MovesScrutinee: false, UnionInput: null, Captures.Count: 0, Binding: null or { IsRef: false } };
        }

        private Observation? Narrowed(IMistType type)
        {
            if(!TypeNameEmitter.IsReferenceKind(type) || type is UnknownType || OptionalUnion.IsOptional(type) || SlotBases.Asked(type) is not null)
            {
                return null;
            }

            var previous = narrowings.Find(narrowed => narrowed.Type == type);
            if(previous is null)
            {
                previous = new Observation(null, type, null, [], type, "") { Cast = TypeNameEmitter.Emit(type) };
                narrowings.Add(previous);
            }

            return previous;
        }

        private Decision? PlanProperty(PropertyPattern property, IMistType type, IReadOnlySet<LocalVariable> bindings, Observation? input)
        {
            if(narrows && input is null && property.TypeTest is { } narrowing && !DeferredSwitchTail.IsSubjectType(narrowing, type))
            {
                return Tests(narrowing) && Narrowed(narrowing.NarrowedType) is { } held
                    && PlanProperty(new PropertyPattern(property.Node, property.NarrowedType, property.Subpatterns, property.Binding), narrowing.NarrowedType, bindings, held) is { } members
                        ? new Group([new Narrow(narrowing, type), members], All: true)
                        : null;
            }

            var payload = OptionalPayload(input);
            var receiver = payload ?? type;
            if(property.NarrowedType != receiver || (OptionalUnion.IsOptional(type) && payload is null) ||
                IsBoxedStruct(receiver) || receiver is UnknownType || property.Binding?.IsRef == true ||
                (property.TypeTest is { } typeTest && !DeferredSwitchTail.IsSubjectType(typeTest, receiver)))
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
                PropertyResult { Property: { Name: "Length", Modifiers.IsIntrinsic: true } } &&
                HasIntrinsicListLength(property.NarrowedType))
            {
                return IntrinsicLength(receiver);
            }

            var receiverType = Unaliased(TypeNameEmitter.Closed(property.NarrowedType));
            var namedTuple = receiverType as NamedTupleType;
            var tuple = namedTuple?.Underlying ?? receiverType as TupleType;
            if(member.Member is FieldResult { Field: var field } && tuple is not null &&
                !tuple.ElementTypes.Any(type => type is SpreadType) && tuple.DeclaredIndex(field, namedTuple?.ElementNames) is { } position)
            {
                return ObserveTupleElement(receiver, receiverType, member.MemberType, position);
            }

            var access = ClosingProperties.Through(member.Member as PropertyResult, property.NarrowedType, "", EmissionDiagnostics.Ambient)
                ?? $".{BaseMembers.PatternForwarder(property, member) ?? IdentifierSpelling.Of(member.MemberName)}";
            return ObserveMember(receiver, member.Member, member.MemberType, access);
        }

        private Observation? ObserveMember(Observation? receiver, LookupResult member, IMistType type, string access)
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

            return Observe(receiver, identity.Member, identity.DeclaringType, identity.BaseConstructions, type, access);
        }

        private Observation Observe(Observation? receiver, object member, IMistType? declaringType,
            IReadOnlyList<ConstructedType> baseConstructions, IMistType? type, string access)
        {
            var previous = reads.FirstOrDefault(read => ReferenceEquals(read.Receiver, receiver) &&
                Equals(read.Member, member) && read.Type == type &&
                read.DeclaringType == declaringType && read.BaseConstructions.SequenceEqual(baseConstructions));
            if(previous is not null)
            {
                return previous;
            }

            var read = new Observation(receiver, member, declaringType, baseConstructions, type, access);
            reads.Add(read);
            return read;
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
                Narrow narrow => RenderNarrow(narrow, subject, diagnostics),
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

        private static string RenderNarrow(Narrow narrow, string? subject, DiagnosticBag diagnostics)
        {
            using var receiver = Subject(narrow.Subject);
            return RenderPatternCondition(narrow.Test, Value(null, subject), diagnostics);
        }

        private static string RenderLeaf(Leaf leaf, string? subject, DiagnosticBag diagnostics)
        {
            using var receiver = Subject(leaf.Input?.Type ?? leaf.Pattern.NarrowedType);
            var value = Value(leaf.Input, subject);
            return EnumVariantTested(leaf.Pattern) is { } variant
                ? $"({value} == {BodyEmitter.Render(variant, diagnostics)})"
                : RenderPatternCondition(leaf.Pattern, value, diagnostics);
        }

        private static string RenderDemand(Demand demand, string? subject, DiagnosticBag diagnostics)
        {
            var read = demand.Read;
            var test = Render(demand.Test, subject, diagnostics);
            if(subject is null && StackInput(read.Receiver))
            {
                return test;
            }

            var receiver = Value(read.Receiver, subject, unwrapOptional: true);
            return $"(({read.Seen} || (({read.Value} = {receiver}{read.Access}) is var _ && ({read.Seen} = true))) && {test})";
        }

        public static bool StackInput(Observation? input)
        {
            return input is null || (input.Type is { } type && RefStructs.Is(type));
        }

        private static IMistType? OptionalPayload(Observation? input)
        {
            return input?.Type is { } type ? OptionalUnion.InnerType(Unaliased(TypeNameEmitter.Closed(type))) : null;
        }

        private bool CanStore(IMistType type)
        {
            return (allowStackStorage || !RefStructs.Is(type)) && !AnonymousReach.Mentions(type);
        }

        private static string Value(Observation? input, string? subject, bool unwrapOptional = false)
        {
            if(input?.Cast is { } cast)
            {
                return $"(({cast})(object){Value(null, subject)})";
            }

            var value = input?.Value ?? subject ?? throw new InvalidOperationException("The switch continuation needs its original receiver.");
            return unwrapOptional && OptionalPayload(input) is { } payload && TypeNameEmitter.IsValueKind(payload)
                ? $"{value}.GetValueOrDefault()" : value;
        }

        public sealed record Observation(Observation? Receiver, object Member, IMistType? DeclaringType,
            IReadOnlyList<ConstructedType> BaseConstructions, IMistType? Type, string Access)
        {
            public string Seen { get; } = TemporaryName();

            public string Value { get; } = TemporaryName();

            public string? Cast { get; init; }
        }

        public abstract record Decision;

        public sealed record Bind(LocalVariable Local, Observation? Input, bool UnwrapOptional = false) : Decision;

        public sealed record Narrow(TypeTestPattern Test, IMistType Subject) : Decision;

        public sealed record Leaf(Pattern Pattern, Observation? Input) : Decision;

        public sealed record Present(Observation? Input) : Decision;

        public sealed record Demand(Observation Read, Decision Test) : Decision;

        public sealed record Invert(Decision Operand) : Decision;

        public sealed record Group(IReadOnlyList<Decision> Parts, bool All) : Decision;
    }
}