using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts;

internal sealed partial class BodyContent
{
    internal FlowContent Flow => content;
}

internal abstract record ReleaseAction
{
    public sealed record Present(IMistType Payload) : ReleaseAction;

    public sealed record Await(IMistType Result, bool EndResult) : ReleaseAction;

    public sealed record Call(Method Drop, IMistType Result, bool EndResult, bool Recursive) : ReleaseAction;

    public sealed record Storage : ReleaseAction;
}

internal readonly record struct LocalRelease(ReleaseWhen When, bool BeforeInitializer, bool Acquired, bool UsedTask);

internal readonly record struct Replacement(object? Owner, bool Conditional, bool TestPresence, bool InstallOnFailure);

internal partial interface IReleaseDuties
{
    IEnumerable<(object Owner, ReleaseWhen Release, OwnershipState State)> Entry();

    LocalRelease Local(LocalDeclarationStatement declaration);

    bool EndsYield(IMistType type);

    ReleaseAction? Ending(IMistType type);

    Replacement? ReplacementOf(AssignmentExpression assignment);

    (IReadOnlyList<Expression> Scope, IReadOnlyList<Expression> Evaluation) Loans(Expression root);
}