using System.Collections.Immutable;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.ProgramModel.Model;

namespace Mist.Backends.CSharpTranspiler.Staged.Data;

internal sealed record ClosedMember(ClosedSignature Signature, LoweredBody Body);

internal sealed record ClosedField(Field Declaration, IMistType Type, MethodKey? Initializer, TypeParameter? Slot = null);

internal sealed record SignatureOnly(ClosedSignature Signature, MethodKey? Initializer);

internal sealed record ClosedType(IMistType Type, MemberType Declaration, MemberTable Table,
    ImmutableArray<ClosedMember> Members, ImmutableArray<SignatureOnly> Signatures)
{
    public ImmutableHashSet<Method> Overrides { get; init; } = [];

    public ImmutableArray<ClosedField> Fields => Table.Fields;
}

internal sealed record ClosedProgram(
    MethodKey? Entry,
    ImmutableArray<ClosedType> Declarations,
    ImmutableArray<IMistType> Types,
    ImmutableArray<ClosedSignature> Supplied);