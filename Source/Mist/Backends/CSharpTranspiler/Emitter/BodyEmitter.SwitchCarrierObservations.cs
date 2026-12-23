using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    /// <summary>
    /// An optional or a union is opened by its access text and never held, so a member no arm has read yet is read from
    /// what the scrutinee's location holds when a test needs it.
    /// </summary>
    private sealed partial class SwitchObservations
    {
        private Decision? PlanConstituent(Pattern pattern, UnionType union, IReadOnlySet<LocalVariable> bindings, Observation carrier)
        {
            if(PatternConstituent(pattern) is not { } constituent || HasTupleSlotAlternatives(pattern) || pattern.Binding?.IsRef == true)
            {
                return null;
            }

            if(!ObservesMember(pattern))
            {
                return new Leaf(pattern, carrier);
            }

            if(pattern is not PropertyPattern { TypeTest: { Refinement: null, TestsAbsence: false, MovesScrutinee: false, Captures.Count: 0 } } property
                || !SameLocationType(property.NarrowedType, constituent) || IsBoxedStruct(constituent))
            {
                return null;
            }

            var payload = Payload(carrier, constituent, union);
            if(WritesUnlocated(property, payload.Stored))
            {
                return null;
            }

            var held = new Present(Within(carrier, constituent, Entry(constituent, union)));
            var members = new PropertyPattern(property.Node, constituent, property.Subpatterns, property.Binding);
            return PlanProperty(members, constituent, bindings, payload) is { } test ? new Group([held, test], All: true) : null;
        }

        private static UnionType? CarrierOf(Observation? input)
        {
            return input is { Inline: true, Type: { } type } && TypeNameEmitter.Closed(type) is UnionType union && !OptionalUnion.IsOptional(union) ? union : null;
        }

        private static Observation Payload(Observation carrier, IMistType constituent, UnionType union)
        {
            var access = Entry(constituent, union);
            var payload = Within(carrier, constituent, TypeNameEmitter.IsValueKind(constituent) ? $"{access}.GetValueOrDefault()" : $"{access}!");
            return payload with { Stored = StoredPayload(carrier, constituent, "") is not null };
        }

        private static string? StoredPayload(Observation input, IMistType payload, string location)
        {
            return IsLocation(input) && input.Type is { } type && TypeNameEmitter.IsValueKind(payload) ? NarrowedLocation(location, input.Loan, type, payload) : null;
        }

        private static bool IsLocation(Observation input)
        {
            return input.Stored || (input.Inline && input.Member is not IMistType);
        }

        private bool WritesUnlocated(Pattern clause, bool located)
        {
            return keepsWrites && WritesTestedCopy(clause) && !(located && WritesPatternReceiver(clause));
        }

        private static string Entry(IMistType constituent, UnionType union)
        {
            return $".{UnionCarrierNames.TestAccessor(TypeNameEmitter.Closed(constituent), union)}";
        }

        private static Observation Within(Observation? receiver, IMistType type, string access)
        {
            return new Observation(receiver, type, null, [], type, access) { Inline = true };
        }
    }
}