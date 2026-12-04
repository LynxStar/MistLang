using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class LocalReceiverReach
{
    [ThreadStatic]
    private static HashSet<Method>? reached;

    public static bool Contains(Method method)
    {
        return reached?.Contains(method.SourceDeclaration ?? method) == true;
    }

    public static IDisposable? Enter(Block body, IMistType? enclosing)
    {
        if(reached is not null || enclosing is not StructType)
        {
            return null;
        }

        reached = Find(body);
        return new Scope();
    }

    private static HashSet<Method> Find(Block body)
    {
        var functions = BodyWalker.DescendantsAndSelf(body).OfType<LocalFunctionStatement>()
            .Where(statement => !statement.Function.Modifiers.IsStatic)
            .ToList();
        var callersByCallee = new Dictionary<Method, List<Method>>(ReferenceEqualityComparer.Instance);
        var carriers = new HashSet<Method>(ReferenceEqualityComparer.Instance);
        var pending = new Queue<Method>();

        foreach(var statement in functions)
        {
            var function = statement.Function;
            var usesReceiver = StructReceivers.Level(function) != ThisTier.None;

            foreach(var node in PurityJudge.ScopeNodes(statement.Body))
            {
                usesReceiver |= ThisEscapes.ReachesThis(node)
                    || node is FunctionReferenceExpression { Receiver: null, Method: { Modifiers.IsStatic: false, DeclaringType: not null } };
                var called = node switch
                {
                    InvocationExpression invocation => invocation.Method,
                    FunctionReferenceExpression reference => reference.Method,
                    _ => null,
                };

                if(called is not { DeclaringType: null, DeclaringBlock: null, Modifiers.IsStatic: false })
                {
                    continue;
                }

                var declaration = called.SourceDeclaration ?? called;
                if(!callersByCallee.TryGetValue(declaration, out var callers))
                {
                    callersByCallee.Add(declaration, callers = []);
                }

                callers.Add(function);
            }

            if(usesReceiver && carriers.Add(function))
            {
                pending.Enqueue(function);
            }
        }

        // Each local body contributes its own receiver use and its edges to declarations.
        while(pending.TryDequeue(out var function))
        {
            foreach(var caller in callersByCallee.GetValueOrDefault(function) ?? [])
            {
                if(carriers.Add(caller))
                {
                    pending.Enqueue(caller);
                }
            }
        }

        return carriers;
    }

    private sealed class Scope : IDisposable
    {
        public void Dispose()
        {
            reached = null;
        }
    }
}