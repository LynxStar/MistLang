using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed class LocalReceiverLambdas(
    StructType owner, string passing, HashSet<LocalVariable> bindings, LocalReceiverLambdas? previous) : IDisposable
{
    [ThreadStatic]
    private static LocalReceiverLambdas? current;

    private readonly HashSet<LocalVariable> locals = bindings;

    public StructType Owner { get; } = owner;

    public string Passing { get; } = passing;

    public static LocalReceiverLambdas? Of(LocalVariable local)
    {
        return current?.locals.Contains(local) == true ? current : null;
    }

    public static (LocalVariable Local, string Passing)? Callee(InvocationExpression call)
    {
        return call is { Method: null, Receiver: LocalReferenceExpression { Local: var local } } && Of(local) is { } receiver
            ? (local, receiver.Passing)
            : null;
    }

    public static IDisposable? Enter(Method method, Block body, IMistType? enclosing)
    {
        if(enclosing is not StructType owner || method is Constructor || method.Modifiers.IsStatic
            || method is { DeclaringType: null, DeclaringBlock: null } || ReceiverSpelling.Carries)
        {
            return null;
        }

        var localCalls = DirectBindings(body).Select(binding => binding.Local).ToHashSet();
        if(localCalls.Count == 0)
        {
            return null;
        }

        var passing = owner.IsReadonly || method.Modifiers.IsReadonly || ReceiverSpelling.IsReadonly ? "in" : "ref";
        current = new LocalReceiverLambdas(owner, passing, localCalls, current);
        return current;
    }

    internal static IEnumerable<LocalDeclarationStatement> DirectBindings(Block body)
    {
        var nodes = PurityJudge.ScopeNodes(body).ToList();
        var candidates = nodes.OfType<Block>().SelectMany(block => block.Statements.OfType<LocalDeclarationStatement>())
            .Concat(nodes.OfType<ForStatement>().Select(loop => loop.Initializer).OfType<LocalDeclarationStatement>())
            .Where(CapturesReceiver).ToList();
        if(candidates.Count == 0)
        {
            return [];
        }

        var calls = nodes.OfType<InvocationExpression>()
            .Where(call => call is { Method: null, Receiver: LocalReferenceExpression })
            .ToLookup(call => ((LocalReferenceExpression)call.Receiver).Local);
        var references = BodyWalker.DescendantsAndSelf(body).OfType<LocalReferenceExpression>().ToLookup(reference => reference.Local);

        // A direct call accounts for one reference. Any other use can observe the delegate or carry it into another body.
        return candidates.Where(binding => calls[binding.Local].Any() && calls[binding.Local].Count() == references[binding.Local].Count());
    }

    private static bool CapturesReceiver(LocalDeclarationStatement declaration)
    {
        return declaration is
        {
            Captures.Count: 0,
            Local: { IsRef: false, Type: IFunctionType function },
            Initializer: LambdaExpression { IsAsync: false, IsStatic: false, UnionCarrierDelegateType: null } lambda,
        }
            && TaskResult.Of(function.ReturnType) is null
            && (lambda.Body ?? (object?)lambda.Result) is { } body && ThisReach.Reaches(body)
            && !PurityJudge.ScopeNodes(body).Any(node => (node is LocalFunctionStatement || AsyncCallGraph.IsClosure(node)) && ThisReach.Reaches(node));
    }

    public void Dispose()
    {
        current = previous;
    }
}