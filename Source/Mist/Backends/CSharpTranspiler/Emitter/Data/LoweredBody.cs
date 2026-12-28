using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Storm.Runtime;

namespace Mist.Backends.CSharpTranspiler.Emitter.Data;

internal sealed record BodyReferences(
    ImmutableArray<(IMistType Type, SyntaxNode? Site)> TypeUses,
    ImmutableArray<(MethodKey Target, SyntaxNode? Site)> CallUses,
    ImmutableArray<Field> Fields)
{
    public IEnumerable<IMistType> Types => TypeUses.Select(use => use.Type);

    public IEnumerable<MethodKey> Calls => CallUses.Select(use => use.Target);
}

internal sealed class LoweredBody(object origin, IReadOnlyList<LoweredLocal> parameters, LoweredLocal? self, LoweredBlock block, BodyReferences references)
{
    public BodyReferences References { get; } = references;

    public object Origin { get; } = origin;

    public IReadOnlyList<LoweredLocal> Parameters { get; } = parameters;

    public LoweredLocal? Self { get; } = self;

    public LoweredBlock Block { get; } = block;
}

internal enum LoweredLocalKind
{
    Self,
    Parameter,
    ValueParameter,

    Declared,
    Counter,
    Temporary,
    OwnershipFlag,
}

internal sealed class LoweredLocal(string name, IMistType type, LoweredLocalKind kind, object? origin)
{
    public string Name { get; } = name;

    public IMistType Type { get; } = type;

    public LoweredLocalKind Kind { get; } = kind;

    public object? Origin { get; } = origin;

    public IAssignmentStorage? Assignment { get; init; }

    public bool PatternBinding { get; init; }

    public bool Scoped { get; init; }

    public ArgumentPassing Passing { get; init; }

    public bool IsTemporary => Kind is LoweredLocalKind.Temporary or LoweredLocalKind.OwnershipFlag;
}