using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;

namespace Mist.Backends.CSharpTranspiler.Emitter.Cleanup;

internal static class ConstructorDelegation
{
    public static CsMethod Place(CsMethod method)
    {
        var steps = method.Body.Statements;
        var index = 0;
        while(index < steps.Length && !Delegates(steps[index]))
        {
            index++;
        }

        if(index == steps.Length)
        {
            return method;
        }

        if(steps[index] is not CsDelegation chain)
        {
            throw new UnsupportedConstructException("constructor delegation after other steps or inside a guarded region");
        }

        var rest = new CsBlock(steps[(index + 1)..]);
        if(index > 0)
        {
            var prefix = steps[..index];
            if(chain.Arguments.IsEmpty || chain.Arguments[0] is CsReference || chain.Target.Parameters.IsEmpty)
            {
                throw new UnsupportedConstructException("constructor prelude without a value argument");
            }

            var body = new CsBlock([.. prefix, new CsReturn(chain.Arguments[0])]);
            var reads = TreeWalk.Expressions(body);
            if(reads.Any(item => item is CsThis or CsAwait || (item is CsVariable variable
                && method.Parameters.Contains(variable.Local) && (variable.Local.Passing != ArgumentPassing.Value || variable.Local.Storage == Held.OnStackOnly))))
            {
                throw new UnsupportedConstructException("constructor prelude with a receiver, wait or stack reference");
            }

            var locals = prefix.OfType<CsDeclarationStatement>().Select(step => step.Local).ToHashSet();
            var remaining = chain with { Arguments = chain.Arguments[1..] };
            if(TreeWalk.Expressions(remaining).Concat(TreeWalk.Expressions(rest)).OfType<CsVariable>().Any(variable => locals.Contains(variable.Local)))
            {
                throw new UnsupportedConstructException("constructor prelude sharing storage across arguments or the body");
            }

            var invoke = FunctionStorage.Run(new CsLambda([], body, false), chain.Target.Parameters[0], false);
            chain = chain with { Arguments = chain.Arguments.SetItem(0, invoke) };
        }

        return method with { Initializer = chain, Body = rest };
    }

    private static bool Delegates(CsStatement? statement)
    {
        return statement switch
        {
            CsDelegation => true,
            CsTry guarded => Delegates(guarded.Body),
            CsBlock block => block.Statements.Any(Delegates),
            _ => false,
        };
    }
}