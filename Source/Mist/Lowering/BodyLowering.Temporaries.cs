using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Lowering;

internal sealed record TemporaryOwners(
    Func<Expression, IEnumerable<Expression>> Fresh,
    Func<Expression, IEnumerable<Expression>> Lent,
    Func<Expression, IEnumerable<Expression>> Initializing,
    Func<Expression, IEnumerable<Expression>> InitializerReceivers);

internal sealed partial class BodyLowering
{
    private readonly Dictionary<Expression, LoweredLocal> loans = new(ReferenceEqualityComparer.Instance);

    private List<Expression> PrepareLoans(Expression root, bool repeated = false, bool initializer = false)
    {
        if(facts.Temporaries is not { } owners || facts.Milestone < 3)
        {
            return [];
        }

        var fresh = owners.Fresh(root);
        if(!repeated)
        {
            Reserve(fresh);
        }

        if(initializer)
        {
            Reserve(owners.Initializing(root).Except(owners.InitializerReceivers(root)));
        }

        return [.. owners.Lent(root).Concat(repeated ? fresh : []).Where(value => !loans.ContainsKey(value))];
    }

    private void Reserve(IEnumerable<Expression> values)
    {
        foreach(var value in values)
        {
            var type = TypeOf(value);
            if(loans.ContainsKey(value) || !Owned(type) || !TypeClasses.OwesRelease(type))
            {
                continue;
            }

            var local = Temporary(type, value);
            loans.Add(value, local);
            Emit(new Declare(value, local, null));
            HoldUntilExit(value, value, new LocalPlace(value, local), LifetimeRelease.Guarded, false);
        }
    }

    private void WithLoans(Expression root, List<Expression> values, Action evaluate)
    {
        if(values.Count == 0)
        {
            evaluate();
            return;
        }

        Emit(Scope(root, () =>
        {
            Reserve(values);
            evaluate();
        }));
    }

    private Operand Condition(Expression condition, bool repeated)
    {
        var values = PrepareLoans(condition, repeated);
        if(values.Count == 0)
        {
            return Value(condition);
        }

        var result = Temporary(Truth, condition);
        Emit(new Declare(condition, result, null));
        WithLoans(condition, values, () => Emit(new Store(condition, new LocalPlace(condition, result), Value(condition))));
        return new LocalValue(condition, result);
    }

    private void Initialize(LocalDeclarationStatement declaration, LoweredLocal local)
    {
        if(declaration.Initializer is not { } initial)
        {
            Emit(new Declare(declaration, local, null));
            return;
        }

        var values = PrepareLoans(initial, initializer: true);
        if(values.Count == 0)
        {
            Emit(new Declare(declaration, local, Entering(initial, local.Type)));
            return;
        }

        Emit(new Declare(declaration, local, null));
        WithLoans(initial, values, () => Emit(new Store(declaration, new LocalPlace(declaration, local), Hold(Entering(initial, local.Type)))));
    }
}