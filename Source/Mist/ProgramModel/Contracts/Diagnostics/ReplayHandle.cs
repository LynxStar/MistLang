namespace Mist.ProgramModel.Contracts.Diagnostics;

public readonly struct ReplayHandle(object value) : IEquatable<ReplayHandle>
{
    public object Value { get; } = value;

    public bool Equals(ReplayHandle other)
    {
        return Equals(Value, other.Value);
    }

    public override bool Equals(object? obj)
    {
        return obj is ReplayHandle other && Equals(other);
    }

    public override int GetHashCode()
    {
        return Value?.GetHashCode() ?? 0;
    }
}