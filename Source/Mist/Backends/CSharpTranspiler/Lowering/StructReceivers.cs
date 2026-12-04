using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class StructReceivers
{
    [ThreadStatic]
    private static Signatures? stipulated;

    public static bool ByLocation(Method method)
    {
        var declaration = method.SourceDeclaration ?? method;
        return !declaration.Modifiers.IsStatic
            && declaration.DeclaringBlock?.Receiver is { Type: var type }
            && OwnedTypes.IsValue(Requirement.Unrefined(type))
            && OwnedTypes.IsOwnedType(type, FlowGraphs.Shared.Clones)
            && Level(declaration) == ThisTier.Borrowed;
    }

    public static ThisTier Level(Method method)
    {
        return (stipulated ?? FlowGraphs.Shared.Check()?.Signatures)?.Of(method).Level ?? ThisTier.None;
    }

    public static string? LocalPassing(Method? function, IMistType? enclosing)
    {
        if(function is null || !AsyncPromotion.TakesReceiver(function, enclosing))
        {
            return null;
        }

        return enclosing is StructType { IsReadonly: true } || Level(function) < ThisTier.Borrowed ? "in" : "ref";
    }

    public static IDisposable Enter(Signatures signatures)
    {
        var scope = new Scope(stipulated);
        stipulated = signatures;
        return scope;
    }

    private sealed class Scope(Signatures? outer) : IDisposable
    {
        public void Dispose()
        {
            stipulated = outer;
        }
    }
}