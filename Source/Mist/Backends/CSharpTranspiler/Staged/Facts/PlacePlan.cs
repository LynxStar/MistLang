using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts;

internal sealed class PlacePlan(FlowPlace place)
{
    public Expression Source => (Expression)place.Site;
    public LocalVariable? Local => place.Root.Binding;
    public bool Payload => place.Hops is [.., { Kind: HopKind.Payload }];
    public bool Static => place.StaticMember;
    public bool Tuple => place.Hops is [.., { Kind: HopKind.Tuple }];
    public bool Address => place.ReceiverByAddress;
    public bool OpensStorage => place.OpensStorage;
    public bool HasStorage => place.HasStorage;
    public bool Returned => place.Access == Acquisition.Returned;
    public bool Conditional => place.Hops is [.., { Conditional: true }];
    public bool Slice => place.Hops is [.., { Kind: HopKind.Slice }] && place.Access == Acquisition.Copy;
    public bool Element => place.Hops is [.., { Kind: HopKind.Element }] && place.Access == Acquisition.Direct;
    public object? Member => place.Member;
    public Expression? Receiver => place.Parts.IsEmpty ? (place.Site as MemberAccessExpression)?.Receiver : place.Parts[0].Source;
    public IEnumerable<Expression> Parts => place.Parts.Select(part => part.Source);

    public bool ReceiverStorage => place.Parts is [{ Use: PartUse.Storage }];
    public bool SupportedMember => SupportedAccess && (Tuple || FlowContent.Stored(place.Member!));
    public bool SupportedAccess => place.Site is
        FieldReferenceExpression { Through: null } or PropertyReferenceExpression { Through: null }
        or MemberAccessExpression { Captures.Count: 0, MovesReceiver: false };

    public PlacePlan Candidate(SwitchArm arm)
    {
        return new(place.Alternatives.First(candidate => ReferenceEquals(candidate.Arm, arm)).Place);
    }

    public bool CanChoose => place.HasStorage && place.Alternatives.Length >= 2;
}

internal sealed partial class BodyContent
{
    public PlacePlan Location(Expression expression)
    {
        return new(content.PlaceOf(expression));
    }
}