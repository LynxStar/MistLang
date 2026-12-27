using System.Collections.Immutable;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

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
    public bool FixedValue => Access == Acquisition.Copy || (Hops.IsEmpty && FixedRoot(Root.Kind, ReceiverByAddress));
    public bool ReceiverByAddress => OwnedTypes.IsValueHolder(Type);
    public bool OpensStorage => OptionalUnion.InnerType(Type) is { } payload && OwnedTypes.IsValueHolder(payload) && HasStorage;
    public bool StaticMember => Root.Kind == RootKind.Static && Parts.IsEmpty && Member is not null;
    public bool HasStorage => Access is Acquisition.Direct or Acquisition.Backing or Acquisition.Returned
        || (Access == Acquisition.Selection && Alternatives.Length > 0 && Alternatives.All(candidate => candidate.Place.HasStorage));
    public object? ReceiverSlot => Root.Kind == RootKind.Self && Hops is
        [{ Kind: HopKind.Field or HopKind.Backing or HopKind.Accessor }]
        or [{ Kind: HopKind.Object }, { Kind: HopKind.Field or HopKind.Backing or HopKind.Accessor }] ? Member : null;

    public static bool FixedRoot(RootKind kind, bool byAddress = false)
    {
        return kind == RootKind.TypeArgument || (kind == RootKind.Self && !byAddress);
    }

    public FlowPlace Project(PlaceHop hop, Acquisition access)
    {
        return new FlowPlace(hop.Site, Root, hop.Type, access)
        {
            Hops = Hops.Add(hop),
            Parts = hop.Parts,
            Member = hop.Member,
        };
    }

    public FlowPlace Dereference(bool readOnly)
    {
        return this with
        {
            Hops = Hops.Add(new PlaceHop(HopKind.Dereference, Site, Type, Member)),
            IsReadonlyReference = readOnly,
        };
    }
}

internal sealed partial class FlowContent
{
    private readonly Dictionary<Expression, FlowPlace> places = new(ReferenceEqualityComparer.Instance);

    public FlowPlace PlaceOf(Expression expression)
    {
        if(!places.TryGetValue(expression, out var place))
        {
            place = DescribePlace(expression, Close(expression.Type));
            places.Add(expression, place);
        }

        return place;
    }

    private FlowPlace DescribePlace(Expression site, IMistType type)
    {
        switch(site)
        {
            case ErrorExpression or UnboundContextualExpression or UnboundLambdaExpression or UnresolvedExpression or MemberAccessExpression { IsFailed: true }:
                return new(site, new(RootKind.Recovery, site, type), type, Acquisition.Recovery);

            case LocalReferenceExpression local:
                var variable = local.Local;
                var storage = LocalSlot(local, variable);
                if(variable.IsRef || (variable.Parameter is { } parameter && BoundInput.Declared(parameter) != InputMode.Value))
                {
                    storage = storage.Dereference(variable.IsReadonly || (variable.Parameter is { } declared && BoundInput.Declared(declared) == InputMode.Readonly));
                }

                return local.IsNarrowed ? storage.Project(new(HopKind.Payload, site, type) { Conditional = true }, Acquisition.Direct)
                    with
                { IsReadonlyReference = storage.IsReadonlyReference } : storage;

            case TypeReferenceExpression { ReferencedType: TypeParameter { IsDependent: true } parameterType }:
                return new(site, new(RootKind.TypeArgument, parameterType, type), type, Acquisition.Copy);

            case ThisExpression:
                return new(site, new(RootKind.Self, site, type), type, Acquisition.Direct);

            case BackingFieldReferenceExpression backing:
                return MemberPlace(site, type, backing.Property, null, backing.Property.DeclaringType, backing: true);

            case FieldReferenceExpression field:
                return MemberPlace(site, type, field.Field, field.Through?.Receiver, field.ImplicitReceiver ?? field.Field.DeclaringType);

            case PropertyReferenceExpression property:
                return MemberPlace(site, type, property.Property, property.Through?.Receiver, property.ImplicitReceiver ?? property.Property.DeclaringType);

            case ExtensionPropertyAccessExpression extension:
                return MemberPlace(site, type, extension.Property, extension.Receiver, null);

            case MemberAccessExpression { Member: FieldResult found } access:
                return MemberPlace(site, type, found.Field, access.Receiver, found.DeclaringType);

            case MemberAccessExpression { Member: PropertyResult found } access:
                return MemberPlace(site, type, found.Property, access.Receiver, found.DeclaringType);

            case IndexExpression index:
                return IndexPlace(index, type);

            case InvocationExpression { Signature: { Modifiers.IsRef: true } signature } call:
                return new FlowPlace(site, new(RootKind.Returned, site, type), type, Acquisition.Returned)
                {
                    Member = signature,
                    Parts = [new(call, PartUse.Storage)],
                }.Dereference(signature.Modifiers.ReturnsReadonlyRef);

            case SwitchExpression selection:
                return new(site, new(RootKind.Evaluated, site, type), type, Acquisition.Selection)
                {
                    Parts = [new(selection.Scrutinee, PartUse.Subject)],
                    Alternatives = [.. selection.Arms.Select(arm => new PlaceAlternative(PlaceOf(arm.Result), arm))],
                };

            case CoalesceExpression coalesce:
                var present = PlaceOf(coalesce.Left);
                return new(site, new(RootKind.Evaluated, site, type), type, Acquisition.Selection)
                {
                    Parts = [new(coalesce.Left, PartUse.Subject)],
                    Alternatives =
                    [
                        new(present.Project(new(HopKind.Payload, coalesce.Left, type) { Conditional = true }, present.Access), Present: true),
                        new(PlaceOf(coalesce.Right), Present: false),
                    ],
                };

            case ImplicitConversionExpression conversion:
                var source = PlaceOf(conversion.Operand);
                var identity = conversion is { Operator: null, AmbiguousOperators.Count: 0 } && Assignability.Identical(source.Type, type);
                return source.Project(new(HopKind.Conversion, conversion, type, conversion.Operator)
                {
                    Parts = [new(conversion.Operand, identity ? PartUse.Storage : PartUse.Value)],
                }, identity ? source.Access : Acquisition.Copy);

            case AsExpression view:
                return View(site, type, view.Operand, HopKind.Conversion);
            case CastExpression cast:
                return View(site, type, cast.Operand, HopKind.Conversion);
            case ResultIdentityExpression result:
                return View(site, type, result.Operand, HopKind.Result);
            case ResultPropagationExpression propagation:
                return View(site, type, propagation.Operand, HopKind.Result);
            case ResultConstructionExpression construction:
                return View(site, type, construction.Payload, HopKind.Result);
            case ElementReadExpression { OwnershipSource: { } origin }:
                return View(site, type, origin, HopKind.Element);
            case SpreadExpression spread:
                return View(site, type, spread.Operand, HopKind.Spread);
            case SpreadSourceExpression capture:
                return View(site, type, capture.Operand, HopKind.Spread);
            case SpreadSourceReadExpression read:
                return new(site, new(RootKind.Capture, read.Source, type), type, Acquisition.Copy);
            case ArrayLiteralExpression or ArrayCreationExpression or StackallocExpression or NewExpression or CloneExpression:
                return new(site, new(RootKind.Fresh, site, type), type, Acquisition.Copy);
            default:
                return new(site, new(RootKind.Evaluated, site, type), type, Acquisition.Copy);
        }
    }

    private FlowPlace View(Expression site, IMistType type, Expression source, HopKind kind)
    {
        return PlaceOf(source).Project(new(kind, site, type) { Parts = [new(source, PartUse.Value)] }, Acquisition.Copy);
    }

    private FlowPlace LocalSlot(object site, LocalVariable variable)
    {
        var type = Close(variable.Type);
        var kind = variable switch
        {
            SlotCapture => RootKind.Capture,
            { Parameter: not null } => RootKind.Parameter,
            { IsContextBound: true } => RootKind.Context,
            _ => RootKind.Local,
        };
        return new(site, new(kind, (object?)variable.Parameter ?? variable, type, variable), type, Acquisition.Direct);
    }

    private FlowPlace MemberPlace(Expression site, IMistType type, object member, Expression? receiver, IMistType? owner, bool backing = false)
    {
        var modifiers = member is Field field ? field.Modifiers : ((Property)member).Modifiers;
        var isStatic = modifiers.IsStatic && site is not ExtensionPropertyAccessExpression;
        var conditional = site is MemberAccessExpression { IsConditional: true };
        FlowPlace holder;
        ImmutableArray<PlacePart> parts = [];
        if(isStatic || receiver is null)
        {
            var declared = receiver switch
            {
                TypeReferenceExpression reference => reference.ReferencedType,
                MemberAccessExpression { Member: TypeResult nested } => nested.Type,
                _ => owner ?? type,
            };
            var rootType = declared is MemberType named && closing.EnclosingInstantiation(named, interner) is { } closed
                ? closed : Close(declared);
            var kind = isStatic ? RootKind.Static : RootKind.Self;
            holder = new(site, new(kind, isStatic ? member : rootType, rootType), rootType, Acquisition.Direct);
        }
        else
        {
            holder = PlaceOf(receiver);
            if(conditional && OptionalUnion.InnerType(holder.Type) is { } payload)
            {
                holder = holder.Project(new(HopKind.Payload, receiver, payload) { Conditional = true }, holder.Access);
            }

            var byAddress = holder.ReceiverByAddress;
            parts = [new(receiver, byAddress ? PartUse.Storage : PartUse.Value)];
            if(!byAddress)
            {
                holder = holder.Project(new(HopKind.Object, receiver, holder.Type) { Conditional = conditional }, Acquisition.Direct);
            }
        }

        var hop = new PlaceHop(HopKind.Field, site, type, member) { Parts = parts, Conditional = conditional };
        if(member is Field selected)
        {
            var named = holder.Type as NamedTupleType;
            var tuple = named?.Underlying ?? holder.Type as TupleType;
            if(tuple?.DeclaredIndex(selected, named?.ElementNames) is { } position)
            {
                hop = hop with { Kind = HopKind.Tuple, Position = position, Member = tuple.PositionalFields[position] };
            }
            else if(selected is { StorageSource: { } aggregate, StorageElementIndex: { } component })
            {
                holder = holder.Project(hop with { Member = aggregate, Type = Close(aggregate.Type) }, Acquisition.Direct);
                hop = hop with { Kind = HopKind.Pack, Position = component, Parts = [] };
            }

            var location = holder.Project(hop, Acquisition.Direct);
            return modifiers.IsRef ? location.Dereference(modifiers.ReturnsReadonlyRef) : location;
        }

        if(member is Property { StorageSource: { } source, StorageElementIndex: { } index })
        {
            holder = holder.Project(hop with { Kind = HopKind.Backing, Member = source, Type = Close(source.Type) }, Acquisition.Backing);
            return holder.Project(hop with { Kind = HopKind.Pack, Position = index, Parts = [] }, Acquisition.Backing);
        }

        if(member is Property { ProjectedParameter: { } slot })
        {
            return holder.Project(hop with { Kind = HopKind.Pack, Member = slot }, Acquisition.Copy);
        }

        if(backing || (Stored(member) && !modifiers.IsRef))
        {
            return holder.Project(hop with { Kind = HopKind.Backing }, Acquisition.Backing);
        }

        var endpoint = holder.Project(hop with { Kind = HopKind.Accessor }, modifiers.IsRef ? Acquisition.Returned : Acquisition.Accessor);
        return modifiers.IsRef ? endpoint.Dereference(modifiers.ReturnsReadonlyRef) : endpoint;
    }

    private FlowPlace IndexPlace(IndexExpression index, IMistType type)
    {
        var holder = PlaceOf(index.Receiver);
        var accessor = index.Indexer ?? index.FromEnd?.Indexer ?? index.Slice?.Indexer;
        var slice = index.Slice is not null || Indexability.IsRange(index.Index.Type);
        var offset = index.Index is UnaryExpression { OperatorKind: UnaryOperatorKind.FromEnd } end ? end.Operand : index.Index;
        var kind = slice ? HopKind.Slice : accessor is null ? HopKind.Element : HopKind.Accessor;
        var hop = new PlaceHop(kind, index, type, (object?)index.Slice?.Method ?? accessor)
        {
            Parts = [new(index.Receiver, accessor is not null && OwnedTypes.IsValueHolder(holder.Type) ? PartUse.Storage : PartUse.Value), new(index.Index, PartUse.Index)],
            FromEnd = index.FromEnd is not null || offset != index.Index,
            ConstantIndex = IntegralConstant.Fold(offset),
        };
        if(accessor is { Modifiers.IsRef: true })
        {
            return holder.Project(hop, Acquisition.Returned).Dereference(accessor.Modifiers.ReturnsReadonlyRef);
        }

        var acquisition = accessor is not null ? Acquisition.Accessor : !slice && StorageLocations.HoldsElements(holder.Type) ? Acquisition.Direct : Acquisition.Copy;
        return holder.Project(hop, acquisition);
    }
}