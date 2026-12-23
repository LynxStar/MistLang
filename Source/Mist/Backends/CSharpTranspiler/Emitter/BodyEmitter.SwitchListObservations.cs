using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Patterns;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private sealed partial class SwitchObservations
    {
        private Decision? PlanList(ListPattern list, IMistType type, IReadOnlySet<LocalVariable> bindings, Observation? input)
        {
            if(BodyWalker.DescendantsAndSelf(list).Any(node => node is Pattern { Binding.IsRef: true }))
            {
                return null;
            }

            var payload = OptionalPayload(input);
            if(list.NarrowedType != (payload ?? type) || (payload is not null && WritesUnlocated(list, StoredPayload(input!, payload, "") is not null)))
            {
                return null;
            }

            var parts = new List<Decision>();
            if(payload is not null || !TypeNameEmitter.IsValueKind(list.NarrowedType))
            {
                parts.Add(new Present(input));
            }

            if(list.Elements is [{ IsSlice: true, Subpattern: null }])
            {
                return new ListShape(list, new Group(parts, All: true));
            }

            var size = ListSize(list, input);
            if(size is null)
            {
                return new Leaf(list, input);
            }

            var slice = SlicePosition(list);
            var required = list.Elements.Count - (slice < 0 ? 0 : 1);
            parts.Add(new Demand(size, new ListLength(size, required, Exact: slice < 0)));

            for(var i = 0; i < list.Elements.Count; i++)
            {
                var element = list.Elements[i];
                if(!PatternCalls.TestsOrBinds(element.Subpattern))
                {
                    continue;
                }

                if(element is not { ScrutineeType: { } itemType, Subpattern: { } pattern } || !CanStore(itemType))
                {
                    return null;
                }

                var suffix = list.Elements.Count - i - 1;
                var read = ListElement(list, input, size, slice, i, suffix, itemType);
                var test = Plan(pattern, itemType, bindings, read);
                if(test is null && BodyWalker.DescendantsAndSelf(pattern).Any(node => node is PropertyPattern or ListPattern))
                {
                    return null;
                }

                parts.Add(new Demand(read, test ?? new Leaf(pattern, read)));
            }

            return new ListShape(list, new Group(parts, All: true));
        }

        private Observation ListElement(ListPattern list, Observation? input, Observation size, int slice, int index, int suffix, IMistType type)
        {
            if(index == slice)
            {
                var sliceMember = (object?)list.Slice?.Indexer ?? list.Slice?.Method;
                return Observe(input, new ListProjection(ListAccess.Slice, sliceMember, index, suffix), null, [], type,
                    RenderLocatedSlice(list, "", size.Value, index, suffix));
            }

            var indexer = list.Indexer ?? list.Reads?.Indexer;
            var fromEnd = slice >= 0 && index > slice;
            var position = LocatedIndex(list, size.Value, index, fromEnd, suffix + 1);
            var key = new ListProjection(fromEnd ? ListAccess.FromEnd : ListAccess.FromStart, indexer, fromEnd ? suffix + 1 : index, 0);
            return Observe(input, key, null, [], type, $"[{position}]");
        }

        private Observation? ListSize(ListPattern list, Observation? receiver)
        {
            if(list.CountMember is { } count)
            {
                var access = ClosingProperties.Through(count, list.NarrowedType, "", EmissionDiagnostics.Ambient)
                    ?? $".{BaseMembers.PatternForwarder(list.NarrowedType, count) ?? IdentifierSpelling.Of(count.Property.Name)}";
                return ObserveMember(receiver, count, count.Property.Type, access);
            }

            return HasIntrinsicListLength(list.NarrowedType) ? IntrinsicLength(receiver) : null;
        }

        private Observation IntrinsicLength(Observation? receiver)
        {
            return Observe(receiver, nameof(Array.Length), null, [], null, ".Length");
        }

        private static bool HasIntrinsicListLength(IMistType type)
        {
            var name = SlotLift.Definition(Unaliased(TypeNameEmitter.Closed(type))).FullyQualifiedName;
            return name == WellKnownTypes.Array.FullyQualifiedName || name == WellKnownTypes.Span.FullyQualifiedName ||
                name == WellKnownTypes.ReadOnlySpan.FullyQualifiedName || name == WellKnownTypes.String.FullyQualifiedName;
        }

        private static string RenderListShape(ListShape list, string? subject, DiagnosticBag diagnostics)
        {
            CheckListSlice(list.Pattern, diagnostics);
            return Render(list.Test, subject, diagnostics);
        }

        private enum ListAccess { FromStart, FromEnd, Slice }

        private sealed record ListProjection(ListAccess Access, object? Member, int Start, int End);

        public sealed record ListLength(Observation Input, int Required, bool Exact) : Decision;

        public sealed record ListShape(ListPattern Pattern, Decision Test) : Decision;
    }
}