using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Types;

/// <summary>
/// A base type narrowed by a predicate. Named when a type alias declares it and anonymous when a
/// parameter's <c>where</c> clause does, which is the same type without a name to spell it by: an
/// anonymous one displays as its base and is never identical to another, since nothing can name it
/// twice. The predicate is bound once, by PredicateBinder, before any body.
/// </summary>
internal sealed class RefinedType : MistType, IRefinedType
{
    private Pattern? boundPredicate;

    private Scope? predicateScope;

    private readonly IReadOnlyList<TypeParameter> comparedParameters = [];

    private readonly List<RefinedType> closings = [];

    public RefinedType(IMistType baseType, SyntaxNode predicateNode, string? name = null)
        : base(name ?? Anonymous(baseType, predicateNode), new Scope(null), declaringType: null)
    {
        BaseType = baseType;
        PredicateNode = predicateNode;
        IsAnonymous = name is null;
        Declaration = this;
    }

    /// <summary>
    /// The same refinement over a substituted base, which is what a closed receiver makes of one
    /// written over a type parameter. It SHARES the declaration's predicate cell, which is bound against
    /// the base declared there: a copy taken before <c>PredicateBinder</c> runs would stay empty.
    /// </summary>
    public RefinedType(RefinedType declared, IMistType baseType, IReadOnlyDictionary<TypeParameter, IMistType>? closing = null)
        : this(baseType, declared.PredicateNode, declared.IsAnonymous ? null : declared.Name)
    {
        IsSubstituted = declared.IsSubstituted || !ReferenceEquals(baseType, declared.BaseType);
        Declaration = declared.Declaration;
        Closing = closing ?? declared.Closing;
    }

    public bool IsAnonymous { get; }

    public RefinedType Declaration { get; }

    public bool IsSubstituted { get; }

    public IReadOnlyDictionary<TypeParameter, IMistType> Closing { get; } = new Dictionary<TypeParameter, IMistType>();

    public IMistType BaseType { get; }

    /// <summary>
    /// A <c>RefinementPredicateNode</c> from a type alias or an <c>AndPatternNode</c> from a
    /// <c>where</c> clause.
    /// </summary>
    public SyntaxNode PredicateNode { get; }

    public IReadOnlyList<TypeParameter> ComparedParameters { get => Declaration.comparedParameters; init => comparedParameters = value; }

    public Pattern? Predicate
    {
        get => Declaration.boundPredicate;
        internal set => Declaration.boundPredicate = value;
    }

    /// <summary>
    /// The scope the declaration's predicate was bound in; see
    /// <see cref="Construction.Binding.Expressions.PatternBinder.PredicateOfTest"/>.
    /// </summary>
    internal Scope? PredicateScope
    {
        get => Declaration.predicateScope;
        set => Declaration.predicateScope = value;
    }

    IMistType IRefinedType.BaseType => BaseType;

    /// <summary>
    /// One object per closing, since a refinement has no name that tells two closings apart and a union's
    /// constituents are matched by reference.
    /// </summary>
    public RefinedType Close(IMistType baseType, IReadOnlyDictionary<TypeParameter, IMistType> closing)
    {
        lock(Declaration.closings)
        {
            var held = Declaration.closings.Find(other => ReferenceEquals(other.BaseType, baseType) && other.Closing.Count == closing.Count
                && other.Closing.All(pair => closing.TryGetValue(pair.Key, out var value) && ReferenceEquals(pair.Value, value)));

            if(held is null)
            {
                held = new RefinedType(this, baseType, closing);
                Declaration.closings.Add(held);
            }

            return held;
        }
    }

    public IEnumerable<(TypeParameter Parameter, IMistType Argument, IMistType Slot)> SlotsApartFrom(RefinedType other)
    {
        return ReferenceEquals(Declaration, other.Declaration)
            ? Closing.Keys.Union(other.Closing.Keys).Select(parameter => (Parameter: parameter, Argument: SlotOf(parameter), Slot: other.SlotOf(parameter)))
                .Where(pair => !IsOneSlot(pair.Argument, pair.Slot))
            : [];
    }

    private IMistType SlotOf(TypeParameter parameter)
    {
        return Closing.TryGetValue(parameter, out var argument) ? argument : parameter;
    }

    private static bool IsOneSlot(IMistType argument, IMistType slot)
    {
        return ReferenceEquals(argument, slot)
            || (argument is not TypeParameter && slot is not TypeParameter
                && string.Equals(argument.FullyQualifiedName, slot.FullyQualifiedName, StringComparison.Ordinal));
    }

    private static string Anonymous(IMistType baseType, SyntaxNode predicateNode)
    {
        return $"{baseType.Name}{{where@{predicateNode.Span.Start}}}";
    }
}