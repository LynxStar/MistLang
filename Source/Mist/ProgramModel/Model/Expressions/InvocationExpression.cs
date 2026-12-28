using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Expressions;

internal sealed class InvocationExpression(
    SyntaxNode node,
    Expression receiver,
    IReadOnlyList<Expression> arguments,
    IMistType type,
    Method? method,
    IReadOnlyList<IMistType>? parameterTypes,
    CallForm? form = null) : Expression(node)
{
    public override SequenceOperation? Sequence { get; } = SequenceOperation.Call(method, receiver, arguments, type);

    public CallForm? Form { get; } = form;

    /// <summary>
    /// The expression being invoked (a method reference, member access, or delegate value).
    /// </summary>
    public Expression Receiver { get; } = receiver;

    public IReadOnlyList<Expression> Arguments { get; } = arguments;

    public IReadOnlyList<EmptySpread> EmptySpreads { get; init; } = [];

    /// <summary>
    /// Which overload the arguments selected. Null when the callee was not a method group at all --
    /// invoking a delegate or func value resolves no member. Recorded so that analysis and emission read
    /// the binder's selection instead of resolving the call again.
    /// </summary>
    public Method? Method { get; } = method;

    public IMistType? DefaultClosing { get; init; }

    public IReadOnlyList<ConstructedType> ReceiverPath { get; init; } = [];

    // A value call keeps Method null; its projected Invoke supplies only parameter and result metadata.
    public Method? InvokeMethod { get; init; }

    public Method? Signature => Method ?? InvokeMethod;

    public IReadOnlyList<Parameter>? Parameters => Signature?.ParametersList;

    public ClrCatchAdapter? CatchAdapter { get; init; }

    /// <summary>
    /// The type each argument position was bound against, read through the call's own substitution:
    /// the selected overload's parameters with its type arguments applied, or a function value's
    /// parameter types. Null when the callee named nothing to read them off. Recorded for the reason
    /// <see cref="Method"/> is, and because the substitution that produced them is not.
    /// </summary>
    public IReadOnlyList<IMistType>? ParameterTypes { get; } = parameterTypes;

    /// <summary>
    /// The type each <c>with</c> clause of <see cref="Method"/> reads AT THIS CALL, through the call's own
    /// substitution and for the reason <see cref="ParameterTypes"/> is recorded: a clause over the
    /// callee's type parameter reads the call's type argument, which the declaration alone cannot say.
    /// </summary>
    public IReadOnlyList<IMistType> ContextTypes { get; init; } = ContextBinding.TypesOf(method);

    /// <summary>
    /// Whether the binder supplied this call rather than the author writing it: the Drop a sync
    /// context inserts on a task-returning call, which an explicit <c>await</c> or <c>async</c> undoes.
    /// </summary>
    public bool IsImplicit { get; init; }

    /// <summary>
    /// The values the call's stated dependent arguments were closed with, and the slot reads an inferred
    /// dependent parameter took from an argument whose type left the slot unknown, declared before the
    /// arguments are evaluated.
    /// </summary>
    public IReadOnlyList<SlotCapture> Captures { get; init; } = [];

    public IReadOnlyList<bool> WrittenRef { get; init; } = [];

    /// <summary>
    /// Whether the call was bound where a task-returning call yields its task rather than being awaited at once: in an async
    /// member, lambda or block. Ownership-v3 Requirement 12.2 ends a lease passed to an async member with the call only in a
    /// sync context.
    /// </summary>
    public bool InAsyncContext { get; init; }

    public override IMistType Type { get; } = type;
}