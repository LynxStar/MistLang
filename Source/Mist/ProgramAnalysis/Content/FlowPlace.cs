using System.Collections.Immutable;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Content;

internal enum RootKind
{
    Local,
    Parameter,
    Self,
    Static,
    TypeArgument,
    Evaluated,
    Capture,
    Fresh,
    Returned,
    Context,
    Recovery,
}

internal enum Acquisition
{
    Direct,
    Backing,
    Accessor,
    Returned,
    Copy,
    Selection,
    Recovery,
}

internal enum HopKind
{
    Dereference,
    Object,
    Field,
    Backing,
    Tuple,
    Pack,
    Element,
    Slice,
    Payload,
    Accessor,
    Conversion,
    Result,
    Spread,
}

internal enum PartUse
{
    Value,
    Storage,
    Index,
    Subject,
}

internal sealed record PlaceRoot(RootKind Kind, object Identity, IMistType Type, LocalVariable? Binding = null);

internal sealed record PlacePart(Expression Source, PartUse Use);

internal sealed record PlaceHop(HopKind Kind, object Site, IMistType Type, object? Member = null, int? Position = null)
{
    public ImmutableArray<PlacePart> Parts { get; init; } = [];
    public bool Conditional { get; init; }
    public bool FromEnd { get; init; }
    public Int128? ConstantIndex { get; init; }
}

internal sealed record PlaceAlternative(FlowPlace Place, SwitchArm? Arm = null, bool? Present = null);

internal sealed record FlowPlace(object Site, PlaceRoot Root, IMistType Type, Acquisition Access)
{
    public ImmutableArray<PlaceHop> Hops { get; init; } = [];
    public ImmutableArray<PlaceAlternative> Alternatives { get; init; } = [];
    public ImmutableArray<PlacePart> Parts { get; init; } = [];
    public object? Member { get; init; }
    public bool IsReadonlyReference { get; init; }
    public required bool ReceiverByAddress { get; init; }
    public required bool PayloadByAddress { get; init; }
    public required bool RootFixed { get; init; }
    public bool FixedValue => Access == Acquisition.Copy || (Hops.IsEmpty && RootFixed);
    public bool OpensStorage => PayloadByAddress && HasStorage;
    public bool StaticMember => Root.Kind == RootKind.Static && Parts.IsEmpty && Member is not null;
    public bool HasStorage => Access is Acquisition.Direct or Acquisition.Backing or Acquisition.Returned
        || (Access == Acquisition.Selection && Alternatives.Length > 0 && Alternatives.All(candidate => candidate.Place.HasStorage));
    public object? ReceiverSlot => Root.Kind == RootKind.Self && Hops is
        [{ Kind: HopKind.Field or HopKind.Backing or HopKind.Accessor }]
        or [{ Kind: HopKind.Object }, { Kind: HopKind.Field or HopKind.Backing or HopKind.Accessor }] ? Member : null;

    public Expression Source => (Expression)Site;
    public bool Payload => Hops is [.., { Kind: HopKind.Payload }];
    public bool Tuple => Hops is [.., { Kind: HopKind.Tuple }];
    public bool Conditional => Hops is [.., { Conditional: true }];
    public bool Slice => Hops is [.., { Kind: HopKind.Slice }] && Access == Acquisition.Copy;
    public bool Element => Hops is [.., { Kind: HopKind.Element }] && Access == Acquisition.Direct;
    public Expression? Receiver => Parts.IsEmpty ? (Site as MemberAccessExpression)?.Receiver : Parts[0].Source;
    public bool ReceiverStorage => Parts is [{ Use: PartUse.Storage }, ..];

    public FlowPlace Candidate(SwitchArm arm)
    {
        return Alternatives.First(candidate => ReferenceEquals(candidate.Arm, arm)).Place;
    }
}