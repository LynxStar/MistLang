using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

internal sealed partial class FlowContent
{
    private readonly Dictionary<Pattern, FlowStep> bindings = [];

    public IMistType? Entry(Expression expression, IMistType stored, SlotRefinements? refinements)
    {
        if(Ancestry.Unwrap(stored) is not FunctionType function)
        {
            return null;
        }

        var entered = refinements?.EnteredAs(expression)?.Constituent ?? expression.Type;
        return Ancestry.Unwrap(Close(entered)) is FunctionType original && original.IsPure == function.IsPure ? original : null;
    }

    public TupleRead Tuple(TuplePattern pattern, IMistType subject)
    {
        if(PurityJudge.DefinitionOf(subject) is ITupleType tuple)
        {
            return new(false, pattern.OpenPack is not null, tuple.ElementTypes.Count == pattern.Elements.Count ? [subject] : []);
        }

        if(pattern.Constituent is { } selected)
        {
            return new(false, false, [Close(selected)]);
        }

        if(pattern.CorrelatedInput is { } union)
        {
            return new(false, false, [.. union.Constituents.OfType<ITupleType>()
                .Where(candidate => candidate.ElementTypes.Count == pattern.Elements.Count).Select(Close)]);
        }

        return new(pattern.MatchesByElement, false, pattern.TestedType is { } tested ? [Close(tested)] : []);
    }

    public IReadOnlyList<SlotTest>? SlotTests(IMistType subject, PatternSuccess match, SlotRefinements? refinements)
    {
        var written = match.Path is Expression source ? Close(source.Type) : null;
        return RuntimeValues.Tests(subject, match.Target, refinements, written);
    }

    public PatternSuccess Success(Pattern pattern, IMistType subject)
    {
        var write = pattern.Binding is { } binding
            ? At(bindings.GetValueOrDefault(pattern, new FlowStep(FlowStepKind.Bind, pattern, binding))).Writes.Single()
            : null;
        var path = write?.SourcePath ?? subjects.GetValueOrDefault(pattern);
        var target = Close(pattern.NarrowedType);
        var input = PurityJudge.DefinitionOf(subject);
        var typed = pattern as TypeTestPattern;
        if(pattern is CatchAllPattern)
        {
            return new(SubjectTest.Whole, target, null, write, path);
        }

        var payload = OptionalUnion.InnerType(input);
        if(typed is not null && OptionalUnion.ContainsVoid(input) && (typed.TestsAbsence || OptionalUnion.IsVoid(target)))
        {
            return new(SubjectTest.Absent, target, null, write, path);
        }

        if(typed is not null && input is UnionType && TypeIdentity.Same(subject, target))
        {
            return new(SubjectTest.Whole, target, null, write, path);
        }

        if(payload is not null)
        {
            return new(SubjectTest.Present, target, payload, write, path);
        }

        if(input is UnionType union && typed is not null)
        {
            var written = Close(typed.Constituent ?? typed.NarrowedType);
            var member = union.Constituents.FirstOrDefault(part => TypeIdentity.Same(part, written));
            return new(SubjectTest.Constituent, target, member ?? target, write, path)
            {
                Candidates = typed.TupleSlotConstituents.Count > 1 ? [.. typed.TupleSlotConstituents.Select(Close)] : [],
            };
        }

        return new(typed is null ? SubjectTest.Whole : SubjectTest.Type, target, null, write, path);
    }
}