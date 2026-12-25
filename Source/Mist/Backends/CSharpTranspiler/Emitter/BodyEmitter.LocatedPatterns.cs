using System.Globalization;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static bool BorrowsPatternReceiver(Pattern pattern, IMistType scrutinee)
    {
        return BorrowsBesideSlot(pattern, scrutinee) || WritesPatternReceiver(pattern);
    }

    private static bool BorrowsBesideSlot(Pattern pattern, IMistType scrutinee)
    {
        return RunsStructGetterBesideSlot(pattern, scrutinee) || sharedReads?.ReadsInPlace(scrutinee) == true;
    }

    private static bool TestsReceiverItself(Pattern pattern, IMistType scrutinee)
    {
        return RunsGetterBesideInstanceSlot(StructClauses(pattern, scrutinee)) || WritesPatternReceiver(pattern);
    }

    private static bool WritesPatternReceiver(Pattern pattern)
    {
        return FlowGraphs.Shared.Check() is { } ownership
            && BodyWalker.DescendantsAndSelf(pattern).Any(node => ownership.WritablePatternReceiverOf(node) is not null);
    }

    // C# tests a by-value local in place unless the switch copies it, and any other struct scrutinee on one copy, so its getters write to that.
    private static PatternStorage? LocateTestedSource(
        IEnumerable<Pattern> patterns, Expression scrutinee, DiagnosticBag diagnostics, PatternLocationBinding[] bindings, bool copied = false)
    {
        if(bindings.Length > 0 || patterns.Any(pattern => TestsLocalItself(pattern, scrutinee)) || (!copied && IsValueLocal(scrutinee)))
        {
            return LocatePatternSource(scrutinee, diagnostics, bindings);
        }

        var held = TemporaryName();
        return new PatternStorage(held, $"{RenderAt(scrutinee, RelationalPrecedence, diagnostics)} is var {held}");
    }

    private static bool IsValueLocal(Expression scrutinee)
    {
        return scrutinee is LocalReferenceExpression { Local: { IsRef: false, Parameter: var parameter } } && (parameter is null || !LendingConvention.PassesLocation(parameter));
    }

    private static bool TestsLocalItself(Pattern pattern, Expression scrutinee)
    {
        return WritesPatternReceiver(pattern) || (TestsReceiverItself(pattern, scrutinee.Type)
            && scrutinee is LocalReferenceExpression { Local: { IsRef: false, Parameter: null or { Modifier.Direction: ByRefDirection.None } } });
    }

    private static bool CopiesScrutinee(SwitchExpression choice, bool native)
    {
        var arms = PackTuplePatterns.Reached(choice).ToList();
        return (!native || arms.Exists(arm => arm.Guard is not null)) && !arms.Exists(arm => RunsGetterBesideInstanceSlot(StructClauses(arm.Pattern, choice.Scrutinee.Type)));
    }

    // C# copies anything but a by-value local before it tests it, and a getter then runs on the copy.
    private static bool BorrowsTested(Pattern pattern, Expression scrutinee, PatternStorage storage)
    {
        var copies = storage.Copy is null && sharedReads?.ForwardsArms != true
            && (storage.Location.AsSpan().ContainsAny('.', '[') || (storage.Selection is null && scrutinee is LocalReferenceExpression && !IsValueLocal(scrutinee)));
        return copies ? TestsReceiverItself(pattern, scrutinee.Type) : BorrowsPatternReceiver(pattern, scrutinee.Type);
    }

    private static bool TestsEachArm(SwitchExpression choice, bool copied)
    {
        using var quiet = EmissionDiagnostics.Enter(new DiagnosticBag());
        return SwitchPatternStorage(choice, new DiagnosticBag(), copied, TestsReceiverItself) is { } storage
            && (storage.Selection is not null || RetestsLocation(choice, storage) || choice.Arms.Any(arm => TestsReceiverItself(arm.Pattern, choice.Scrutinee.Type)));
    }

    private static bool TestsCopyOfLocation(SwitchExpression choice, PatternStorage? storage, bool copied)
    {
        return SplitsPatterns && storage is { Selection: null } && (copied || !IsValueLocal(choice.Scrutinee)) && !TestsEachArm(choice, copied);
    }

    private static string RenderLocatedMember(Pattern pattern, string read, IMistType type, DiagnosticBag diagnostics)
    {
        if(!RunsStructGetterBesideSlot(pattern, type) || WritesPatternReceiver(pattern))
        {
            return RenderLocatedPattern(pattern, read, type, diagnostics);
        }

        if(PropertyClauses(pattern).Select(clause => sharedReads?.Copy(clause)).FirstOrDefault(copy => copy is not null) is { } copied)
        {
            return $"({copied.Hold(read)} && {RenderLocatedPattern(pattern, copied.Value, type, diagnostics)})";
        }

        var held = TemporaryName();
        return $"({read} is var {held} && {RenderLocatedPattern(pattern, held, type, diagnostics)})";
    }

    // C# structural patterns can copy a struct scrutinee before calling an accessor.
    private static string RenderLocatedPattern(Pattern pattern, string location, IMistType type, DiagnosticBag diagnostics, string? loan = null)
    {
        if(sharedReads?.Forwards(type) == true && AlwaysHolds(pattern, type))
        {
            return "true is var _";
        }

        if(BorrowsPatternReceiver(pattern, type))
        {
            switch(pattern)
            {
                case PropertyPattern property when SameLocationType(type, property.NarrowedType) && RepeatsMember(property) && CellBindings(property).ToList() is { Count: > 0 } repeated:
                    return RenderBindingLast(repeated, () => RenderLocatedProperties(property, location, type, diagnostics));
                case PropertyPattern property when SameLocationType(type, property.NarrowedType):
                    return RenderLocatedProperties(property, location, type, diagnostics);
                case PropertyPattern property when WritesPatternReceiver(property) && RenderNarrowedProperties(property, location, loan, type, diagnostics) is { } narrowed:
                    return narrowed;
                case ListPattern list when SameLocationType(type, list.NarrowedType) && (PatternCalls.CountOf(list) is not null || sharedReads?.Forwards(type) == true):
                    return RenderLocatedList(list, location, diagnostics);
                case ConjunctionPattern conjunction:
                    var bound = SplitsPatterns && !RunsGetterBesideInstanceSlot(StructClauses(conjunction, type)) ? StructBindings(conjunction, location, type).ToList() : [];
                    return RenderBindingLast(bound, () => string.Join(" && ", conjunction.Operands.Select(part => RenderLocatedPattern(part, location, type, diagnostics, loan))));
                case DisjunctionPattern disjunction:
                    return "(" + string.Join(" || ", disjunction.Operands.Select(part => RenderLocatedPattern(part, location, type, diagnostics, loan))) + ")";
                case NegatedPattern negated:
                    return $"!({RenderLocatedPattern(negated.Operand, location, type, diagnostics, loan)})";
            }
        }

        using var subject = Subject(type);
        return EnumVariantTested(pattern) is { } variant
            ? $"({VariantTest(location, variant, diagnostics)})"
            : RenderPatternCondition(pattern, location, diagnostics);
    }

    private static string? RenderNarrowedProperties(PropertyPattern property, string location, string? loan, IMistType type, DiagnosticBag diagnostics)
    {
        var reference = TypeNameEmitter.IsReferenceKind(TypeNameEmitter.Closed(property.NarrowedType));
        var payload = reference ? null : NarrowedLocation(location, loan, type, property.NarrowedType);
        if(testsNarrowedCopies || (payload is null && !reference))
        {
            return null;
        }

        var holder = payload is null ? new LocalVariable(TemporaryName(), property.NarrowedType) : null;
        string test;
        using(Subject(type))
        {
            test = RenderPatternCondition(new PropertyPattern(property.Node, property.NarrowedType, [], holder, property.TypeTest), location, diagnostics);
        }

        var members = new PropertyPattern(property.Node, property.NarrowedType, property.Subpatterns, property.Binding);
        return $"({test} && {RenderLocatedPattern(members, payload ?? holder!.Name, property.NarrowedType, diagnostics)})";
    }

    private static string? NarrowedLocation(string location, string? loan, IMistType type, IMistType narrowed)
    {
        var stored = loan is null ? StoredLocations.Of(location, type, narrowed, narrowed: true)
            : BorrowedCarrier.Member(type, narrowed) is { } member ? $"{loan}.{member}" : null;
        if(stored is not null)
        {
            LifetimeLowering.RequireRuntime();
        }

        return stored;
    }

    private static string RenderBindingLast(List<(LocalVariable Binding, string Location)> late, Func<string> render)
    {
        string tests;
        using(LocalNames.RenamePatternBindings([.. late.Select(bound => (bound.Binding, TemporaryName()))]))
        {
            tests = render();
        }

        return $"({string.Join(" && ", late.Select(bound => $"{bound.Location} is var {LocalNames.Of(bound.Binding)}").Prepend(tests))})";
    }

    private static bool RepeatsMember(PropertyPattern property)
    {
        return property.Subpatterns.DistinctBy(part => part.MemberName).Count() < property.Subpatterns.Count;
    }

    private static IEnumerable<(LocalVariable Binding, string Location)> StructBindings(Pattern pattern, string location, IMistType type)
    {
        var named = TypeNameEmitter.IsValueKind(type) && location.All(letter => char.IsLetterOrDigit(letter) || letter is '_' or '@');
        return WholeBindings(pattern).Where(binding => named && LocalNames.PatternLocation(binding) is null && SameLocationType(type, binding.Type))
            .Select(binding => (binding, location)).Concat(CellBindings(pattern));
    }

    private static IEnumerable<(LocalVariable Binding, string Location)> CellBindings(Pattern pattern)
    {
        return PropertyClauses(pattern).SelectMany(clause => clause.Subpatterns)
            .SelectMany(part => sharedReads?.Of(part) is { InPlace: true } cell ? StructBindings(part.Pattern, cell.Value, part.MemberType) : CellBindings(part.Pattern));
    }

    private static void EmitBindingLast(Pattern pattern, List<HoistedTest>? hoisted, Action emit)
    {
        var late = hoisted is null || (pattern is PropertyPattern property && !RepeatsMember(property)) ? [] : CellBindings(pattern).ToList();
        using(LocalNames.RenamePatternBindings([.. late.Select(bound => (bound.Binding, TemporaryName()))]))
        {
            emit();
        }

        hoisted?.AddRange(late.Select(bound => new HoistedTest($"{bound.Location} is var {LocalNames.Of(bound.Binding)}", Binds: true)));
    }

    private static bool AlwaysHolds(Pattern pattern, IMistType type)
    {
        return !PatternCalls.TestsOrBinds(pattern)
            || pattern is ListPattern { Binding: null, Elements: [{ IsSlice: true, Subpattern: null }] }
            || (pattern is TypeTestPattern { Binding: null, Refinement: null, TestsAbsence: false, MovesScrutinee: false } && SameLocationType(type, pattern.NarrowedType));
    }

    private static string RenderLocatedProperties(PropertyPattern property, string location, IMistType type, DiagnosticBag diagnostics)
    {
        var tests = new List<string>();
        if(!TypeNameEmitter.IsValueKind(type) && location != ReceiverSpelling.This)
        {
            var present = TemporaryName();
            tests.Add($"{location} is {{ }} {present}");
            location = present;
        }

        if(property.TypeTest is { Refinement: { } } test)
        {
            tests.Add(RenderLocatedPattern(test, location, type, diagnostics));
        }

        foreach(var part in property.Subpatterns)
        {
            if(!PatternCalls.TestsOrBinds(part.Pattern))
            {
                continue;
            }

            if(SlotRead(property, part, location, diagnostics) is { } read)
            {
                tests.Add(read.Test(RenderLocatedPattern(part.Pattern, read.Text, part.MemberType, diagnostics)));
                continue;
            }

            var name = BaseMembers.PatternName(property, part);
            tests.Add(RenderLocatedMember(part.Pattern, $"{location}.{name}", part.MemberType, diagnostics));
        }

        if(property.Binding is { } binding && LocalNames.PatternLocation(binding) is null)
        {
            tests.Add($"{location} is var {LocalNames.Of(binding)}");
        }

        return tests.Count == 0 ? "true" : "(" + string.Join(" && ", tests) + ")";
    }

    private static string RenderLocatedList(ListPattern list, string location, DiagnosticBag diagnostics)
    {
        CheckListSlice(list, diagnostics);
        var size = TemporaryName();
        var slice = SlicePosition(list);
        var dispatched = DynamicOperands.Spells(list.NarrowedType);
        location = dispatched ? $"(({TypeNameEmitter.Dynamic}){location})" : location;
        var tests = new List<string>
        {
            $"{shared(null, UnsafeReach.Count(list, location) ?? ConstrainedCount(list, location) ?? ClosingProperties.Through(list.CountMember, list.NarrowedType, location, diagnostics) ?? $"{(dispatched ? "(int)" : "")}{location}.{CountName(list)}").Text} is var {size}",
            $"{size} {(slice < 0 ? "==" : ">=")} {FixedSize(list)}",
        };
        for(var i = 0; i < list.Elements.Count; i++)
        {
            if(list.Elements[i] is not { Subpattern: { } part, ScrutineeType: { } type } || !PatternCalls.TestsOrBinds(part))
            {
                continue;
            }

            var element = LocatedElement(list, location, size, i);
            var read = shared(i, dispatched && !DynamicOperands.Spells(type) && !TypeParameterOccurrences.BearsUnknown(type) ? $"({TypeNameEmitter.Emit(type)}){element}" : dispatched ? OpenedRead(element, type, part) : element);
            tests.Add(read.InPlace ? read.Test(RenderLocatedPattern(part, read.Text, type, diagnostics)) : RenderLocatedMember(part, read.Text, type, diagnostics));
        }

        return "(" + string.Join(" && ", tests) + ")";

        MemberRead shared(int? element, string read)
        {
            return sharedReads?.Of(list, element) is { } cell ? sharedReads.Read(cell, read) : new MemberRead(read);
        }
    }

    private static string? ConstrainedCount(ListPattern list, string location)
    {
        return QualifiedCall.ThroughConstraint(list.NarrowedType, list.CountMember?.Property) is { } closing
            ? $"(({TypeNameEmitter.Emit(closing)}){location}).{CountName(list)}" : null;
    }

    private static string CountName(ListPattern list)
    {
        return list.CountMember is { } member && BaseMembers.PatternForwarder(SlotBases.Matched(list), member) is { } forwarder ? forwarder
            : QualifiedCall.IsConstrainedInCopy(list.NarrowedType, list.CountMember?.Property)
                && QualifiedCall.Name(list.NarrowedType, list.CountMember!.Property) is { } named ? named
            : (PatternCalls.CountOf(list) ?? Indexability.Count(OptionalPatternSubject(list.NarrowedType) ?? list.NarrowedType, scope: null)?.Property) is { } count
                ? IdentifierSpelling.Of(count.Name) : "Length";
    }

    private static int FixedSize(ListPattern list)
    {
        return list.Elements.Count - (SlicePosition(list) < 0 ? 0 : 1);
    }

    private static string LocatedElement(ListPattern list, string location, string size, int index)
    {
        var slice = SlicePosition(list);
        var suffix = list.Elements.Count - index - 1;
        if(index == slice)
        {
            return RenderLocatedSlice(list, location, size, index, suffix);
        }

        var position = LocatedIndex(list, size, index, slice >= 0 && index > slice, suffix + 1);
        return UnsafeReach.Element(list, list.Indexer, location, position) ?? $"{location}[{position}]";
    }

    private static void CheckListSlice(ListPattern list, DiagnosticBag diagnostics)
    {
        if(list.Slice is { Method: { } promoted } && AsyncPromotion.IsPromoted(promoted))
        {
            diagnostics.ReportAtNodeTyped(
                BackendDiagnostics.UnsupportedImplicitSlice, list.Node, null,
                DiagnosticSnapshot.Type(list.NarrowedType), DiagnosticSnapshot.Symbol(promoted, promoted.Name), new EnumValue("it waits on a task a list pattern has no place to wait for"));
        }

        ReportUnreachedSlice(list.Slice, list.NarrowedType, list.Node, diagnostics);
    }

    private static int SlicePosition(ListPattern list)
    {
        for(var i = 0; i < list.Elements.Count; i++)
        {
            if(list.Elements[i].IsSlice)
            {
                return i;
            }
        }

        return -1;
    }

    private static string LocatedIndex(ListPattern list, string size, int index, bool fromEnd, int offset)
    {
        if(list.Reads is null && list.Indexer is not null)
        {
            return fromEnd ? $"^{offset}" : $"({TypeNames.Of("System.Index")}){index}";
        }

        return fromEnd ? $"{size} - {offset}" : index.ToString(CultureInfo.InvariantCulture);
    }

    private static string RenderLocatedSlice(ListPattern list, string location, string size, int start, int suffix)
    {
        return list.Slice?.Method is { } method
            ? $"{location}.{BaseMembers.PatternForwarder(list, method) ?? IdentifierSpelling.Of(method.Name)}({start}, {size} - {start + suffix})"
            : UnsafeReach.Element(list, list.Slice?.Indexer, location, $"{start}..^{suffix}") ?? $"{location}[{start}..^{suffix}]";
    }
}