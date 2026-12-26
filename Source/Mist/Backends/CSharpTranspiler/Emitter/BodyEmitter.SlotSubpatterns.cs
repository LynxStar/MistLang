using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A property pattern that names a dependent parameter. The closing answers it rather than the object
/// (<see cref="InstanceSlotReads"/>), so no C# property pattern can name it: the matched value is bound and the
/// slot, read as <c>value.N</c> is, is tested beside the pattern. What is written after the slot is tested after it, against
/// the bound value, so a slot guards the members it precedes. A property <see cref="ClosingProperties"/> declares as a C#
/// indexer has no name a C# pattern could give either, and is tested the same way, as is a list pattern that counts by one.
/// So is a member a copy reaches only through the closing its parameter's constraint names (<see cref="QualifiedCall"/>).
/// </summary>
internal static partial class BodyEmitter
{
    internal static bool ReadsSlot(Pattern pattern)
    {
        return SlotBases.WithRefinements(pattern).Any(node => InstanceSlotReads.Of(node).Any() || ReadsClosingProperty(node));
    }

    internal static bool ReadsClosingProperty(object node)
    {
        return node switch
        {
            PropertyPattern property => property.Subpatterns.Any(subpattern => ReadsClosing(property, subpattern)),
            ListPattern list => sharedReads?.Shares(list) == true || ClosingProperties.IsKeyed(list.CountMember, list.NarrowedType) || HasNoListShape(list) || UnsafeReach.Refuses(list)
                || QualifiedCall.IsConstrainedInCopy(list.NarrowedType, list.CountMember?.Property),
            _ => false,
        };
    }

    // C# matches a list pattern against a type whose count and indexer it finds by name, which neither `dynamic` nor a nominal base offers.
    private static bool HasNoListShape(ListPattern list)
    {
        return DynamicOperands.Spells(list.NarrowedType) || BaseMembers.PatternReads(list).Any();
    }

    private static bool ReadsClosing(PropertyPattern property, PropertySubpattern subpattern)
    {
        return sharedReads?.Of(subpattern) is not null || ClosingProperties.IsKeyed(subpattern.Member as PropertyResult, property.NarrowedType) || UnsafeReach.Refuses(property, subpattern)
            || ReadThrough(property, subpattern) is not null || ReadsRelay(property, subpattern);
    }

    private static bool ReadsRelay(PropertyPattern property, PropertySubpattern subpattern)
    {
        return subpattern.Member is PropertyResult && ConfinedDefaultRelays.IsProperty(BaseMembers.PatternName(property, subpattern));
    }

    private static IMistType? ReadThrough(PropertyPattern property, PropertySubpattern subpattern)
    {
        return QualifiedCall.ThroughConstraint(property.NarrowedType, (subpattern.Member as PropertyResult)?.Property);
    }

    private static bool RunsStructGetterBesideSlot(Pattern pattern, IMistType scrutinee)
    {
        if(!TypeNameEmitter.IsValueKind(scrutinee) || IsBoxedStruct(scrutinee))
        {
            return false;
        }

        var clauses = StructClauses(pattern, scrutinee);
        return RunsGetterBesideInstanceSlot(clauses)
            || clauses.Exists(clause => clause.Subpatterns.Any(subpattern => sharedReads?.Of(subpattern) is not null))
            || (SplitsPatterns && (sharedReads is null || !RefStructs.Is(scrutinee)) && DisplacedStructClauses(pattern).Intersect(clauses).Any());
    }

    private static List<PropertyPattern> StructClauses(Pattern pattern, IMistType scrutinee)
    {
        return [.. PropertyClauses(pattern).Where(clause => SameLocationType(scrutinee, clause.NarrowedType))];
    }

    private static bool RunsGetterBesideInstanceSlot(List<PropertyPattern> clauses)
    {
        return clauses.Exists(clause => InstanceSlotReads.Of(clause).Any()) && clauses.Exists(clause => clause.Subpatterns.Any(RunsGetter));
    }

    private static bool RunsGetter(PropertySubpattern subpattern)
    {
        return subpattern.Member is PropertyResult { Property: { Modifiers.IsStatic: false } property } && Evaluations.Runs(property);
    }

    private static List<PropertyPattern> DisplacedStructClauses(Pattern pattern)
    {
        var found = new List<PropertyPattern>();
        var beside = false;
        visit(pattern);
        return found;

        void visit(Pattern part)
        {
            beside |= part is ListPattern ? ReadsClosingProperty(part)
                : part is NegatedPattern or DisjunctionPattern && SlotBases.WithRefinements(part).Any(ReadsClosingProperty);
            switch(part)
            {
                case PropertyPattern property:
                    foreach(var subpattern in property.Subpatterns.Where(subpattern => PatternCalls.TestsOrBinds(subpattern.Pattern)))
                    {
                        if(beside && RunsGetter(subpattern) && TypeNameEmitter.IsValueKind(property.NarrowedType))
                        {
                            found.Add(property);
                        }

                        beside |= ReadsClosing(property, subpattern);
                        visit(subpattern.Pattern);
                    }

                    break;

                default:
                    foreach(var nested in Parts(part))
                    {
                        visit(nested);
                    }

                    break;
            }
        }
    }

    private static IEnumerable<Pattern> Parts(Pattern pattern)
    {
        return pattern switch
        {
            NegatedPattern negated => [negated.Operand],
            ConjunctionPattern conjunction => conjunction.Operands,
            DisjunctionPattern disjunction => disjunction.Operands,
            TuplePattern tuple => tuple.Elements,
            ListPattern list => list.Elements.Select(element => element.Subpattern).OfType<Pattern>(),
            _ => [],
        };
    }

    private static IEnumerable<PropertyPattern> PropertyClauses(Pattern pattern)
    {
        return pattern switch
        {
            PropertyPattern property => [property],
            NegatedPattern negated => PropertyClauses(negated.Operand),
            ConjunctionPattern conjunction => conjunction.Operands.SelectMany(PropertyClauses),
            DisjunctionPattern disjunction => disjunction.Operands.SelectMany(PropertyClauses),
            _ => [],
        };
    }

    private static (int At, Pattern Tested)? StructBesideSlot(IReadOnlyList<Pattern> operands)
    {
        for(var at = 0; at < operands.Count; at++)
        {
            var lead = operands[at];
            if(lead is not (TypeTestPattern or PropertyPattern) || !TypeNameEmitter.IsValueKind(lead.NarrowedType))
            {
                continue;
            }

            var refinement = (lead as TypeTestPattern)?.Refinement;
            var rest = operands.Skip(lead is PropertyPattern ? at : at + 1).ToList();
            rest.InsertRange(0, refinement is null ? [] : Conjuncts(refinement));
            var tested = rest is [var only] ? only : new ConjunctionPattern(lead.Node, lead.NarrowedType, rest);
            return PatternTypeTest(lead) is { TestsAbsence: true } or { MovesScrutinee: true }
                || (PatternTypeTest(lead) is { Refinement: not null } && !WritesTestedCopy(tested))
                || (lead is TypeTestPattern { Binding: { } binding } && (LocalNames.PatternLocation(binding) is not null
                    || ConstructionLowering.TracksStructFields(TypeNameEmitter.Closed(binding.Type))))
                || !RunsStructGetterBesideSlot(tested, lead.NarrowedType)
                    ? null
                    : (at, tested);
        }

        return null;
    }

    private static bool EmitStructBesideSlot(ConjunctionPattern conjunction, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var operands = Conjuncts(conjunction).ToArray();
        if(hoisted is null || StructBesideSlot(operands) is not var (at, tested))
        {
            return false;
        }

        foreach(var operand in operands.Take(at))
        {
            EmitPattern(operand, ConjunctionPrecedence, hoisted, writer, diagnostics);
            writer.Append(" and ");
        }

        var lead = operands[at];
        if(PatternTypeTest(lead) is { } test)
        {
            var unbound = new TypeTestPattern(test.Node, test.Refinement is null ? test.NarrowedType : Requirement.Unrefined(test.NarrowedType), binding: null, test.Constituent)
            {
                UnionInput = test.UnionInput,
                Captures = test.Captures,
                TupleSlotConstituents = test.TupleSlotConstituents,
            };
            EmitPattern(unbound, ConjunctionPrecedence, hoisted, writer, diagnostics, matchCarrier: false);
            writer.Append(" and ");
        }

        var held = TemporaryName();
        writer.Append($"{{ }} {held}");
        if(PropertyClauses(tested).Select(clause => sharedReads?.Copy(clause)).FirstOrDefault(copy => copy is not null) is { } copied)
        {
            hoisted.Add(new HoistedTest(copied.Hold(held), ReadsSlot: true));
            held = copied.Value;
        }

        hoisted.Add(new HoistedTest(RenderLocatedPattern(tested, held, lead.NarrowedType, diagnostics), ReadsSlot: true));
        if(lead is TypeTestPattern { Binding: { } binding })
        {
            hoisted.Add(new HoistedTest($"{held} is var {LocalNames.Designation(binding)}", Binds: true));
        }

        return true;
    }

    private static bool EmitBoundCopy(TypeTestPattern test, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(hoisted is null || sharedReads?.Copy(test) is not { } copy || test is not { Refinement: null, TestsAbsence: false, MovesScrutinee: false, Binding: { } binding }
            || LocalNames.PatternLocation(binding) is not null || ConstructionLowering.TracksStructFields(TypeNameEmitter.Closed(binding.Type)))
        {
            return false;
        }

        var held = TemporaryName();
        using(LocalNames.RenamePatternBinding(binding, held))
        {
            EmitTypeTest(test, hoisted, writer, diagnostics);
        }

        hoisted.Add(new HoistedTest($"{copy.Hold(held)} && {copy.Value} is var {LocalNames.Designation(binding)}", ReadsSlot: true));
        return true;
    }

    private static bool SlotTested(List<HoistedTest> hoisted)
    {
        return hoisted.Any(test => test.ReadsSlot);
    }

    private static int EmitNativeSubpatterns(PropertyPattern? property, int start, List<string> clause, List<HoistedTest>? hoisted, DiagnosticBag diagnostics)
    {
        var tuple = TypeNameEmitter.TupleSlots(property?.NarrowedType) is not null;
        var next = start;
        for(; property is not null && next < property.Subpatterns.Count; next++)
        {
            var subpattern = property.Subpatterns[next];
            var keyed = ClosingProperties.IsKeyed(subpattern.Member as PropertyResult, property.NarrowedType) || UnsafeReach.Refuses(property, subpattern)
                || ReadThrough(property, subpattern) is not null || ReadsRelay(property, subpattern);
            if(keyed && !PatternCalls.TestsOrBinds(subpattern.Pattern))
            {
                continue;
            }

            if(InstanceSlotReads.Through(property, subpattern) is not null || keyed || (hoisted is not null && (SlotTested(hoisted) || sharedReads?.Of(subpattern) is not null || WaitsForTest(hoisted, subpattern))))
            {
                break;
            }

            using var member = Subject(subpattern.MemberType);
            var tested = new CSharpWriter();
            if(tuple)
            {
                EmitStoredElementPattern(subpattern.Pattern, hoisted, tested, diagnostics);
            }
            else
            {
                EmitPattern(subpattern.Pattern, 0, hoisted, tested, diagnostics);
            }

            clause.Add($"{BaseMembers.PatternName(property, subpattern)}: {tested}");
        }

        return next;
    }

    private static void HoistFromSlot(PropertyPattern property, int next, string held, List<HoistedTest>? hoisted, DiagnosticBag diagnostics)
    {
        if(hoisted is null)
        {
            EmissionDiagnostics.Report(diagnostics, "dependent parameter pattern", TypeDisplay.Mist(property.NarrowedType), property.Node);
            return;
        }

        var bound = held;
        var copy = sharedReads?.Copy(property);
        if(copy is not null)
        {
            hoisted.Add(new HoistedTest(copy.Hold(held), ReadsSlot: true));
            held = copy.Value;
        }

        while(next < property.Subpatterns.Count)
        {
            var subpattern = property.Subpatterns[next];
            if(PatternCalls.TestsOrBinds(subpattern.Pattern) && SlotRead(property, subpattern, held, diagnostics) is { } read)
            {
                using var member = Subject(subpattern.MemberType);
                hoisted.Add(new HoistedTest(read.InPlace ? read.Test(RenderLocatedPattern(subpattern.Pattern, read.Text, subpattern.MemberType, diagnostics))
                    : RenderPatternCondition(subpattern.Pattern, read.Text, diagnostics), ReadsSlot: true));
                next++;
                continue;
            }

            var clause = new List<string>();
            HoistAfterSlot(held, hoisted, nested =>
            {
                next = EmitNativeSubpatterns(property, next, clause, nested, diagnostics);
                return $"{{ {string.Join(", ", clause)} }}";
            });
        }

        if(copy is not null && property.Binding is not null)
        {
            hoisted.Add(new HoistedTest($"({bound} = {held}) is var _"));
        }

        if(ReferenceEquals(bindingCopies?.Tests, hoisted))
        {
            bindingCopies!.Place(bound);
        }
    }

    private static void EmitListByClosing(ListPattern list, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(PatternCalls.CountOf(list) is null && sharedReads?.Shares(list) != true && (!DynamicOperands.Spells(list.NarrowedType) || AlwaysHolds(list, list.NarrowedType)))
        {
            writer.Append("{ }");
            return;
        }

        if(hoisted is null)
        {
            EmissionDiagnostics.Report(diagnostics, "list pattern on a closing", TypeDisplay.Mist(list.NarrowedType), list.Node);
            return;
        }

        var held = TemporaryName();
        writer.Append($"{{ }} {held}");
        hoisted.Add(new HoistedTest(RenderLocatedList(list, held, diagnostics), ReadsSlot: true));
    }

    private static void EmitListAfterSlot(ListPattern list, List<HoistedTest> hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var held = TemporaryName();
        writer.Append($"var {held}");
        HoistAfterSlot(held, hoisted, nested =>
        {
            var tested = new CSharpWriter();
            EmitListPattern(list, nested, tested, diagnostics);
            return tested.ToString();
        });
    }

    private static void HoistAfterSlot(string held, List<HoistedTest> hoisted, Func<List<HoistedTest>, string> render)
    {
        var nested = new List<HoistedTest>();
        using(ReferenceEquals(bindingCopies?.Tests, hoisted) ? new BindingCopies(nested, bindingCopies!.OptionalGuardReceiver) : null)
        {
            hoisted.Add(new HoistedTest($"({held} is {render(nested)})"));
        }

        hoisted.AddRange(nested);
    }

    private static MemberRead? SlotRead(PropertyPattern property, PropertySubpattern subpattern, string held, DiagnosticBag diagnostics)
    {
        var read = UnsharedRead(property, subpattern, held, diagnostics);
        return sharedReads?.Of(subpattern) is { } cell ? sharedReads.Read(cell, read ?? held + SharedReads.Access(property, subpattern))
            : read is null ? null : new MemberRead(read);
    }

    private static string? UnsharedRead(PropertyPattern property, PropertySubpattern subpattern, string held, DiagnosticBag diagnostics)
    {
        if(InstanceSlotReads.Through(property, subpattern) is null && !UnsafeReach.Refuses(property, subpattern) && ReadThrough(property, subpattern) is null && !ReadsRelay(property, subpattern))
        {
            return ClosingProperties.Through(subpattern.Member as PropertyResult, property.NarrowedType, held, diagnostics);
        }

        var local = new LocalVariable(held, property.NarrowedType);
        using var named = LocalNames.RenamePatternBinding(local, held);
        return Render(
            new MemberAccessExpression(
                subpattern.Node, new LocalReferenceExpression(subpattern.Node, local), subpattern.MemberName, subpattern.MemberType, member: subpattern.Member),
            diagnostics);
    }
}