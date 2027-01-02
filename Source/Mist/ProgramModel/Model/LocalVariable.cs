using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramModel.Model;

internal class LocalVariable(string name, IMistType type) : IAliasName
{
    public string Name { get; } = name;

    public IMistType Type { get; } = type;

    public bool IsKnownResultError { get; init; }

    public bool IsDiscard { get; init; }

    public bool InfersOwnership { get; init; }

    public bool IsRef { get; init; }

    public bool IsReceiver { get; init; }

    public bool IsIterationVariable { get; init; }

    public bool IsPatternBound { get; init; }

    /// <summary>
    /// Every tier erases at emission, but <c>owned</c> is read before that: it is what obliges an
    /// incoming value to be independent, and so decides whether a clone is inserted. See
    /// <see cref="Construction.Binding.OwnedProvenance"/>.
    /// </summary>
    public OwnershipKind Ownership { get; init; }

    /// <summary>
    /// The tier the declaration spelled, before the binder promotes a Result local to <see cref="Ownership"/>
    /// owned.
    /// </summary>
    public OwnershipKind WrittenOwnership { get; init; }

    public SyntaxNode? DeclarationNode { get; init; }

    /// <summary>
    /// The <c>readonly</c> modifier as written. PAIRED with <see cref="IsRef"/> it is Mist's
    /// <c>readonly ref</c> -- an alias the referent cannot be written through.
    /// </summary>
    public bool IsReadonly { get; init; }

    /// <summary>
    /// The declaration or incoming value already has a diagnostic. This evidence follows a read.
    /// Contextual typing for a later assignment uses <see cref="TypeIsFailed"/> from the declaration.
    /// </summary>
    public bool IsFailed
    {
        get => field || TypeIsFailed;
        init;
    }

    public bool TypeIsFailed { get; init; }

    public Expression? FailureSource { get; init; }

    public Expression? Referent { get; init; }

    public Parameter? Parameter { get; init; }

    /// <summary>
    /// The name stands for an ambient value, a <c>with</c> clause's or a named <c>with</c> declaration's.
    /// Structured-context Requirements 4.1 and 7.5 make such a name unassignable: a second value under it
    /// would no longer be the one a callee reads.
    /// </summary>
    public bool IsContextBound { get; init; }

    public bool IsClauseBound { get; init; }

    /// <summary>
    /// The pack a <c>TArgs is Type[N] fixed</c> guard proved the size of, for the binding that guard
    /// declares. Kept because the binding's own type, <c>Type[N]</c>, says how many elements there are
    /// and not whose: <c>fixed[0]</c> in a type position has to BE <c>TArgs[0]</c>, the type every other
    /// mention of that element names, or a value read out of the pack would not be assignable to it.
    /// </summary>
    public TypeParameter? NarrowedPack { get; init; }
}