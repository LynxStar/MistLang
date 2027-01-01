using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Expressions;

internal sealed class IndexExpression(
    SyntaxNode node,
    Expression receiver,
    IReadOnlyList<Expression> arguments,
    IMistType type,
    CallForm? form = null) : Expression(node)
{
    public IndexExpression(SyntaxNode node, Expression receiver, Expression index, IMistType type, CallForm? form = null)
        : this(node, receiver, [index], type, form)
    {
    }

    public CallForm? Form { get; } = form;

    public Expression Receiver { get; } = receiver;

    public IReadOnlyList<Expression> Arguments { get; } = arguments;

    public Expression Index => Arguments[0];

    public IReadOnlyList<Expression> Operands => EmptySpread.InOrder(Arguments, EmptySpreads);

    public IReadOnlyList<EmptySpread> EmptySpreads { get; init; } = [];

    public IReadOnlyList<IMistType>? ParameterTypes { get; init; }

    /// <summary>
    /// The user indexer the index selected among the receiver's, or null for an access the target
    /// supplies -- an array's or a span's, whose intrinsic indexer has no accessor a rule could judge --
    /// and for a slice <see cref="Slice"/> reaches.
    /// </summary>
    public Indexer? Indexer { get; init; }

    public IReadOnlyList<ConstructedType> ReceiverPath { get; init; } = [];

    /// <summary>
    /// A single written index can target an element of the collection in <see cref="ParameterTypes"/>.
    /// A computed position instead carries its slot on <see cref="FromEnd"/>.
    /// </summary>
    public IMistType? ParameterType { get; init; }

    public CountedIndexer? FromEnd { get; init; }

    public CountedSlice? Slice { get; init; }

    public IReadOnlyList<SlotCapture> Captures { get; init; } = [];

    /// <summary>
    /// Whether an earlier slot of the same spread reached this very element, so its bounds are judged there.
    /// </summary>
    public bool IsRepeated { get; init; }

    public override IMistType Type { get; } = type;
}