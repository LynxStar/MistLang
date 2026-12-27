using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Data;

internal abstract class Operation(object? origin, IMistType type)
{
    public object? Origin { get; } = origin;

    public IMistType Type { get; } = type;
}

internal sealed class StorageDefault(object? origin, IMistType type) : Operation(origin, type);

internal sealed class Copy(object? origin, Operand value) : Operation(origin, value.Type)
{
    public Operand Value { get; } = value;
}

internal sealed class Read(object? origin, Place place) : Operation(origin, place.Type)
{
    public Place Place { get; } = place;
}

internal sealed class UnaryOperation(object? origin, UnaryOperatorKind kind, Operand operand, IMistType type) : Operation(origin, type)
{
    public UnaryOperatorKind Kind { get; } = kind;

    public Operand Operand { get; } = operand;
}

internal sealed class BinaryOperation(object? origin, BinaryOperatorKind kind, Operand left, Operand right, IMistType type) : Operation(origin, type)
{
    public BinaryOperatorKind Kind { get; } = kind;

    public bool ValueEquality { get; init; }

    public Operand Left { get; } = left;

    public Operand Right { get; } = right;
}

internal enum ArgumentPassing
{
    Value,

    Reference,

    Output,

    ReadonlyReference,
}

internal sealed class LoweredArgument(Operand value, ArgumentPassing passing, Parameter? parameter, IMistType? slot = null)
{
    public IMistType Slot { get; } = slot ?? parameter?.Type ?? value.Type;

    public Operand Value { get; } = value;

    public ArgumentPassing Passing { get; } = passing;

    public Parameter? Parameter { get; } = parameter;
}

internal sealed class Call(
    object? origin, MethodKey target, Operand? receiver, IReadOnlyList<LoweredArgument> arguments, IMistType type) : Operation(origin, type)
{
    public MethodKey Target { get; } = target;

    public Operand? Receiver { get; } = receiver;

    public IReadOnlyList<LoweredArgument> Arguments { get; } = arguments;
}

internal sealed class GetProperty(object? origin, MethodKey target, Operand? receiver, IMistType type) : Operation(origin, type)
{
    public MethodKey Target { get; } = target;

    public Operand? Receiver { get; } = receiver;
}

internal sealed class Construct(
    object? origin, IMistType type, Constructor? constructor, IReadOnlyList<LoweredArgument> arguments) : Operation(origin, type)
{
    public bool Uninitialized { get; init; }

    public IReadOnlyList<string> DefaultFields { get; init; } = [];

    public MethodKey? Target { get; } = constructor is null ? null : new MethodKey(constructor, TypeClasses.Unaliased(type), []);

    public IReadOnlyList<LoweredArgument> Arguments { get; } = arguments;
}

internal enum ConvertKind
{
    EnumValue,

    EnumBits,

    PackNumber,

    UnpackNumber,

    Widen,

    Upcast,

    Narrow,

    Present,

    Unwrap,

    Enter,

    Take,

    Spread,

    Retype,

    AsSpan,

    Number,

    Text,

    ResultValue,

    ResultTag,

    Success,

    Failure,

    UnitType,

    ClosingSlot,

    TakeClosing,

    TupleLength,

    TupleItem,
}

internal sealed class Convert(object? origin, ConvertKind kind, Operand value, IMistType type) : Operation(origin, type)
{
    public ConvertKind Kind { get; } = kind;

    public IMistType? Entry { get; init; }

    public int? Position { get; init; }

    public (IMistType Owner, TypeParameter Slot)? Closing { get; init; }

    public Operand Value { get; } = value;
}

internal sealed class Clone(object? origin, Operand value) : Operation(origin, value.Type)
{
    public MethodKey? Target { get; init; }

    public Operand Value { get; } = value;
}

internal enum TestKind
{
    Regex,

    IsTuple,

    Closing,

    IsType,

    HasProperty,

    IsPresent,

    IsAbsent,

    Holds,

    Entry,
}

internal sealed class Test(object? origin, TestKind kind, Operand value, IMistType? tested, IMistType boolean) : Operation(origin, boolean)
{
    public TestKind Kind { get; } = kind;

    public IMistType? Entry { get; init; }

    public string? Property { get; init; }

    public Operand Value { get; } = value;

    public IMistType? Tested { get; } = tested;

    public string? Pattern { get; init; }
}

internal sealed class AllocateArray(object origin, IMistType element, Operand size, IMistType type) : Operation(origin, type)
{
    public IMistType Element { get; } = element;

    public bool OnStack { get; init; }

    public Operand Size { get; } = size;
}

internal sealed class RangeOffset(object origin, Operand range, Operand length, bool start, IMistType type) : Operation(origin, type)
{
    public Operand Range { get; } = range;

    public Operand Length { get; } = length;

    public bool Start { get; } = start;
}

internal sealed class ArrayLength(object? origin, Operand array, IMistType type) : Operation(origin, type)
{
    public Operand Array { get; } = array;
}