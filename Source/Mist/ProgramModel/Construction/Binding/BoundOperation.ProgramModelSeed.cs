using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Binding;

internal interface IFailureValue
{
    IMistType Type { get; }
}

internal interface IFailureView
{
    BoundOperation Read(IFailureValue value);

    bool IsSourceRejected(IMistType candidate);
}

internal enum OperationShape : byte
{
    Leaf,
    RetainedError,
    LocalRead,
    Lambda,
    Invocation,
    MethodGroup,
    MethodReference,
    FunctionReference,
    MemberAccess,
    Index,
    Assignment,
    CompoundAssignment,
    Replace,
    Creation,
    ImplicitConversion,
    SpreadSource,
    SpreadSourceRead,
    ArrayLiteral,
    FlagsLiteral,
    FlagRead,
    FlagChange,
    Switch,
    Coalesce,
    Unary,
    Binary,
    Cast,
    As,
    AsyncLift,
    Clone,
    ExtensionPropertyAccess,
    ArrayCreation,
    TupleLiteral,
    AnonymousObject,
    Spread,
    Stackalloc,
    Range,
    InterpolatedString,
}

internal readonly struct BoundOperation(
    OperationShape shape, IReadOnlyList<IFailureValue> operands, int declarations, int failedDeclarations, bool isTypeFailed)
{
    public OperationShape Shape { get; } = shape;

    public IReadOnlyList<IFailureValue> Operands { get; } = operands;

    public int Declarations { get; } = declarations;

    public int FailedDeclarations { get; } = failedDeclarations;

    public bool IsTypeFailed { get; } = isTypeFailed;

    public IMethod? Called { get; private init; }

    public IMistType? CalledOn { get; private init; }

    public LookupResult? Member { get; private init; }

    public bool IsConditional { get; private init; }

    public BoundOperation Calling(IMethod? called, IMistType? calledOn)
    {
        return this with { Called = called, CalledOn = calledOn };
    }

    public BoundOperation Reaching(LookupResult? member, bool isConditional)
    {
        return this with { Member = member, IsConditional = isConditional };
    }
}