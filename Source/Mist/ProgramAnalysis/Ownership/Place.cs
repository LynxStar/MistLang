using System.Collections.Immutable;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// A variable, <c>this</c> or a temporary, and the fields followed from it. A copyable field is a place too:
/// a write to it is a use of that field, so a lease of a sibling does not refuse it (ownership-v3
/// Requirement 21.10).
/// </summary>
internal readonly struct Place(object root, ImmutableArray<object> path = default) : IEquatable<Place>
{
    public object Root { get; } = root;

    public ImmutableArray<object> Path { get; } = path.IsDefault ? [] : path;

    internal static readonly object ArrayElements = new();

    public bool IsField => Path.Length > 0;

    public Place Field(object field)
    {
        return new Place(Root, Path.Add(field));
    }

    public bool IsAncestorOf(Place other)
    {
        return Root.Equals(other.Root) && Path.Length < other.Path.Length && Path.SequenceEqual(other.Path.Take(Path.Length));
    }

    public bool Equals(Place other)
    {
        return Root.Equals(other.Root) && Path.SequenceEqual(other.Path);
    }

    public override bool Equals(object? obj)
    {
        return obj is Place other && Equals(other);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Root);

        foreach(var field in Path)
        {
            hash.Add(field);
        }

        return hash.ToHashCode();
    }

    public static bool operator ==(Place left, Place right)
    {
        return left.Equals(right);
    }

    public static bool operator !=(Place left, Place right)
    {
        return !left.Equals(right);
    }
}