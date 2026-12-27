using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private readonly Dictionary<Expression, LoweredLocal> loans = new(ReferenceEqualityComparer.Instance);

    private IReadOnlyList<Expression> PrepareLoans(Expression root)
    {
        var (scope, evaluation) = duties.Loans(root);
        Reserve(scope);
        return evaluation;
    }

    private void Reserve(IEnumerable<Expression> values)
    {
        foreach(var value in values)
        {
            var type = TypeOf(value);
            if(loans.ContainsKey(value))
            {
                continue;
            }

            var local = Temporary(type, value);
            loans.Add(value, local);
            Emit(new Declare(value, local, null));
            HoldUntilExit(value, value, new LocalPlace(value, local), guarded: true, acquired: false);
        }
    }

    private void WithLoans(Expression root, IReadOnlyList<Expression> values, Action evaluate)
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

    private Operand Condition(Expression condition)
    {
        var values = PrepareLoans(condition);
        if(values.Count == 0)
        {
            return Value(condition);
        }

        var result = Temporary(Truth, condition);
        Emit(new Declare(condition, result, null));
        WithLoans(condition, values, () => Emit(new Store(condition, new LocalPlace(condition, result), Value(condition))));
        return new LocalValue(condition, result);
    }

    private void Initialize(LocalDeclarationStatement declaration, LoweredLocal local, Expression? initial)
    {
        if(initial is null)
        {
            Emit(new Declare(declaration, local, null));
            return;
        }

        if(OptionalUnionIsUnit(local.Type))
        {
            WithLoans(initial, PrepareLoans(initial), () => Discard(initial));
            Emit(new Declare(declaration, local, new Copy(initial, new Constant(initial, null, local.Type, ConstantKind.Unit))));
            return;
        }

        var values = PrepareLoans(initial);
        if(values.Count == 0)
        {
            var value = Entering(initial, local.Type);
            Emit(new Declare(declaration, local, OptionalUnionIsUnit(local.Type) ? new Copy(initial, Hold(value)) : value));
            return;
        }

        Emit(new Declare(declaration, local, null));
        WithLoans(initial, values, () => Emit(new Store(declaration, new LocalPlace(declaration, local), Hold(Entering(initial, local.Type)))));
    }
}