using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Lowering;

/// <summary>
/// One step that produces a value from operands that are already evaluated. An operation never contains another
/// operation, so the order things run in is the order of the statements that hold them.
/// </summary>
internal abstract class Operation(object? origin, IMistType type)
{
    /// <summary>
    /// The bound node this came from.
    /// </summary>
    public object? Origin { get; } = origin;

    public IMistType Type { get; } = type;
}

internal sealed class StorageDefault(object origin, IMistType type) : Operation(origin, type);

/// <summary>
/// The operand's value, unchanged.
/// </summary>
internal sealed class Copy(object? origin, Operand value) : Operation(origin, value.Type)
{
    public Operand Value { get; } = value;
}

/// <summary>
/// The value a place holds now.
/// </summary>
internal sealed class Read(object? origin, Place place) : Operation(origin, place.Type)
{
    public Place Place { get; } = place;
}

/// <summary>
/// A built-in operator with one operand. A declared operator is a <see cref="Call"/>.
/// </summary>
internal sealed class UnaryOperation(object? origin, UnaryOperatorKind kind, Operand operand, IMistType type) : Operation(origin, type)
{
    public UnaryOperatorKind Kind { get; } = kind;

    public Operand Operand { get; } = operand;
}

/// <summary>
/// A built-in operator with two operands, both evaluated. The short-circuit operators never reach here: they are
/// branches.
/// </summary>
internal sealed class BinaryOperation(object? origin, BinaryOperatorKind kind, Operand left, Operand right, IMistType type) : Operation(origin, type)
{
    public BinaryOperatorKind Kind { get; } = kind;

    public Operand Left { get; } = left;

    public Operand Right { get; } = right;
}

internal enum ArgumentPassing
{
    /// <summary>
    /// The callee gets its own copy of the value.
    /// </summary>
    Value,

    /// <summary>
    /// The callee gets the caller's place and may read and write it.
    /// </summary>
    Reference,

    /// <summary>
    /// The callee gets the caller's place and must write it before it reads it.
    /// </summary>
    Output,

    /// <summary>
    /// The callee gets the caller's place and may only read it.
    /// </summary>
    ReadonlyReference,
}

internal sealed class LoweredArgument(Operand value, ArgumentPassing passing, Parameter? parameter, IMistType? slot = null)
{
    public IMistType Slot { get; } = slot ?? parameter?.Type ?? value.Type;

    public Operand Value { get; } = value;

    public ArgumentPassing Passing { get; } = passing;

    public Parameter? Parameter { get; } = parameter;
}

/// <summary>
/// A call to the member the binder resolved. Nothing is looked up by name again. A <see cref="Receiver"/> that is a
/// <see cref="Place"/> means the member runs on that storage; one that is a value means it runs on the object the value
/// refers to, or for a value type on a copy nobody else sees.
/// </summary>
internal sealed class Call(
    object? origin, Method method, Operand? receiver, IReadOnlyList<LoweredArgument> arguments, IMistType type) : Operation(origin, type)
{
    public Method Method { get; } = method;

    public Operand? Receiver { get; } = receiver;

    public IReadOnlyList<LoweredArgument> Arguments { get; } = arguments;

    /// <summary>
    /// The closed type a call with no receiver is made on, and the closed type arguments of a generic method. With
    /// the receiver's type these say which declaration is called without anything outside the node.
    /// </summary>
    public IMistType? Holder { get; init; }

    public IReadOnlyList<IMistType> TypeArguments { get; init; } = [];
}

/// <summary>
/// Runs a property's getter. A property that is plain storage never reaches here: it is a <see cref="MemberPlace"/>.
/// <see cref="Receiver"/> follows the same rule as a call's.
/// </summary>
internal sealed class GetProperty(object? origin, Property property, Operand? receiver, IMistType type) : Operation(origin, type)
{
    public Property Property { get; } = property;

    public Operand? Receiver { get; } = receiver;

    public IMistType? Holder { get; init; }
}

/// <summary>
/// A new object or value of <see cref="Operation.Type"/> made by running <see cref="Constructor"/>, or by the type's
/// own parameterless construction when the type declares none.
/// </summary>
internal sealed class Construct(
    object? origin, IMistType type, Constructor? constructor, IReadOnlyList<LoweredArgument> arguments) : Operation(origin, type)
{
    public Constructor? Constructor { get; } = constructor;

    public IReadOnlyList<LoweredArgument> Arguments { get; } = arguments;
}

internal enum ConvertKind
{
    /// <summary>
    /// A number to a wider number type, losing nothing.
    /// </summary>
    Widen,

    /// <summary>
    /// A reference seen as one of its ancestors or as an abstract it conforms to.
    /// </summary>
    Upcast,

    /// <summary>
    /// A value seen as its tested type after a test proved it.
    /// </summary>
    Narrow,

    /// <summary>
    /// A value becoming the present case of an optional.
    /// </summary>
    Present,

    /// <summary>
    /// The present case of an optional, after a test proved it present.
    /// </summary>
    Unwrap,

    Enter,

    Take,

    Spread,

    /// <summary>
    /// The same value under another name for its type: an alias, or a refinement the analysis proved.
    /// </summary>
    Retype,

    /// <summary>
    /// A number to another number type by a cast the program wrote, which may lose range or precision.
    /// </summary>
    Number,

    /// <summary>
    /// The text an interpolation or a text join shows for the value.
    /// </summary>
    Text,
}

internal sealed class Convert(object? origin, ConvertKind kind, Operand value, IMistType type) : Operation(origin, type)
{
    public ConvertKind Kind { get; } = kind;

    public Operand Value { get; } = value;
}

/// <summary>
/// An independent copy of an owned value.
/// </summary>
internal sealed class Clone(object? origin, Operand value) : Operation(origin, value.Type)
{
    public Operand Value { get; } = value;
}

internal enum TestKind
{
    /// <summary>
    /// The value is an instance of <see cref="Test.Tested"/>.
    /// </summary>
    IsType,

    /// <summary>
    /// The optional holds a value.
    /// </summary>
    IsPresent,

    /// <summary>
    /// The optional holds none.
    /// </summary>
    IsAbsent,

    /// <summary>
    /// The union holds an instance of <see cref="Test.Tested"/>, one of its constituents. The question is put to the
    /// value held and not to how it entered: a value that entered as an ancestor still answers for what it is.
    /// </summary>
    Holds,
}

/// <summary>
/// A question about what a value is, answering a boolean and changing nothing.
/// </summary>
internal sealed class Test(object? origin, TestKind kind, Operand value, IMistType? tested, IMistType boolean) : Operation(origin, boolean)
{
    public TestKind Kind { get; } = kind;

    public Operand Value { get; } = value;

    public IMistType? Tested { get; } = tested;
}