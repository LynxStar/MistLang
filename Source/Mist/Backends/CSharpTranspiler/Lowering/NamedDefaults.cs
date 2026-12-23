using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The defaults the program calls by name on a struct. A struct whose <c>with</c> block maps a default needs a copy of it
/// only for such a call, and C# may refuse the copy: in a ref struct, <c>this</c> does not convert to the abstract. A call
/// on <c>this</c> counts for each struct that takes the body from its base struct; a call on a value counts for the value's
/// own struct alone. The bodies are read at the first question, which few programs ask.
/// </summary>
internal static class NamedDefaults
{
    [ThreadStatic]
    private static Lazy<HashSet<(StructType Receiver, Method Default, bool OnSelf)>>? called;

    public static IDisposable Enter(IEnumerable<SourceRoot> bodies)
    {
        var enclosing = called;
        called = new(() => [.. bodies.SelectMany(body => BodyWalker.DescendantsAndSelf(body.Root).Select(node => Named(node, body.Owner)).OfType<(StructType, Method, bool)>())]);
        return new CalledScope(enclosing);
    }

    public static bool Includes(StructType receiver, Method member)
    {
        return called is { } known && (known.Value.Contains((receiver, member, false))
            || ConformanceAnalyzer.ReceiverChain(receiver).Any(link => link.Type is StructType type && known.Value.Contains((type, member, true))));
    }

    public static (Method Method, Expression? Receiver, IMistType? Selected)? Call(object node)
    {
        return node switch
        {
            MethodReferenceExpression bare => (bare.Method, null, bare.DefaultClosing),
            FunctionReferenceExpression group => (group.Method, group.Receiver, group.DefaultClosing),
            InvocationExpression { Method: { } method, Receiver: MemberAccessExpression access } call => (method, access.Receiver, call.DefaultClosing),
            _ => null,
        };
    }

    private static (StructType, Method, bool)? Named(object node, MistType? owner)
    {
        if(Call(node) is not { Selected: null } call || (call.Method.SourceDeclaration ?? call.Method) is not { Body: not null, DeclaringType: AbstractType } member)
        {
            return null;
        }

        var held = call.Receiver?.Type ?? owner;
        var concrete = held is null ? null : DefaultSlots.ConcreteReceiver(held);
        return ((concrete as ConstructedType)?.Definition ?? concrete) is StructType receiver ? (receiver, member, QualifiedCall.OnSelf(call.Receiver)) : null;
    }

    private sealed class CalledScope(Lazy<HashSet<(StructType, Method, bool)>>? enclosing) : IDisposable
    {
        public void Dispose()
        {
            called = enclosing;
        }
    }
}