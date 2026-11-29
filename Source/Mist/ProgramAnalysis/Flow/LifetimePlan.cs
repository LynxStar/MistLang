using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Flow;

internal enum LifetimeRelease
{
    None,
    AtExit,
    Guarded,
}

internal readonly record struct LifetimeMark(object Owner, bool Owned, InvocationExpression? Gate = null);

/// <summary>
/// A mark sits on the expression, not its statement, because a throw on either side of a hand-off made
/// mid-expression must see who owns the value. A later mark of one owner on the same expression wraps its earlier one, as it happens after it.
/// </summary>
internal sealed class LifetimePlan(IReadOnlyDictionary<LocalVariable, LocalDeclarationStatement> declarations)
{
    public static readonly LifetimePlan Empty = new(new Dictionary<LocalVariable, LocalDeclarationStatement>());

    private readonly HashSet<object> covered = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> automatic = new(declarations.Keys.Where(local => LocalLifetimes.IsHeld(local.Type)), ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> owed = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> changing = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Expression, List<LifetimeMark>> marks = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, SyntaxNode> acquisitions = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Statement, (object Owner, Holding Holding)> scoped = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<AssignmentExpression, (object Owner, Holding Holding)> replaced = new(ReferenceEqualityComparer.Instance);

    public LocalOwnership? Ownership { get; init; }

    public Method? Member { get; init; }

    public IReadOnlyDictionary<object, List<LocalVariable>> Bound { get; init; } = new Dictionary<object, List<LocalVariable>>();

    public IReadOnlyDictionary<LocalVariable, (object Holder, Expression Scrutinee)> Taken { get; init; } = new Dictionary<LocalVariable, (object, Expression)>();

    public IReadOnlyDictionary<Expression, LocalVariable> HandOffs { get; init; } = new Dictionary<Expression, LocalVariable>();

    public IReadOnlyDictionary<object, EndGuard> Overwrites { get; init; } = new Dictionary<object, EndGuard>();

    public IReadOnlySet<LocalVariable> Leases { get; init; } = new HashSet<LocalVariable>();

    /// <summary>
    /// A local that leases its value owns nothing, so nothing releases it (ownership-v3 Glossary, Lease): a ref, borrowed or
    /// frozen one, one inference makes a loan, and one whose source is a view no owner of this body holds
    /// (<see cref="LifetimeOwners.Leases"/>).
    /// </summary>
    public bool Lends(LocalVariable local)
    {
        return local.IsRef || local.Ownership is OwnershipKind.Borrowed or OwnershipKind.Frozen || Ownership?.IsLoan(local) == true || Leases.Contains(local);
    }

    public bool Covers(LocalDeclarationStatement declaration)
    {
        return declarations.TryGetValue(declaration.Local, out var covering) && ReferenceEquals(covering, declaration);
    }

    public bool Covers(object owner)
    {
        return covered.Contains(owner) || (owner is LocalVariable local && declarations.ContainsKey(local));
    }

    public LifetimeRelease ReleaseOf(LocalDeclarationStatement declaration)
    {
        return Covers(declaration) ? ReleaseOf(declaration.Local) : LifetimeRelease.None;
    }

    public LifetimeRelease ReleaseOf(object owner)
    {
        if(!Covers(owner) || !automatic.Contains(owner) || !owed.Contains(owner))
        {
            return LifetimeRelease.None;
        }

        return changing.Contains(owner) ? LifetimeRelease.Guarded : LifetimeRelease.AtExit;
    }

    public bool NeedsFlag(object owner)
    {
        return ReleaseOf(owner) is LifetimeRelease.Guarded
            || scoped.Values.Any(scope => ReferenceEquals(scope.Owner, owner)
                && (scope.Holding == (Holding.Owned | Holding.Unowned) || (changing.Contains(owner) && owed.Contains(owner))));
    }

    public (object Owner, LifetimeRelease Release)? ReleaseAt(Statement scope)
    {
        if(!scoped.TryGetValue(scope, out var found))
        {
            return null;
        }

        var release = found.Holding switch
        {
            Holding.Owned => LifetimeRelease.AtExit,
            Holding.Owned | Holding.Unowned => LifetimeRelease.Guarded,
            _ => LifetimeRelease.None,
        };

        return (found.Owner, release);
    }

    public IEnumerable<(AssignmentExpression Assignment, object Owner)> Replacements => replaced.Select(pair => (pair.Key, pair.Value.Owner));

    /// <summary>
    /// The old value an assignment ends: released unguarded where the holder certainly still owns it, and
    /// under the holder's flag, read once the stored value is made, where it may not, as when a selection
    /// may store the holder's own value back.
    /// </summary>
    public (object? Owner, LifetimeRelease Release)? Replaced(AssignmentExpression assignment)
    {
        return replaced.TryGetValue(assignment, out var found)
            ? (found.Owner, found.Holding == Holding.Owned ? LifetimeRelease.AtExit : LifetimeRelease.Guarded)
            : Overwrites.ContainsKey(assignment) ? (null, LifetimeRelease.AtExit)
            : null;
    }

    public EndGuard? Overwrite(object at)
    {
        return Overwrites.TryGetValue(at, out var guard) ? guard : null;
    }

    public IReadOnlyList<LifetimeMark> MarksAfter(Expression node)
    {
        return marks.TryGetValue(node, out var found)
            ? found.Where(mark => NeedsFlag(mark.Owner)).ToList()
            : [];
    }

    public bool Gates(InvocationExpression call)
    {
        return marks.Values.Any(found => found.Exists(mark => ReferenceEquals(mark.Gate, call) && NeedsFlag(mark.Owner)));
    }

    public SyntaxNode? AcquiredAt(LocalDeclarationStatement declaration)
    {
        return declaration.Initializer?.Node ?? acquisitions.GetValueOrDefault(declaration.Local);
    }

    internal void Cover(object owner, bool automaticallyDrops = true)
    {
        _ = covered.Add(owner);

        if(automaticallyDrops)
        {
            _ = automatic.Add(owner);
        }
    }

    internal void Owe(object owner)
    {
        _ = owed.Add(owner);
    }

    internal void Take(object owner)
    {
        _ = changing.Add(owner);
    }

    internal void Mark(Expression at, object owner, bool owned, InvocationExpression? gate = null)
    {
        _ = changing.Add(owner);

        if(!marks.TryGetValue(at, out var found))
        {
            found = [];
            marks.Add(at, found);
        }

        if(!found.Contains(new LifetimeMark(owner, owned, gate)))
        {
            var earlier = found.FindIndex(mark => ReferenceEquals(mark.Owner, owner));
            found.Insert(earlier < 0 ? found.Count : earlier, new LifetimeMark(owner, owned, gate));
        }

        if(owned)
        {
            _ = acquisitions.TryAdd(owner, at.Node);
        }
    }

    internal void Replace(AssignmentExpression assignment, object owner, Holding holding)
    {
        var joined = replaced.TryGetValue(assignment, out var found) ? found.Holding | holding : holding;
        replaced[assignment] = (owner, joined);

        if(joined != Holding.Owned)
        {
            Owe(owner);
        }
    }

    internal void Scope(Statement scope, object owner, Holding holding)
    {
        scoped[scope] = (owner, scoped.TryGetValue(scope, out var found) ? found.Holding | holding : holding);

        if(holding.HasFlag(Holding.Owned))
        {
            _ = changing.Add(owner);
        }
    }

    internal void Settle()
    {
        foreach(var (_, (owner, holding)) in scoped)
        {
            if(holding == (Holding.Owned | Holding.Unowned))
            {
                Owe(owner);
            }
        }
    }
}