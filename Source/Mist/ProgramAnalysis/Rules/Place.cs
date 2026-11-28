using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Field state requires a tracked holder; shared field reads belong to <see cref="TierAnalyzer"/>.
/// Unchangeable field values leave no ownership state behind when read (owned-fields Requirement 16).
/// </summary>
internal sealed class Place : IEquatable<Place>
{
    private static readonly ImmutableHashSet<LocalVariable> Direct = ImmutableHashSet.Create<LocalVariable>(ReferenceEqualityComparer.Instance);

    private Place(LocalVariable root, ImmutableArray<Field> path, IMistType? type = null, ImmutableHashSet<LocalVariable>? via = null)
    {
        Root = root;
        Path = path;
        Type = type ?? (path.IsEmpty ? root.Type : path[^1].Type);
        Via = via ?? Direct;
    }

    public LocalVariable Root { get; }

    public ImmutableHashSet<LocalVariable> Via { get; }

    public ImmutableArray<Field> Path { get; }

    public IMistType Type { get; }

    public bool IsRoot => Path.IsEmpty;

    public string Display => IsRoot ? Root.Name : $"{Root.Name}.{string.Join(".", Path.Select(member => member.Name))}";

    public static Place Of(LocalVariable local)
    {
        return new Place(local, []);
    }

    public static Place? Of(Expression expression)
    {
        return OwnershipAnalyzer.Resolved(expression) switch
        {
            ResultIdentityExpression identity => Of(identity.Operand),
            LocalReferenceExpression { Local: var local } => Of(local),
            MemberAccessExpression { Receiver: var receiver, Member: FieldResult { Field: var field }, Type: var type }
                when Holds(field, receiver.Type) && Of(receiver) is { } holder && (Tracked(holder) || LocalOwnership.IsCandidate(holder.Root)) => holder.Child(field, type),
            _ => null,
        };
    }

    /// <summary>
    /// The place an expression names in a body whose <c>this</c>, or extension receiver, is <paramref name="self"/>
    /// (<see cref="Flow.ThisPlaces"/>): <c>this</c>, a bare field and <c>this.f</c> are rooted at it, a field is a child of
    /// any root that holds state (a lease's included, by declared shape, since this overload cannot read inference), and a
    /// non-parameter <c>ref</c> local is the place its <paramref name="referent"/> names. The self-less overload stays the
    /// narrower reading that <see cref="LocalOwnership"/> anchors its inference on.
    /// </summary>
    public static Place? Of(Expression expression, LocalVariable? self, Func<LocalVariable, Expression?>? referent = null)
    {
        return OwnershipAnalyzer.Resolved(expression) switch
        {
            ResultIdentityExpression identity => Of(identity.Operand, self, referent),
            ThisExpression when self is not null => Of(self),
            LocalReferenceExpression { Local: { IsRef: true, Parameter: null } alias } when referent?.Invoke(alias) is { } aliased => Of(aliased, self, referent)?.Through(alias),
            LocalReferenceExpression { Local: var local } => Of(local),
            FieldReferenceExpression { Field: { Modifiers.IsStatic: false } field, Type: var type } when self is not null && Holds(field, field.DeclaringType)
                => Of(self).Child(field, type),
            MemberAccessExpression { Receiver: var receiver, Member: FieldResult { Field: var field }, Type: var type }
                when Holds(field, receiver.Type) && Holder(receiver, self, referent) is { } holder && Rooted(holder.Root, self) => holder.Child(field, type),
            _ => null,
        };
    }

    public static Place? Nearest(Expression expression, LocalVariable? self, Func<LocalVariable, Expression?>? referent = null)
    {
        return Of(expression, self, referent) ?? (expression is MemberAccessExpression access ? Nearest(access.Receiver, self, referent) : null);
    }

    /// <summary>
    /// A field's holder. A local that is not <c>ref</c> but for which <paramref name="referent"/> names a root is a copy of
    /// that root's reference (<see cref="LocalOwnership.AliasOf"/>), so the fields it reaches are the root's fields, while the
    /// copy itself stays its own place, the one its loan is taken by. A place reached through a copy or a <c>ref</c> local keeps
    /// it in <see cref="Via"/>, so an act through an alias does not meet the alias's own loan.
    /// </summary>
    private static Place? Holder(Expression receiver, LocalVariable? self, Func<LocalVariable, Expression?>? referent)
    {
        return OwnershipAnalyzer.Resolved(receiver) is LocalReferenceExpression { Local: { IsRef: false } copy } && referent?.Invoke(copy) is { } aliased
            ? Of(aliased, self, referent)?.Through(copy)
            : Of(receiver, self, referent);
    }

    private Place Through(LocalVariable alias)
    {
        return new Place(Root, Path, Type, Via.Add(alias));
    }

    private static bool Rooted(LocalVariable root, LocalVariable? self)
    {
        return ReferenceEquals(root, self) || OwnershipAnalyzer.Tracked(root) || LocalOwnership.IsCandidate(root)
            || DeclarationTiers.Honoured(root, OwnedSlots.Clones) is OwnershipKind.Borrowed or OwnershipKind.Frozen
            || root.IsRef || root.Parameter is { Modifier.IsRef: true };
    }

    public static bool Tracked(Place place)
    {
        return OwnershipAnalyzer.Tracked(place.Root);
    }

    public static bool Holds(Field field, IMistType? holder)
    {
        return OwnedSlots.IsOwned(field, holder) && OwnedSlots.IsOwnedValue(field.Type);
    }

    public static bool HoldsPath(IMistType? root, IEnumerable<Field> path)
    {
        var holder = root;

        foreach(var field in path)
        {
            if(!Holds(field, holder))
            {
                return false;
            }

            holder = field.Type;
        }

        return true;
    }

    public Place Child(Field field)
    {
        return Child(field, field.Type);
    }

    private Place Child(Field field, IMistType type)
    {
        return new Place(Root, Path.Add(field), type, Via);
    }

    public bool IsAncestorOf(Place other)
    {
        return ReferenceEquals(Root, other.Root)
            && other.Path.Length > Path.Length
            && Path.SequenceEqual(other.Path.RemoveRange(Path.Length, other.Path.Length - Path.Length));
    }

    public IEnumerable<Place> AncestorsAndSelf()
    {
        for(var length = Path.Length; length >= 0; length--)
        {
            yield return length == Path.Length ? this : new Place(Root, Path.RemoveRange(length, Path.Length - length), via: Via);
        }
    }

    public string RelativeTo(Place ancestor)
    {
        return string.Join(".", Path.Skip(ancestor.Path.Length).Select(field => field.Name));
    }

    public bool Equals(Place? other)
    {
        return other is not null && ReferenceEquals(Root, other.Root) && Path.SequenceEqual(other.Path);
    }

    public override bool Equals(object? obj)
    {
        return Equals(obj as Place);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(RuntimeHelpers.GetHashCode(Root));

        foreach(var field in Path)
        {
            hash.Add(RuntimeHelpers.GetHashCode(field));
        }

        return hash.ToHashCode();
    }
}