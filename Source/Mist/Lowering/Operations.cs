using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Lowering;

internal abstract class Operation(object? origin, IMistType type)
{
    public object? Origin { get; } = origin;

    public IMistType Type { get; } = type;
}

internal sealed class StorageDefault(object origin, IMistType type) : Operation(origin, type);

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

internal static class Passings
{
    public static ArgumentPassing Of(Parameter parameter, IMistType closed)
    {
        return parameter.Modifier switch
        {
            { Direction: ByRefDirection.In } or { IsRef: true, IsReadonly: true } => ArgumentPassing.ReadonlyReference,
            { IsRef: true } or { Direction: ByRefDirection.Ref } => ArgumentPassing.Reference,
            _ => LendingConvention.ByLocation(parameter) && LendingConvention.Located(closed) ? ArgumentPassing.Reference : ArgumentPassing.Value,
        };
    }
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
    public MethodKey? Target { get; } = constructor is null ? null : new MethodKey(constructor, TypeClasses.Unaliased(type), []);

    public IReadOnlyList<LoweredArgument> Arguments { get; } = arguments;
}

internal enum ConvertKind
{
    Widen,

    Upcast,

    Narrow,

    Present,

    Unwrap,

    Enter,

    Take,

    Spread,

    Retype,

    Number,

    Text,

    ResultValue,

    ResultTag,
}

internal sealed class Convert(object? origin, ConvertKind kind, Operand value, IMistType type) : Operation(origin, type)
{
    public ConvertKind Kind { get; } = kind;

    public Operand Value { get; } = value;
}

internal sealed class Clone(object? origin, Operand value) : Operation(origin, value.Type)
{
    public Operand Value { get; } = value;
}

internal enum TestKind
{
    IsType,

    IsPresent,

    IsAbsent,

    Holds,
}

internal sealed class Test(object? origin, TestKind kind, Operand value, IMistType? tested, IMistType boolean) : Operation(origin, boolean)
{
    public TestKind Kind { get; } = kind;

    public Operand Value { get; } = value;

    public IMistType? Tested { get; } = tested;
}

internal sealed class AllocateArray(object origin, IMistType element, Operand size, IMistType type) : Operation(origin, type)
{
    public IMistType Element { get; } = element;

    public bool OnStack { get; init; }

    public Operand Size { get; } = size;
}

internal sealed class ArrayLength(object origin, Operand array, IMistType type) : Operation(origin, type)
{
    public Operand Array { get; } = array;
}