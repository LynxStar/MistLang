using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;

namespace Mist.ProgramAnalysis.Content;

internal sealed partial record PatternReads
{
    public static Expression? ReceiverOf(object parent, object child, Expression? scrutinee)
    {
        if(child is not (Pattern or PropertySubpattern or ListPatternElement or SwitchArm))
        {
            return null;
        }

        return parent switch
        {
            IsPatternExpression test => test.Scrutinee,
            SwitchExpression match => match.Scrutinee,
            PropertySubpattern { IsMemberFailed: true } => null,
            _ => scrutinee,
        };
    }

    public ImmutableArray<SwitchArm> Arms { get; init; } = [];
    public ImmutableArray<object> Tests { get; init; } = [];
    public IEnumerable<PropertySubpattern> Members => Tests.OfType<PropertySubpattern>();
    public IEnumerable<ListPosition> Elements => Tests.OfType<ListPosition>();
    public ImmutableArray<Pattern> Parts { get; init; } = [];
    public bool Count => Tests is [ListPattern, ..];
    public int RequiredLength { get; init; }
    public bool HasSlice { get; init; }
}

internal sealed record ListPosition(int Offset, ListPatternElement Element, bool RelativeToCount = false);

internal sealed record SubjectPath(object Parent, object Part);

internal enum SubjectTest
{
    Whole,
    Absent,
    Present,
    Constituent,
    Type,
}

internal sealed record PatternSuccess(SubjectTest Test, IMistType Target, IMistType? Opens, FlowWrite? Binding, object? Path)
{
    public ImmutableArray<IMistType> Candidates { get; init; } = [];
    public LocalVariable? Local => Binding is { Condition: WriteCondition.Match } write ? write.Destination.Root.Binding : null;
}

internal sealed record TupleRead(bool ByElement, bool ClosedWidth, ImmutableArray<IMistType> Alternatives);

internal readonly record struct ArmTransfer(SwitchArm Arm, SwitchExpression? Choice)
{
    public HandoffSource Result => new(Arm.Result);

    public ImmutableArray<object> Tests => Arm.Guard is { } guard ? [Arm.Pattern, guard] : [Arm.Pattern];

    public bool Initial => Choice is not null && ReferenceEquals(Choice.Arms[0], Arm);

    public bool ReadsScrutinee => Arm.Pattern is not CatchAllPattern { Binding: null };

    public SwitchExpression? Continues => !Initial && ReadsScrutinee ? Choice : null;

    public bool MayResume(bool moves)
    {
        return !moves && Arm.Guard is not null;
    }
}