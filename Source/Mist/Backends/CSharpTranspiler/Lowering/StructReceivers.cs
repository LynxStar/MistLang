using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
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
        return ExtensionReceivers.BorrowedLocation(method, FlowGraphs.Shared.Clones, Level) is { } type
            && SlotBases.Answered(type) is null;
    }

    public static bool ByLocation(Property property)
    {
        return property.Getter is not null && ByLocation(new ExtensionGetter(property, property.Type) { DeclaringBlock = property.DeclaringBlock });
    }

    public static ThisTier Level(Method method)
    {
        return Signature(method).Level;
    }

    public static bool KeepsReceiver(object member)
    {
        return member switch
        {
            Method method => KeepsReceiver(Signature(method), method.SourceDeclaration ?? method),
            Property property => KeepsReceiver(OfGetter(property), property.Modifiers, property.DeclaringType),
            Indexer indexer => KeepsReceiver(OfGetter(indexer), indexer.Modifiers, indexer.DeclaringType),
            _ => false,
        };
    }

    private static bool KeepsReceiver(MemberSignature signature, Method declared)
    {
        return KeepsReceiver(signature, declared.Modifiers, declared.DeclaringType);
    }

    private static bool KeepsReceiver(MemberSignature signature, MemberModifiers modifiers, MemberType? declaring)
    {
        return signature.Readonly || signature.Level is ThisTier.ReadonlyRef or ThisTier.Frozen
            || modifiers.IsReadonly || declaring is { Modifiers.IsReadonly: true };
    }

    public static (MemberType? Declaring, ThisTier Level)? Held(object member)
    {
        return member switch
        {
            Method { Modifiers.IsStatic: false } method => ((method.SourceDeclaration ?? method).DeclaringType, Level(method)),
            Property { Modifiers.IsStatic: false } property => (property.DeclaringType, GetterLevel(property)),
            Indexer indexer => (indexer.DeclaringType, GetterLevel(indexer)),
            _ => null,
        };
    }

    public static ThisTier GetterLevel(object member)
    {
        return OfGetter(member).Level;
    }

    private static MemberSignature OfGetter(object member)
    {
        return Known?.OfGetter(member) ?? MemberSignature.Nothing;
    }

    private static Signatures? Known => stipulated ?? FlowGraphs.Shared.Check()?.Signatures;

    private static MemberSignature Signature(Method method)
    {
        return (method is ExtensionGetter getter ? Known?.OfGetter(getter.Property) : Known?.Of(method)) ?? MemberSignature.Nothing;
    }

    public static string? LocalPassing(Method? function, IMistType? enclosing)
    {
        if(ReceiverSpelling.HasCell || function is null || !AsyncPromotion.TakesReceiver(function, enclosing))
        {
            return null;
        }

        if(BodyEmitter.AccessorReceiverPassing is { } accessorPassing)
        {
            return accessorPassing;
        }

        var signature = Signature(function);
        var readonlyReceiver = signature.Level == ThisTier.None ? signature.Readonly : signature.Level < ThisTier.Borrowed;
        return enclosing is StructType { IsReadonly: true } || readonlyReceiver ? "in" : "ref";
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