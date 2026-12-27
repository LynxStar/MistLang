using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Patterns;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts;

internal sealed class MatchPlan(PatternSuccess success)
{
    public LocalVariable? Binding => success.Binding is { Condition: WriteCondition.Match } write ? write.Destination.Root.Binding : null;
    public IMistType Target => success.Target;
    public IMistType? Opens => success.Opens;
    public bool Whole => success.Test == SubjectTest.Whole;
    public bool Absent => success.Test == SubjectTest.Absent;
    public bool Present => success.Test == SubjectTest.Present;
    public ConvertKind Extraction => Present ? ConvertKind.Unwrap : ConvertKind.Take;
}

internal sealed partial class BodyContent
{
    public MatchPlan Match(Pattern pattern, IMistType subject)
    {
        return new(content.Success(pattern, subject));
    }
}