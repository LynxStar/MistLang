using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;
using CompilationUnit = Mist.ProgramModel.Model.CompilationUnit;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed partial class CSharpEmitterV2
{
    /// <summary>
    /// The directives the Mist source wrote, the manifest's global usings included, because they are
    /// what an extension method or a bare ambient name in the body still binds through -- less those
    /// <see cref="UsingSelection"/> finds C# has no namespace for. Nothing is added: a directive the
    /// source did not write could make one of the program's own names ambiguous, so a name the emitter
    /// supplies is shortened only as far as these directives allow (<see cref="TypeNames"/>). A copy held outside its
    /// declaration's file brings the directives its body was written under.
    /// </summary>
    private void EmitUsings(CompilationUnit unit, IAssembly assembly, UsingSelection usings, CSharpWriter writer)
    {
        var held = UnionSpecialization.InheritedInto(unit);
        var blocks = UnionSpecialization.BlocksHeldIn(unit);
        var sources = held.Count + blocks.Count == 0 ? []
            : programModel.Assemblies.SelectMany(from => from.CompilationUnits.Where(source => source.Types.Any(held.Contains) || source.Extensions.Exists(blocks.Contains))
                .Select(source => usings.Directives(source, from)));
        foreach(var ns in sources.Append(usings.Directives(unit, assembly)).SelectMany(directives => directives).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            writer.WriteLine($"using {IdentifierSpelling.Qualified(ns)};");
        }

        writer.WriteBlankLine();
    }

    private void EmitTopLevelStatements(CompilationUnit unit, UsingSelection usings, CSharpWriter writer)
    {
        var declared = usings.StatementImports(unit);

        foreach(var name in declared)
        {
            writer.WriteLine($"using {IdentifierSpelling.Qualified(name)};");
        }

        if(declared.Count > 0)
        {
            writer.WriteBlankLine();
        }

        if(unit.TopLevelMethod?.Body is not null)
        {
            BodyEmitter.EmitAwaitingBlock(unit.TopLevelMethod.Body, [], writer, diagnostics);
        }
    }

    /// <summary>
    /// The file-scoped namespace form can be written ONCE and must precede every other member, so it
    /// serves exactly the file that declares one namespace and no top-level statements. Anything else
    /// needs blocks: a second namespace has nowhere to go, and statements already emitted are members
    /// the file-scoped form may not follow.
    /// </summary>
    private void EmitFileTypes(
        List<DeclaredType> types,
        List<ExtensionBlock> blocks,
        bool hasTopLevelStatements,
        ConstraintClosureMap closures,
        CSharpWriter writer)
    {
        var namespaces = types.Select(type => type.NamespaceName)
            .Concat(blocks.Select(block => block.NamespaceName))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if(namespaces.Count == 1 && !hasTopLevelStatements)
        {
            writer.WriteLine($"namespace {IdentifierSpelling.Qualified(namespaces[0])};");
            writer.WriteBlankLine();
            EmitDeclarations(types, blocks, closures, writer);
            return;
        }

        var first = true;
        foreach(var namespaceName in namespaces)
        {
            if(!first)
            {
                writer.WriteBlankLine();
            }

            first = false;
            writer.WriteLine($"namespace {IdentifierSpelling.Qualified(namespaceName)}");
            using(writer.Block())
            {
                EmitDeclarations(
                    types.Where(type => type.NamespaceName == namespaceName).ToList(),
                    blocks.Where(block => block.NamespaceName == namespaceName).ToList(),
                    closures,
                    writer);
            }
        }
    }

    private void EmitDeclarations(
        IEnumerable<DeclaredType> types,
        IEnumerable<ExtensionBlock> blocks,
        ConstraintClosureMap closures,
        CSharpWriter writer)
    {
        var anyEmitted = false;
        foreach(var type in types)
        {
            TypeEmitter.Emit(type, closures, variadicUses, writer, diagnostics, ref anyEmitted, nestedWidths);
        }

        foreach(var block in blocks)
        {
            ExtensionBlockEmitter.Emit(block, writer, diagnostics, ref anyEmitted, variadicUses);
        }
    }

    private static string DeriveOutputFileName(CompilationUnit unit)
    {
        return $"{Path.GetFileNameWithoutExtension(unit.SourcePath)}.cs";
    }
}