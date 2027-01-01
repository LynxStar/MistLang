using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;

namespace Mist.Backends.CSharpTranspiler.Emitter.Cleanup;

internal sealed class TemporaryFolding(List<CsStatement> output, Dictionary<CsLocal, int> uses, HashSet<CsLocal> parameters)
{
    private enum Access
    {
        Fixed,
        Read,
        Ordered,
    }

    public void Append(CsStatement step)
    {
        if(step is CsIf branch)
        {
            output.Add(Branch(branch));
            return;
        }

        if(output.Count == 0)
        {
            output.Add(step);
            return;
        }

        var rewritten = step switch
        {
            CsDeclarationStatement { Local.Passing: ArgumentPassing.Value, Initial: { } initial } declaration =>
                declaration with { Initial = Value(initial) },
            CsEvaluate evaluation => evaluation with { Value = Value(evaluation.Value) },
            CsReturn { Value: { } value } result => result with { Value = Value(value) },
            CsAssign assign => Store(assign),
            CsDelegation chain => chain with { Arguments = Arguments(chain.Arguments, Access.Fixed, true) },
            _ => step,
        };

        output.Add(rewritten);
    }

    private CsStatement Branch(CsIf branch)
    {
        var condition = Value(branch.Condition);
        if(branch.Then.Statements is not [CsAssign { Target: CsVariable { Local.Temporary: true, Local.Passing: ArgumentPassing.Value } target } yes]
            || branch.Else?.Statements is not [CsAssign { Target: CsVariable other } no] || target.Local != other.Local
            || target.Local.Type is not CsNamed { Namespace: "System", Name: "Boolean" or "Int32" or "String" })
        {
            return branch with { Condition = condition };
        }

        CsExpression choice = (yes.Value, no.Value) switch
        {
            (_, CsLiteral { Value: false }) => new CsBinary(CsBinaryKind.AndAlso, condition, yes.Value),
            (CsLiteral { Value: true }, _) => new CsBinary(CsBinaryKind.OrElse, condition, no.Value),
            _ => new CsConditional(condition, yes.Value, no.Value),
        };
        uses[target.Local]--;
        if(output is [.., CsDeclarationStatement { Initial: null } declaration] && declaration.Local == target.Local)
        {
            output.RemoveAt(output.Count - 1);
            uses[target.Local]--;
            return declaration with { Initial = choice };
        }

        return new CsAssign(target, choice);
    }

    private CsAssign Store(CsAssign assign)
    {
        var prefix = assign.Target switch
        {
            CsVariable => Access.Fixed,
            CsMember member => Effect(member.Receiver),
            _ => Access.Ordered,
        };
        var value = Value(assign.Value, prefix);
        var location = assign.Target is CsMember or CsElement ? Value(assign.Target) : assign.Target;
        return new CsAssign(location, value);
    }

    private Access Effect(CsExpression expression)
    {
        return expression switch
        {
            CsLiteral or CsDefault or CsTypeName or CsOperator or CsLambda { Quoted: true } => Access.Fixed,
            CsVariable { Local: { Temporary: true, Passing: ArgumentPassing.Value } local } when uses.GetValueOrDefault(local) == 1 => Access.Fixed,
            CsVariable or CsThis => Access.Read,
            _ => Access.Ordered,
        };
    }

    private Access After(Access prefix, CsExpression expression)
    {
        return (Access)Math.Max((int)prefix, (int)Effect(expression));
    }

    // Visit inputs backwards so a later computation can move out of the way of an earlier one.
    // Each move must also cross the part of the consumer that will execute before the input.
    private ImmutableArray<CsExpression> Arguments(ImmutableArray<CsExpression> arguments, Access prefix, bool delegation = false)
    {
        if(arguments.IsEmpty)
        {
            return arguments;
        }

        var before = new Access[arguments.Length];
        for(var i = 0; i < arguments.Length; i++)
        {
            before[i] = prefix;
            prefix = After(prefix, arguments[i]);
        }

        var result = arguments.ToBuilder();
        for(var i = arguments.Length - 1; i >= 0; i--)
        {
            result[i] = arguments[i] switch
            {
                CsVariable variable => Inline(variable, before[i], delegation),
                _ when delegation => arguments[i],
                _ => Value(arguments[i], before[i]),
            };
        }

        return result.MoveToImmutable();
    }

    private CsExpression Value(CsExpression expression, Access prefix = Access.Fixed)
    {
        switch(expression)
        {
            case CsVariable variable:
                return Inline(variable, prefix);
            case CsAwait wait:
                return wait with { Work = Value(wait.Work, prefix) };
            case CsUnary unary:
                return unary with { Value = Value(unary.Value, prefix) };
            case CsCast cast:
                return cast with { Value = Value(cast.Value, prefix) };
            case CsNotNull test:
                return test with { Value = Value(test.Value, prefix) };
            case CsIs test:
                return test with { Value = Value(test.Value, prefix) };
            case CsBinary { Kind: CsBinaryKind.AndAlso or CsBinaryKind.OrElse } lazy:
                return lazy with { Left = Value(lazy.Left, prefix) };
            case CsBinary binary:
                var right = Value(binary.Right, After(prefix, binary.Left));
                return binary with { Left = Value(binary.Left, prefix), Right = right };
            case CsMember member:
                return member with { Receiver = Receiver(member.Receiver, prefix) };
            case CsElement element:
                var indices = Arguments(element.Indices, After(prefix, element.Array));
                return CsElement.At(Receiver(element.Array, prefix), indices);
            case CsNewArray array:
                return array with { Size = Value(array.Size, prefix) };
            case CsNew creation:
                return creation with { Arguments = Arguments(creation.Arguments, prefix) };
            case CsCall call:
                var first = call.Target is CsMember method ? method.Receiver : call.Target;
                var arguments = Arguments(call.Arguments, After(prefix, first));
                return call with { Target = Value(call.Target, prefix), Arguments = arguments };
            default:
                return expression;
        }
    }

    private CsExpression Receiver(CsExpression receiver, Access prefix)
    {
        return receiver is CsVariable { Local.Storage: not Held.ByReference } ? receiver : Value(receiver, prefix);
    }

    private CsExpression Inline(CsVariable variable, Access prefix, bool delegation = false)
    {
        var local = variable.Local;
        if(!local.Temporary || local.Passing != ArgumentPassing.Value || local.Storage == Held.OnStackOnly || uses.GetValueOrDefault(local) != 1)
        {
            return variable;
        }

        for(var i = output.Count - 1; i >= 0; i--)
        {
            if(output[i] is not CsDeclarationStatement declaration || declaration.Local != local)
            {
                continue;
            }

            if(declaration.Initial is not { } value || !CanNest(value, local.Type, delegation) || !Commutes(value, prefix))
            {
                return variable;
            }

            for(var j = i + 1; j < output.Count; j++)
            {
                if(!CanCross(value, output[j]))
                {
                    return variable;
                }
            }

            output.RemoveAt(i);
            return value;
        }

        return variable;
    }

    private bool CanNest(CsExpression value, CsType type, bool delegation)
    {
        if(delegation)
        {
            return value is CsLiteral || (value is CsVariable read && parameters.Contains(read.Local) && read.Local.Type == type)
                || ((value is CsCast cast ? cast.Value : value) is CsNew creation && creation.Arguments.All(argument => argument is CsLiteral or CsDefault
                    || (argument is CsVariable input && parameters.Contains(input.Local) && input.Local.Passing == ArgumentPassing.Value)));
        }

        return value switch
        {
            CsVariable read => read.Local.Type == type,
            CsLambda { Quoted: true } or CsThis or CsMember or CsElement or CsCall or CsNew or CsNotNull or CsIs => true,
            CsBinary or CsUnary or CsCast or CsConditional => !Constant(value),
            _ => false,
        };
    }

    internal static bool Constant(CsExpression expression)
    {
        return expression switch
        {
            CsLiteral or CsDefault => true,
            CsConditional choice => Constant(choice.Condition) && Constant(choice.Then) && Constant(choice.Else),
            CsBinary binary => Constant(binary.Left) && Constant(binary.Right),
            CsCast cast => Constant(cast.Value),
            CsUnary unary => Constant(unary.Value),
            _ => false,
        };
    }

    private bool Commutes(CsExpression value, Access prefix)
    {
        return value is CsLambda { Quoted: true } || prefix == Access.Fixed || (prefix == Access.Read && Effect(value) != Access.Ordered);
    }

    private bool CanCross(CsExpression value, CsStatement step)
    {
        return step switch
        {
            CsDeclarationStatement { Initial: null } => true,
            CsDeclarationStatement { Local.Passing: ArgumentPassing.Value, Initial: { } initial } => Commutes(value, Effect(initial)),
            CsAssign { Target: CsVariable { Local.Passing: ArgumentPassing.Value } target } store =>
                value is CsVariable { Local.Passing: ArgumentPassing.Value } read && read.Local != target.Local && Effect(store.Value) != Access.Ordered,
            _ => false,
        };
    }
}