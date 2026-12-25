#!/usr/bin/env python3
"""Reversible owner-branch observer; source bytes and concurrent edits are guarded."""
import argparse, hashlib, json, os, subprocess
from pathlib import Path
BUNDLE = Path(__file__).resolve().parent
REPO = BUNDLE.parents[3]
DRIVER = 'Source/Mist/Backends/CSharpTranspiler/CSharpCompilationDriver.cs'
PROJECT = 'Source/Mist/Mist.csproj'
def sha(data): return hashlib.sha256(data).hexdigest()
def apply(scratch):
    changes=[]
    for relative in (DRIVER, PROJECT):
        path=REPO/relative; original=path.read_bytes(); text=original.decode('utf-8-sig')
        backup=scratch/'backup'/relative; backup.parent.mkdir(parents=True,exist_ok=True); backup.open('xb').write(original)
        def replace(old,new):
            nonlocal text
            assert text.count(old)==1,(relative,old,text.count(old)); text=text.replace(old,new)
        if relative==PROJECT:
            replace('</Project>',f'<ItemGroup><Compile Include="{os.path.relpath(BUNDLE / "BranchProbe.cs",path.parent)}" /></ItemGroup></Project>')
        else:
            replace('        var runtimeDir = GetRuntimeDirectory();','        MistBranchProbe.Record(0, "core-build", new { });\n        var runtimeDir = GetRuntimeDirectory();')
            replace('        if(!Directory.Exists(binDirectory))', '''        using var ownershipProbe = MistBranchProbe.Begin(projectDirectory, binDirectory, new {
            projectName, emittedFileCount, mainTypeName, outputType = outputType.ToString(),
            additionalReferencePaths = additionalReferencePaths.IsDefault ? [] : additionalReferencePaths,
            externalAssemblies = externalAssemblies.IsDefault ? [] : externalAssemblies,
            composedProjects = composedProjects.IsDefault ? [] : composedProjects,
            declarationOrigins, frameworkReferences = frameworkReferences.IsDefault ? [] : frameworkReferences,
            runtimeIdentifiers = runtimeIdentifiers.IsDefault ? [] : runtimeIdentifiers,
            runtimeAssets = runtimeAssets.IsDefault ? [] : runtimeAssets });
        if(!Directory.Exists(binDirectory))''')
            replace('        if(plan.Failed)', '        ownershipProbe.Mark("plan", new { plan.Failed, plan.Paths, plan.Facades });\n        if(plan.Failed)')
            replace('        if(csFiles.Length == 0)', '        ownershipProbe.Mark("sources", new { files = csFiles.Select(path => MistBranchProbe.FileIdentity(path, true)).ToArray() });\n        if(csFiles.Length == 0)')
            replace('        var roslynOutputKind', '        ownershipProbe.Mark("syntax", new { count = syntaxTrees.Count, trees = syntaxTrees.Select(tree => new { identity = MistBranchProbe.ObjectIdentity(tree), tree.FilePath, language = tree.Options.Language, options = ((CSharpParseOptions)tree.Options).LanguageVersion.ToString() }).ToArray() });\n        var roslynOutputKind')
            replace('        var facades = Facades', '        ownershipProbe.Mark("compilation", new { compilation.AssemblyName, options = new { compilation.Options.OutputKind, compilation.Options.OptimizationLevel, compilation.Options.NullableContextOptions, compilation.Options.Deterministic, compilation.Options.MainTypeName }, core = MistBranchProbe.References(CoreReferences), references = MistBranchProbe.References(compilation.References) });\n        var facades = Facades')
            replace('        var outputPath = Path.Combine', '        ownershipProbe.Mark("facades", new { names = facades.Select(facade => facade.Name).ToArray() });\n        var outputPath = Path.Combine')
            replace('        var native = result.Diagnostics', '        ownershipProbe.Mark("emit", new { result.Success, diagnostics = result.Diagnostics.Select(diagnostic => new { diagnostic.Id, severity = diagnostic.Severity.ToString(), message = diagnostic.GetMessage() }).ToArray() });\n        var native = result.Diagnostics')
            replace('                File.Delete(outputPath);', '                File.Delete(outputPath);\n                ownershipProbe.Mark("cleanup", new { path = outputPath, exists = File.Exists(outputPath) });')
            replace('        var deployment = RuntimeAssetDeployment.Plan', '        ownershipProbe.Mark("runtimeconfig", MistBranchProbe.FileIdentity(runtimeConfigPath, true));\n        var deployment = RuntimeAssetDeployment.Plan')
            replace('    private static void Deploy(ImmutableArray<FileCopy> copies)', '    private static void Deploy(ImmutableArray<FileCopy> copies, MistBranchProbe.Scope ownershipProbe)')
            replace('        Deploy(deployment.Copies);', '        ownershipProbe.Mark("deployment", new { deployment.RuntimeAssetsDeployed, copies = deployment.Copies.Select(copy => new { copy.Source, copy.Destination, source = MistBranchProbe.FileIdentity(copy.Source) }).ToArray() });\n        Deploy(deployment.Copies, ownershipProbe);')
            replace('            File.WriteAllBytes(Path.Combine(binDirectory, $"{facade.Name}.dll"), facade.Image.AsSpan());', '            File.WriteAllBytes(Path.Combine(binDirectory, $"{facade.Name}.dll"), facade.Image.AsSpan());\n            ownershipProbe.Mark("facade-write", new { facade.Name });')
            replace('                File.Copy(copy.Source, copy.Destination, overwrite: true);', '                File.Copy(copy.Source, copy.Destination, overwrite: true);\n                ownershipProbe.Mark("copy-success", new { copy.Source, copy.Destination });')
            replace('            catch(Exception exception) when(exception is IOException or UnauthorizedAccessException)\n            {\n            }', '            catch(Exception exception) when(exception is IOException or UnauthorizedAccessException)\n            {\n                ownershipProbe.Mark("copy-refusal", new { copy.Source, copy.Destination, exception = exception.GetType().Name });\n            }')
        patched=(b'\xef\xbb\xbf' if original.startswith(b'\xef\xbb\xbf') else b'')+text.encode(); path.write_bytes(patched)
        changes.append(dict(path=relative,original=sha(original),patched=sha(patched)))
    (scratch/'patch.json').write_text(json.dumps(changes,indent=2))
    (scratch/'patch.diff').write_bytes(subprocess.check_output(['git','diff','--',DRIVER,PROJECT],cwd=REPO))
def restore(scratch):
    for row in json.loads((scratch/'patch.json').read_text()):
        path=REPO/row['path']; assert sha(path.read_bytes())==row['patched'],'Concurrent edit: refuse restore'
        path.write_bytes((scratch/'backup'/row['path']).read_bytes()); assert sha(path.read_bytes())==row['original']
if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('mode',choices=['apply','restore']);p.add_argument('scratch',type=Path);a=p.parse_args();a.scratch.mkdir(parents=True,exist_ok=True)
    (apply if a.mode=='apply' else restore)(a.scratch)
