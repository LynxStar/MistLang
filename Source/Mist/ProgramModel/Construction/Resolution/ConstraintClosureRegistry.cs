using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Resolution;

/// <summary>
/// Every type used to close a PARAMETERIZED constructor constraint, paired with the signature it
/// closes and a node to report against.
/// <para>
/// Separate from <see cref="TypeInterner"/> because the interner cannot see half of them: a generic
/// TYPE closure interns a ConstructedType, but a generic METHOD call's type arguments live on the
/// expression that denotes the callee and are never interned.
/// </para>
/// <para>
/// A closure reached through substitution is normally covered by its generic declaration. An <c>Outer of T</c> that
/// constructs an inner generic must itself carry the constraint for the program to type-check, so
/// the concrete type reaches the inner one only by closing the OUTER, and that closure is a source
/// site already recorded here. An erased alias needs witnesses for the constructed types in its
/// resolved target because the alias itself has no emitted constraint clause.
/// </para>
/// </summary>
internal sealed class ConstraintClosureRegistry
{
    private readonly ClosingLog log = new(ClosingEntities.Uninterned, ClosingEntities.Uninterned);

    public IEnumerable<ConstraintClosure> Closures => Closed();

    public IReadOnlyList<TypeClosing> TypeClosings => new RecordedView<TypeClosing>(log.Types);

    public IReadOnlyList<MemberClosing> MemberClosings => new RecordedView<MemberClosing>(log.Members);

    /// <summary>
    /// Every type argument written or inferred in source against the parameter it closes, whatever
    /// that parameter's constraints. The constructor closures above are the subset emission needs a
    /// witness for; a rule judging the closing itself needs all of them, and the node each was closed at.
    /// </summary>
    public IReadOnlyList<TypeArgumentClosing> Closings => new RecordedView<TypeArgumentClosing>(log.Arguments);

    /// <summary>
    /// The closings whose argument is itself a type parameter: an enclosing declaration forwarding its
    /// own, which a rule about what a closing lets through has to follow to that declaration's closings.
    /// </summary>
    public IReadOnlyList<TypeArgumentClosing> OpenClosings => new RecordedView<TypeArgumentClosing>(log.OpenArguments);

    public IEnumerable<TypeArgumentClosing> StampableOpenClosings => OpenClosings.Where(closing => TypeApplications.IsStampable(closing.Parameter));

    /// <summary>
    /// Marks the node a declaration's implements list, a conformance or a constraint bound is written at,
    /// before it is resolved, so the closing of the named type carries the site and subject. Its
    /// qualifiers can share the same diagnostic node but are ordinary uses, as are its nested arguments.
    /// </summary>
    public void MarkSite(SyntaxNode node, ClosingSite site, MistType subject)
    {
        log.MarkSite(node, site, subject);
    }

    public void RecordType(
        IMistType definition, IReadOnlyList<IMistType> typeArguments, SyntaxNode node, ConstructedType? enclosing = null, Scope? boundIn = null,
        bool isQualifier = false)
    {
        log.RecordType(definition, typeArguments, node, enclosing, boundIn, isQualifier);
    }

    public IMistType BindSubstitutionTarget(DeclaredType definition, Scope scope, SyntaxNode? target, Func<IMistType> bind)
    {
        // Resolving a transparent alias can erase applications that still need checking when the declaration is closed.
        log.OpenCapture(scope, target);

        try
        {
            var type = bind();
            definition.SubstitutionApplications = new RecordedView<SubstitutionTypeApplication>(log.Captured(scope));
            return type;
        }
        finally
        {
            log.CloseCapture(scope);
        }
    }

    public void RecordSubstitutionTargetComposite(IMistType type, Scope scope)
    {
        log.RecordComposite(type, scope);
    }

    public void RecordMethod(
        Method method, IReadOnlyList<IMistType> typeArguments, TypeSubstitution closing, SyntaxNode node, Scope? boundIn = null,
        ConstructedType? adaptedStorage = null, IMistType? source = null)
    {
        log.RecordMethod(method, typeArguments, closing, node, boundIn, adaptedStorage, source);
    }

    public void RecordCallable(Method method, TypeSubstitution substitution, SyntaxNode node, Scope? boundIn, bool hasAdaptedStorage = false)
    {
        RecordMember(method.Scope, substitution, node, boundIn, hasAdaptedStorage);
    }

    public void RecordStorageMember(LookupResult member, TypeSubstitution substitution, SyntaxNode node, Scope boundIn)
    {
        log.RecordStorageMember(member, substitution, node, boundIn);
    }

    public void RecordMember(
        Scope? target, TypeSubstitution substitution, SyntaxNode node, Scope? boundIn, bool hasAdaptedStorage = false)
    {
        log.RecordMember(target, substitution, node, boundIn, hasAdaptedStorage);
    }

    public void Absorb(ConstraintClosureRegistry attempted)
    {
        log.Absorb(attempted.log);
    }

    private IEnumerable<ConstraintClosure> Closed()
    {
        foreach(var witness in log.Witnesses())
        {
            yield return Closure(witness);
        }
    }

    private static ConstraintClosure Closure(ConstructorWitness witness)
    {
        return new ConstraintClosure(witness.TypeArgument, witness.Signature, witness.Closed, witness.Bounds, witness.Node,
            [.. witness.Parameters.Cast<TypeParameter>()]);
    }
}

internal sealed record TypeClosing(
    IMistType Definition, IReadOnlyList<IMistType> Arguments, ConstructedType? Enclosing, SyntaxNode Node, Scope? BoundIn,
    ClosingSite Site = ClosingSite.Written, MistType? Subject = null) : IRecordedType
{
    IConstructedType? IRecordedType.Enclosing => Enclosing;

    public IMistType? Resolve(TypeInterner? interner)
    {
        return TypeApplications.Target(this, interner is null ? ClosingEntities.Uninterned : new ClosingEntities(interner));
    }
}

internal sealed record MemberClosing(
    Scope Target, TypeSubstitution Substitution, SyntaxNode Node, Scope? BoundIn = null, bool HasAdaptedStorage = false) : IRecordedMember;

/// <param name="Bounds">The closed signature with each slot that has type parameters as its bound, which is how C# spells one.</param>
internal sealed record ConstraintClosure(
    IMistType TypeArgument, IReadOnlyList<IMistType> Signature, IReadOnlyList<IMistType> Closed, IReadOnlyList<IMistType> Bounds, SyntaxNode Node,
    IReadOnlyList<TypeParameter> Parameters);

/// <param name="Closing">
/// The whole site's substitution rather than this one pair, because a constraint may name a sibling
/// parameter, the receiver's or an enclosing declaration's -- <c>where U : T</c>, <c>where T : IRank of T</c> --
/// and is only judged once every parameter it names is replaced by what this site closed it with.
/// </param>
internal sealed record TypeArgumentClosing(
    TypeParameter Parameter, IMistType Argument, SyntaxNode Node, TypeSubstitution Closing, Scope? BoundIn = null,
    ClosingSite Site = ClosingSite.Written, MistType? Subject = null, SlotFilling? Filling = null) : IRecordedArgument;

internal sealed record SlotFilling(IMistType Closing, IMistType Conformer) : ISlotFilling;