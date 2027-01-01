using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Data;

internal sealed class ReachOrder<T>(IEqualityComparer<T>? comparer = null)
{
    private readonly HashSet<T> seen = new(comparer);
    private readonly List<T> items = [];

    public IReadOnlyList<T> Items => items;

    public bool Contains(T value)
    {
        return seen.Contains(value);
    }

    public bool Add(T value)
    {
        if(!seen.Add(value))
        {
            return false;
        }

        items.Add(value);
        return true;
    }
}

internal sealed record ClosedMember(ClosedSignature Signature, LoweredBody Body);

internal sealed record ClosedField(Field Declaration, IMistType Type, MethodKey? Initializer, TypeParameter? Slot = null);

internal sealed record SignatureOnly(ClosedSignature Signature, MethodKey? Initializer);

internal sealed record ClosedType(IMistType Type, DeclaredType Declaration, MemberTable Table,
    ImmutableArray<ClosedMember> Members, ImmutableArray<SignatureOnly> Signatures)
{
    public IMistType? Enclosing => (Type as ConstructedType)?.Enclosing ?? Declaration.DeclaringType;

    public bool Companion { get; init; }

    public bool IsView { get; init; }

    public bool InstantiatedView { get; init; }

    public IEnumerable<SignatureOnly> Bodyless => InstantiatedView
        ? Signatures.Where(slot => slot.Signature.Key.Declaration is MemberBody { Automatic: true }) : Signatures;

    public ImmutableArray<ClosedType> Views { get; init; } = [];

    public EnumDefinition? Enumeration { get; init; }

    public ImmutableDictionary<object, object> Overrides { get; init; } = ImmutableDictionary<object, object>.Empty;

    public ImmutableArray<ClosedField> Fields => Table.Fields;
}

internal sealed record ClosedProgram(
    MethodKey? Entry,
    ImmutableArray<ClosedType> Declarations,
    ImmutableArray<IMistType> Types,
    ImmutableArray<ClosedSignature> Supplied);