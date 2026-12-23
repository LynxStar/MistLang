using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The overloads a body reaches on itself that C# would choose again where a derived struct absorbs the body: the struct,
/// or one between it and the body's writer, declares another of the same name and parameter count, which C# weighs beside
/// the one the body chose. Struct inheritance overrides nothing, so the body keeps its choice.
/// </summary>
internal static class AbsorbedOverloads
{
    public static IEnumerable<Method> Rechosen(StructType derived)
    {
        var chain = ConformanceAnalyzer.ReceiverChain(derived).Select(link => link.Type).ToList();
        var inherited = chain.Skip(1).SelectMany(type => type.MethodsList).Where(IsOverload).Select(method => method.Name).ToHashSet(StringComparer.Ordinal);
        var nearer = new List<Method>();
        var rechosen = new HashSet<Method>(ReferenceEqualityComparer.Instance);

        foreach(var type in chain)
        {
            if(nearer.Count > 0)
            {
                rechosen.UnionWith(SourceBodies.OfMembers(type).SelectMany(body => BodyWalker.DescendantsAndSelf(body.Root))
                    .Select(CalledOnSelf).OfType<Method>().Where(method => method.DeclaringType is StructType && IsOverload(method)
                        && nearer.Exists(rival => Rivals(rival, method)) && !NativeSlotFills.Fills(method)));
            }

            nearer.AddRange(type.MethodsList.Where(IsOverload).Concat(ReferenceEquals(type, derived) ? PublicDefaults(derived) : [])
                .Where(method => inherited.Contains(method.Name)));
        }

        return rechosen;
    }

    public static bool Rechooses(Indexer selected, StructType? writer, IMistType? receiver)
    {
        return writer is not null && receiver is StructType { BaseType: not null } derived && ConformanceAnalyzer.ReceiverChain(derived)
            .Select(link => link.Type).TakeWhile(type => !ReferenceEquals(type, writer))
            .Any(type => type.IndexersList.Exists(indexer => HiddenBaseCall.SharesCount(indexer.ParametersList, selected.ParametersList)));
    }

    public static bool Rivals(Method rival, Method chosen)
    {
        return IsOverload(rival) && rival.Name == chosen.Name && !ReferenceEquals(rival, chosen) && HiddenBaseCall.SharesCount(rival.ParametersList, chosen.ParametersList);
    }

    private static IEnumerable<Method> PublicDefaults(StructType derived)
    {
        return derived.BaseAbstractTypes.Count == 0 ? []
            : DefaultMemberDuplication.For(derived, derived.MethodsList).Where(KeptDefaults.IsPublic).Select(entry => entry.Method);
    }

    private static Method? CalledOnSelf(object node)
    {
        var (called, receiver) = node switch
        {
            MethodReferenceExpression bare => (bare.Method, null),
            FunctionReferenceExpression group => (group.Method, group.Receiver),
            InvocationExpression { Method: { } method, Receiver: MemberAccessExpression access } => (method, access.Receiver),
            _ => (null, null),
        };

        return called is not null && (QualifiedCall.OnSelf(receiver) || (called.Modifiers.IsStatic && receiver is TypeReferenceExpression))
            ? called.SourceDeclaration ?? called : null;
    }

    private static bool IsOverload(Method method)
    {
        return method is { ImplementedClosing: null, Modifiers.IsIntrinsic: false } and not Constructor;
    }
}