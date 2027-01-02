using Mist.Generated;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Types;

/// <summary>
/// One instance is created per compilation and reused across all files.
/// </summary>
internal sealed partial class TypeBuilder
{
    private readonly BuilderContext context;
    private readonly TopLevelPrograms programs = new();

    public TypeBuilder(BuilderContext context)
    {
        this.context = context;
    }

    /// <param name="fileScope">
    /// The file's scope. Top-level types are published on it by simple name, which is what makes
    /// them -- and only them -- nameable from the namespace blocks written in the same file.
    /// </param>
    public TypeBuilderResult Build(FileScope fileScope, string fileNamespace, CompilationUnitNode ast, MistAssembly assembly)
    {
        var site = new Site(context, fileScope, assembly);
        var file = new Level(fileScope, "");
        var own = site.Enter(file, fileNamespace);

        TypeRegistration.Run(ast, file, own, site);
        var entry = programs.Synthesize(ast, own, site);

        return new TypeBuilderResult([.. site.Types], (Method?)entry);
    }
}