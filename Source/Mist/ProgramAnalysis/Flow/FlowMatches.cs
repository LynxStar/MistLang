using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

internal enum SubjectTest
{
    Whole,
    Absent,
    Present,
    Constituent,
    Type,
}

internal sealed record PatternSuccess(SubjectTest Test, IMistType Target, IMistType? Opens, FlowWrite? Binding, object? Path);

internal sealed partial class FlowContent
{
    private readonly Dictionary<Pattern, FlowStep> bindings = [];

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
        if(payload is not null && typed is not null && (typed.TestsAbsence || OptionalUnion.IsVoid(target)))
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
            return new(SubjectTest.Constituent, target, member, write, path);
        }

        return new(typed is null ? SubjectTest.Whole : SubjectTest.Type, target, null, write, path);
    }
}