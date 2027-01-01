using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Flow;

internal readonly record struct ArgumentChoice(ArgumentSelection Selection, int OwnerIndex);

internal sealed class ArgumentSelection(Expression value, Expression settlesAt, IReadOnlyList<Expression> leaves)
{
    private readonly Dictionary<object, int> ownerIndices = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Expression, int> leafIndices = new(ReferenceEqualityComparer.Instance);

    public Expression Value { get; } = value;

    public Expression SettlesAt { get; } = settlesAt;

    public IReadOnlyList<Expression> Leaves { get; } = leaves;

    public int ChoiceAt(Expression leaf)
    {
        return leafIndices.GetValueOrDefault(leaf);
    }

    public ArgumentChoice Choose(Expression leaf, object owner)
    {
        if(!ownerIndices.TryGetValue(owner, out var index))
        {
            index = ownerIndices.Count + 1;
            ownerIndices.Add(owner, index);
        }

        leafIndices[leaf] = index;
        return new ArgumentChoice(this, index);
    }
}

internal sealed partial class LifetimePlan
{
    private readonly Dictionary<Expression, ArgumentSelection> arguments = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Expression, ArgumentSelection> argumentLeaves = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, List<ArgumentSelection>> argumentSelections = new(ReferenceEqualityComparer.Instance);

    public ArgumentSelection? SelectionOf(Expression value)
    {
        return arguments.GetValueOrDefault(value);
    }

    public ArgumentSelection? ArgumentSelectionAt(Expression leaf)
    {
        return argumentLeaves.GetValueOrDefault(leaf);
    }

    public IEnumerable<ArgumentSelection> ArgumentSelectionsOf(object owner)
    {
        return argumentSelections.TryGetValue(owner, out var selections) ? selections : [];
    }

    internal void DeferSelection(ArgumentSelection selection, Expression leaf, object owner, InvocationExpression? gate)
    {
        RequireWritable();
        if(!argumentSelections.TryGetValue(owner, out var selections))
        {
            selections = [];
            argumentSelections.Add(owner, selections);
        }

        if(!selections.Contains(selection))
        {
            selections.Add(selection);
        }

        if(arguments.TryAdd(selection.Value, selection))
        {
            foreach(var alternative in selection.Leaves)
            {
                _ = argumentLeaves.TryAdd(alternative, selection);
            }
        }

        // A throw during the remaining arguments still unwinds the selected owner's scope.
        Owe(owner);
        Mark(selection.SettlesAt, owner, owned: false, gate, atArgument: true, choice: selection.Choose(leaf, owner));
    }
}