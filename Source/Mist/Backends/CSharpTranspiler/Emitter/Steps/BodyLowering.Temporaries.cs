using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter.Steps;

internal sealed partial class BodyLowering
{
    private readonly Dictionary<Expression, LoweredLocal> loans = new(ReferenceEqualityComparer.Instance);

    private IReadOnlyList<Expression> PrepareLoans(StepScope frame, Expression root)
    {
        var (scope, evaluation) = duties.Loans(root);
        Reserve(frame, scope);
        return evaluation;
    }

    private void Reserve(StepScope frame, IEnumerable<Expression> values)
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
            HoldUntilExit(frame, value, value, new LocalPlace(value, local), guarded: true, acquired: false);
        }
    }

    private void WithLoans(StepScope frame, Expression root, IReadOnlyList<Expression> values, Action evaluate)
    {
        if(values.Count == 0)
        {
            evaluate();
            return;
        }

        Emit(Scope(root, () =>
        {
            Reserve(frame, values);
            evaluate();
        }));
    }

    private Operand Condition(StepScope frame, Expression condition)
    {
        var values = PrepareLoans(frame, condition);
        if(values.Count == 0)
        {
            return Value(frame, condition);
        }

        var result = Temporary(Truth, condition);
        Emit(new Declare(condition, result, null));
        WithLoans(frame, condition, values, () => Emit(new Store(condition, new LocalPlace(condition, result), Value(frame, condition))));
        return new LocalValue(condition, result);
    }

    private void Initialize(StepScope frame, LocalDeclarationStatement declaration, LoweredLocal local, Expression? initial)
    {
        if(initial is null)
        {
            Emit(new Declare(declaration, local, null));
            return;
        }

        if(OptionalUnionIsUnit(local.Type))
        {
            WithLoans(frame, initial, PrepareLoans(frame, initial), () => Discard(frame, initial));
            Emit(new Declare(declaration, local, new Copy(initial, new Constant(initial, null, local.Type, ConstantKind.Unit))));
            return;
        }

        var values = PrepareLoans(frame, initial);
        if(values.Count == 0)
        {
            var value = Entering(frame, initial, local.Type);
            Emit(new Declare(declaration, local, OptionalUnionIsUnit(local.Type) ? new Copy(initial, Hold(value)) : value));
            return;
        }

        Emit(new Declare(declaration, local, null));
        WithLoans(frame, initial, values, () => Emit(new Store(declaration, new LocalPlace(declaration, local), Hold(Entering(frame, initial, local.Type)))));
    }
}