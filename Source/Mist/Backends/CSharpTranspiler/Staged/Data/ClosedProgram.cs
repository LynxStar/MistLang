using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Data;

internal sealed record ClosedMember(ClosedSignature Signature, LoweredBody Body);

internal sealed record ClosedField(Field Declaration, IMistType Type, MethodKey? Initializer, TypeParameter? Slot = null);

internal sealed record SignatureOnly(ClosedSignature Signature, MethodKey? Initializer);

internal sealed record ClosedType(IMistType Type, DeclaredType Declaration, MemberTable Table,
    ImmutableArray<ClosedMember> Members, ImmutableArray<SignatureOnly> Signatures)
{
    public bool IsView { get; init; }

    public ImmutableArray<ClosedType> Views { get; init; } = [];

    public EnumDefinition? Enumeration { get; init; }

    public ImmutableHashSet<object> Overrides { get; init; } = [];

    public ImmutableArray<ClosedField> Fields => Table.Fields;
}

internal sealed record ClosedProgram(
    MethodKey? Entry,
    ImmutableArray<ClosedType> Declarations,
    ImmutableArray<IMistType> Types,
    ImmutableArray<ClosedSignature> Supplied);