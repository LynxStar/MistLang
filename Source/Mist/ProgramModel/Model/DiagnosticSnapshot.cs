using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Model;

internal static class DiagnosticSnapshot
{
    private static Facts Adapter { get; } = new();

    public static TypeValue Type(IMistType type)
    {
        return new TypeValue(SnapshotIdentity.Of(type, Adapter), SnapshotSpelling.Of(type, supplied: null, TypeReading.Instance));
    }

    public static TypeValue QualifiedType(IMistType type, string? writtenArguments)
    {
        return new TypeValue(SnapshotIdentity.Of(type, Adapter), SnapshotSpelling.Qualified(type, writtenArguments, TypeReading.Instance));
    }

    /// <summary>
    /// A type that holds a <see cref="CapturedValue"/>, or that is or holds the type of a slot read
    /// (<see cref="TypeDisplay.HoldsSlotRead"/>), is spelled by <see cref="TypeDisplay"/> whatever
    /// spelling the caller chose: a structural name interpolates the capture's own, which carries a
    /// position no reader wrote, and a slot read is a value whose type a program sees as the slot's domain.
    /// </summary>
    public static TypeValue Type(IMistType type, string spelling)
    {
        return new TypeValue(SnapshotIdentity.Of(type, Adapter), SnapshotSpelling.Of(type, spelling, TypeReading.Instance));
    }

    public static SymbolValue Symbol(IOverload member, string spelling)
    {
        var identity = member is Method method
            ? SnapshotIdentity.Method(method, Adapter)
            : SnapshotIdentity.Indexer((Indexer)member, member.DeclaringType, Adapter);
        return new SymbolValue(identity, spelling);
    }

    public static SymbolValue Symbol(Field member, string spelling)
    {
        return new SymbolValue(SnapshotIdentity.Field(member, member.DeclaringType, Adapter), spelling);
    }

    public static SymbolValue Symbol(Property member, string spelling)
    {
        return new SymbolValue(SnapshotIdentity.Property(member, member.DeclaringType, Adapter), spelling);
    }

    private sealed class Facts : ISnapshotFacts
    {
        public ITypeParameter? PackOf(ITypeParameter parameter)
        {
            return (parameter as PackElementType)?.Pack;
        }

        public IMethod? MethodOf(ITypeParameter parameter)
        {
            return ((TypeParameter)parameter).DeclaringMethod;
        }

        public IMistType? OwnerOf(IMethod method)
        {
            return ((Method)method).DeclaringType;
        }
    }
}