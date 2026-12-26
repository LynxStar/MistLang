using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;

namespace Mist.Lowering;

/// <summary>
/// What an operation is given: something already evaluated. It is a constant, the value of a local, or a
/// <see cref="Place"/>. Nothing here runs code.
/// </summary>
internal abstract class Operand(object? origin, IMistType type)
{
    /// <summary>
    /// The bound node this came from.
    /// </summary>
    public object? Origin { get; } = origin;

    public IMistType Type { get; } = type;
}

internal enum ConstantKind
{
    /// <summary>
    /// <see cref="Constant.Value"/> is the value itself.
    /// </summary>
    Value,

    /// <summary>
    /// <see cref="Constant.Value"/> is text in the spelling the source gave it, escapes included. The bound tree keeps the
    /// literal parts of an interpolation this way.
    /// </summary>
    SourceText,

    /// <summary>
    /// The one value of the unit type.
    /// </summary>
    Unit,

    /// <summary>
    /// The absent case of an optional.
    /// </summary>
    Absent,
}

internal sealed class Constant(object? origin, object? value, IMistType type, ConstantKind kind = ConstantKind.Value) : Operand(origin, type)
{
    public object? Value { get; } = value;

    public ConstantKind Kind { get; } = kind;
}

/// <summary>
/// The value a local holds when the operation runs. The lowering copies it to a temporary first wherever something
/// evaluated later in the same operation may write the local.
/// </summary>
internal sealed class LocalValue(object? origin, LoweredLocal local) : Operand(origin, local.Type)
{
    public LoweredLocal Local { get; } = local;
}

/// <summary>
/// A storage location. A place is not a value: an operation that wants the value reads it with <see cref="Read"/>, a
/// <see cref="Store"/> writes it, and a call names it as its receiver or passes it by reference.
/// </summary>
internal abstract class Place(object? origin, IMistType type) : Operand(origin, type)
{
    /// <summary>
    /// The local this place is inside, when it is a local or a path of value-type fields from one. Null when the path
    /// goes through a reference, since the storage then belongs to an object.
    /// </summary>
    public abstract LoweredLocal? Root { get; }
}

internal sealed class LocalPlace(object? origin, LoweredLocal local) : Place(origin, local.Type)
{
    public LoweredLocal Local { get; } = local;

    public override LoweredLocal? Root => Local;
}

/// <summary>
/// An instance field or automatic property. <see cref="Holder"/> is a place when the holder is a value type, so the
/// member is part of that storage, and otherwise a value that refers to the object.
/// </summary>
internal sealed class MemberPlace(object? origin, Operand holder, object member, IMistType type) : Place(origin, type)
{
    public bool Storage { get; init; }

    public Operand Holder { get; } = holder;

    /// <summary>
    /// The resolved <see cref="Field"/> or <see cref="Property"/>.
    /// </summary>
    public object Member { get; } = member;

    public Field? Field => Member as Field;

    public Property? Property => Member as Property;

    public override LoweredLocal? Root => Holder is Place place ? place.Root : null;
}

internal sealed class StaticPlace(object? origin, object member, IMistType type, IMistType? holder = null) : Place(origin, type)
{
    public object Member { get; } = member;

    public IMistType? Holder { get; } = holder;

    public Field? Field => Member as Field;

    public Property? Property => Member as Property;

    public override LoweredLocal? Root => null;
}

/// <summary>
/// An element of an array, with the index already evaluated.
/// </summary>
internal sealed class ElementPlace(object? origin, Operand holder, Operand index, IMistType type) : Place(origin, type)
{
    public Operand Holder { get; } = holder;

    public Operand Index { get; } = index;

    public override LoweredLocal? Root => null;
}