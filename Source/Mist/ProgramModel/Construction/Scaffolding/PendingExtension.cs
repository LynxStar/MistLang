using Mist.Generated;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Scaffolding;

/// <param name="DeclaringScope">
/// The scope the block was written in: the namespace level for its file's top level, or a block
/// namespace's level. The extension's own scope is parented to this.
/// </param>
internal sealed record PendingExtension(ExtensionBlockDeclarationNode Ast, Scope DeclaringScope, string NamespaceName)
{
    /// <summary>
    /// Assigned after the type walk that stashes the block, because the unit is built from that walk's
    /// result. <see cref="ExtensionBuilder"/> adds the block to the unit's
    /// <see cref="CompilationUnit.Extensions"/>, where the analyzers and the emitter find it.
    /// </summary>
    public CompilationUnit? Unit { get; set; }

    public MistAssembly? Assembly { get; set; }
}