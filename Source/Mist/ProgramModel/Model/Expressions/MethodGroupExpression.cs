using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Expressions;

/// <summary>
/// Every overload a name resolved to, held between the lookup that found them and the context that
/// constrains them to one. A binder intermediate rather than anything in the finished program.
/// <para>
/// Two constraints consume it: an invocation selects on its bound argument types, and a conversion to
/// a function type selects on the target signature. The second arrives either from the position the
/// group sits in or, where an argument's own call has yet to choose, from the parameter that call
/// settles on -- see <see cref="Construction.Binding.MethodGroupConversion"/>. Nothing else consumes
/// one, so a group still standing at the end of binding is two failures rather than a representable
/// state -- nothing resolved it, and nothing reported that.
/// </para>
/// <para>
/// It has to exist because arguments are bound before the overload they are arguments to is
/// selected, so a group in an argument slot has no target available yet. Reaching its consumer
/// directly does not need it -- <c>BindMemberAccess</c> and <c>BindInvocation</c> are one statement
/// apart -- and there it is only ever a local.
/// </para>
/// </summary>
internal sealed class MethodGroupExpression : Expression
{
    public MethodGroupExpression(
        SyntaxNode node,
        Expression? receiver,
        string memberName,
        IReadOnlyList<Method> candidates,
        ConstructedType? receiverConstructed,
        bool isConditional = false)
        : base(node)
    {
        Receiver = receiver;
        MemberName = memberName;
        Candidates = candidates;
        ReceiverConstructed = receiverConstructed;
        IsConditional = isConditional;
    }

    /// <summary>
    /// What the group was reached through, or null for a bare name resolved from the scope chain.
    /// </summary>
    public Expression? Receiver { get; }

    public string MemberName { get; }

    /// <summary>Never empty.</summary>
    public IReadOnlyList<Method> Candidates { get; }

    public IReadOnlyList<Method> LessSpecific { get; init; } = [];

    /// <summary>
    /// Selection needs it to substitute -- see <c>OverloadResolution.ParameterType</c>.
    /// </summary>
    public ConstructedType? ReceiverConstructed { get; }

    /// <summary>
    /// Per candidate, the constructed bases it was reached through -- what an inherited method of a
    /// generic base needs before its signature means anything, and which the receiver alone cannot
    /// say, since each depth of the chain may bind the parameters differently.
    /// </summary>
    public IReadOnlyDictionary<Method, IReadOnlyList<ConstructedType>>? Paths { get; init; }

    /// <summary>
    /// Whether the group was reached through <c>?.</c>, in which case the invocation that
    /// consumes it lifts its result and emits conditionally.
    /// </summary>
    public bool IsConditional { get; }

    public IMistType? BoundReceiverType { get; init; }

    public MistType? EnclosingType { get; init; }

    public IReadOnlyList<TypeParameter> CallerConditions { get; init; } = [];

    public IMistType? SourceReceiver => BoundReceiverType ?? Receiver?.Type ?? EnclosingType;

    public IReadOnlyList<IMistType>? StatedTypeArguments { get; init; }

    /// <summary>
    /// Arguments resolved or packed against a candidate's own slots. A candidate may reuse the
    /// shared type resolution and bind its own pack from it. Resolution reports belong to the
    /// selected candidate, with <see cref="StatedShared"/> holding reports for the shared list.
    /// </summary>
    public IReadOnlyDictionary<Method, StatedResolution>? StatedPerCandidate { get; init; }

    public Withheld? StatedShared { get; init; }

    public IReadOnlyList<SlotCapture> StatedSharedCaptures { get; init; } = [];

    public IReadOnlyList<SlotCapture> ReceiverCaptures { get; init; } = [];

    public IReadOnlyList<SlotCapture> ClosingCaptures { get; init; } = [];

    public MethodGroupExpression ThroughClosing(IReadOnlyList<SlotCapture> captures)
    {
        return Copy(Candidates, LessSpecific, captures);
    }

    public MethodGroupExpression Widened()
    {
        return Copy([.. Candidates, .. LessSpecific], [], ClosingCaptures);
    }

    private MethodGroupExpression Copy(IReadOnlyList<Method> candidates, IReadOnlyList<Method> lessSpecific, IReadOnlyList<SlotCapture> closingCaptures)
    {
        return new MethodGroupExpression(Node, Receiver, MemberName, candidates, ReceiverConstructed, IsConditional)
        {
            LessSpecific = lessSpecific,
            Paths = Paths,
            BoundReceiverType = BoundReceiverType,
            EnclosingType = EnclosingType,
            CallerConditions = CallerConditions,
            StatedTypeArguments = StatedTypeArguments,
            StatedPerCandidate = StatedPerCandidate,
            StatedShared = StatedShared,
            StatedSharedCaptures = StatedSharedCaptures,
            ReceiverCaptures = ReceiverCaptures,
            ClosingCaptures = closingCaptures,
        };
    }

    public IReadOnlyList<IMistType>? StatedArgumentsFor(Method candidate)
    {
        return StatedPerCandidate is { } own && own.TryGetValue(candidate, out var resolved) ? resolved.Arguments : StatedTypeArguments;
    }

    public IReadOnlyList<SlotCapture> StatedCapturesFor(Method candidate)
    {
        return StatedPerCandidate is { } own && own.TryGetValue(candidate, out var resolved) ? resolved.Captures : StatedSharedCaptures;
    }

    public void SettleStated(Method? selected)
    {
        if(StatedPerCandidate is null)
        {
            return;
        }

        var reports = StatedPerCandidate.Values.Select(resolution => resolution.Withheld).OfType<Withheld>().Distinct().ToList();
        var clean = reports.Exists(report => report.Occurrences.IsEmpty);
        var kept = selected is not null
            ? StatedPerCandidate.GetValueOrDefault(selected)?.Withheld
            : StatedShared is not null || clean ? null : reports.FirstOrDefault();

        if(StatedShared is { Decided: false } shared)
        {
            if(selected is not null ? kept is null : !clean)
            {
                shared.Commit();
            }
            else
            {
                shared.Discard();
            }
        }

        foreach(var withheld in reports)
        {
            if(withheld.Decided)
            {
                continue;
            }

            if(ReferenceEquals(withheld, kept))
            {
                withheld.Commit();
            }
            else
            {
                withheld.Discard();
            }
        }
    }

    public override IMistType Type { get; } = MethodGroupType.Instance;
}