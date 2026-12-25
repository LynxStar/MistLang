using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

var repo = Path.GetFullPath(args[0]);
var scratch = Path.Combine(repo, "TestResults/profile/instrumentation");
Directory.CreateDirectory(scratch);
var backup = Path.Combine(scratch, "backup");
var projects = new[]
{
    "Source/Mist/Mist.csproj", "Source/Mist.CLI/Mist.CLI.csproj", "Test/Mist.Tests/Mist.Tests.csproj",
    "Test/Mist.CLI.Tests/Mist.CLI.Tests.csproj", "Test/Mist.StormIntegration.Tests/Mist.StormIntegration.Tests.csproj",
    "Source/Storm.SourceGenerator/Test/Storm.SourceGenerator.Tests/Storm.SourceGenerator.Tests.csproj"
};
var selected = new HashSet<string>
{
    "Source/Mist/Driver/CompilerDriver.cs", "Source/Mist/Driver/StandardPipeline.cs",
    "Source/Mist/Driver/StdlibLoader.cs", "Source/Mist/Driver/StdlibParseCache.cs",
    "Source/Mist/Driver/DotnetProcess.cs", "Source/Mist/Driver/DotnetRestoreProcess.cs",
    "Source/Mist/Driver/SdkDiscovery.cs", "Source/Mist/Parsing/MistParser.cs", "Source/Mist/Lexing/MistLexer.cs",
    "Source/Mist/ProgramModel/Construction/ProgramModelBuilder.cs",
    "Source/Mist/ProgramAnalysis/ProgramAnalysisRunner.cs",
    "Source/Mist/ProgramAnalysis/AnalysisTimings.cs",
    "Source/Mist/Backends/CSharpTranspiler/CSharpCompilationDriver.cs",
    "Source/Mist/Backends/CSharpTranspiler/Emitter/CSharpEmitterV2.cs",
    "Source/Mist/Backends/CSharpTranspiler/AmbientProvider/AmbientTypeProviderV2.cs",
    "Source/Mist/Backends/CSharpTranspiler/AmbientProvider/AmbientTypeProviderV2Factory.cs"
};
var changed = new List<string>();
var sites = new List<object>();
var skipped = new List<object>();
void Save(string path)
{
    var destination = Path.Combine(backup, path);
    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
    File.Copy(Path.Combine(repo, path), destination, false);
    changed.Add(path);
}
foreach(var project in projects)
{
    var directory = Path.GetDirectoryName(project)!;
    var name = "M2459_" + Path.GetFileNameWithoutExtension(project).Replace('.', '_');
    var helper = Path.Combine(scratch, name + ".cs");
    File.WriteAllText(helper, File.ReadAllText(Path.Combine(repo, "tools/test-ledger/profile-probe/ProbeTemplate.cs")).Replace("PROFILE_NAMESPACE", name));
    var test = project.Contains("Test/");
    foreach(var fullPath in Directory.GetFiles(Path.Combine(repo, directory), "*.cs", SearchOption.AllDirectories))
    {
        var path = Path.GetRelativePath(repo, fullPath);
        if(path.Contains("/obj/") || path.Contains("/bin/") || path.Contains("/Generated/"))
        {
            continue;
        }

        if(!test && !selected.Contains(path))
        {
            continue;
        }

        var original = File.ReadAllText(fullPath);
        var root = CSharpSyntaxTree.ParseText(original, new CSharpParseOptions(LanguageVersion.Preview)).GetRoot();
        var rewriter = new Rewriter(path, name, test, sites, skipped);
        var rewritten = rewriter.Visit(root)!.ToFullString();
        if(rewritten != original)
        {
            Save(path);
            File.WriteAllText(fullPath, rewritten);
        }
    }

    Save(project);
    var xml = File.ReadAllText(Path.Combine(repo, project));
    File.WriteAllText(Path.Combine(repo, project), xml.Replace("</Project>", $"<ItemGroup><Compile Include=\"{helper}\" /></ItemGroup></Project>"));
}
File.WriteAllText(Path.Combine(scratch, "changed.json"), JsonSerializer.Serialize(changed));
File.WriteAllText(Path.Combine(scratch, "sites.json"), JsonSerializer.Serialize(new { sites, skipped }));
Console.WriteLine($"Instrumented {sites.Count} sites in {changed.Count} files; excluded {skipped.Count} declarations.");

sealed class Rewriter(string path, string space, bool test, List<object> sites, List<object> skipped) : CSharpSyntaxRewriter
{
    private string Label(SyntaxNode node, string name)
    {
        var type = string.Join(".", node.Ancestors().OfType<TypeDeclarationSyntax>().Reverse().Select(t => t.Identifier.Text));
        return path + ":" + (node.GetLocation().GetLineSpan().StartLinePosition.Line + 1) + ":" + type + "." + name;
    }

    private BlockSyntax Wrap(BlockSyntax body, SyntaxNode node, string name)
    {
        var label = Label(node, name);
        sites.Add(new { path, label, kind = node.Kind().ToString() });
        var statements = body.Statements.Insert(0, SyntaxFactory.ParseStatement(
            $"using var __mist2459 = global::{space}.Probe.Enter({JsonSerializer.Serialize(label)});"));
        var metric = (path, name) switch
        {
            ("Source/Mist/ProgramModel/Construction/ProgramModelBuilder.cs", "Build") =>
                "\"model-input\", compilation.HasStandardLibrary, compilation.Units.Length, compilation.Units.Count(u => u.IsStdlib)",
            ("Source/Mist/Lexing/MistLexer.cs", "Lex") => "\"lex-input\", System.IO.Path.GetFileName(source.Path), source.Contents.Length",
            ("Source/Mist/Parsing/MistParser.cs", "Parse") => "\"parse-input\", System.IO.Path.GetFileName(tokens.Source.Path), tokens.AllTokens.Length",
            ("Source/Mist/ProgramAnalysis/AnalysisTimings.cs", "Record") => "\"analyzer\", analyzer.GetType().Name, elapsed.Ticks",
            _ => null
        };
        if(metric is not null)
        {
            statements = statements.Insert(1, SyntaxFactory.ParseStatement($"global::{space}.Probe.Metric({metric});"));
        }

        return body.WithStatements(statements);
    }

    public override SyntaxNode? VisitClassDeclaration(ClassDeclarationSyntax node)
    {
        var rewritten = (ClassDeclarationSyntax)base.VisitClassDeclaration(node)!;
        var hasTests = node.Members.OfType<MethodDeclarationSyntax>().Any(m => m.AttributeLists.SelectMany(a => a.Attributes).Any(a =>
            new[] { "Fact", "Theory", "Property" }.Any(n => a.Name.ToString().EndsWith(n, StringComparison.Ordinal))));
        if(test && hasTests && node.ParameterList is null && !node.Modifiers.Any(SyntaxKind.PartialKeyword) && !node.Modifiers.Any(SyntaxKind.AbstractKeyword) &&
           !node.Modifiers.Any(SyntaxKind.StaticKeyword) && !node.Members.OfType<ConstructorDeclarationSyntax>().Any())
        {
            var constructor = SyntaxFactory.ConstructorDeclaration(node.Identifier)
                .WithModifiers(SyntaxFactory.TokenList(SyntaxFactory.Token(SyntaxKind.PublicKeyword)))
                .WithBody(Wrap(SyntaxFactory.Block(), node, "implicit-ctor"));
            rewritten = rewritten.AddMembers(constructor.NormalizeWhitespace().WithTrailingTrivia(SyntaxFactory.EndOfLine("\n")));
        }

        return rewritten;
    }

    public override SyntaxNode? VisitMethodDeclaration(MethodDeclarationSyntax node)
    {
        var name = node.Identifier.Text;
        if(name == "Dispose" && node.ParameterList.Parameters.Count == 0 && node.Body?.ToString().Contains("GC.SuppressFinalize", StringComparison.Ordinal) == true)
        {
            skipped.Add(new { path, label = Label(node, name), reason = "outer disposal pattern; inner Dispose(bool) is timed" });
            return node;
        }

        var isTest = node.AttributeLists.SelectMany(a => a.Attributes).Any(a =>
            new[] { "Fact", "Theory", "Property" }.Any(n => a.Name.ToString().EndsWith(n, StringComparison.Ordinal)));
        var choose = !test || isTest || path.Contains("/Helpers/") || path.Contains("Fixture") ||
            new[] { "Compile", "Build", "Parse", "Run", "Create", "Load", "Dispose", "Initialize" }.Any(n => name.StartsWith(n, StringComparison.Ordinal));
        if(!choose || node.Body is null)
        {
            skipped.Add(new { path, label = Label(node, name), reason = !choose ? "leaf helper" : "expression/abstract body" });
            return node;
        }

        var rewritten = (MethodDeclarationSyntax)base.VisitMethodDeclaration(node)!;
        return rewritten.WithBody(Wrap(rewritten.Body!, node, name));
    }

    public override SyntaxNode? VisitConstructorDeclaration(ConstructorDeclarationSyntax node)
    {
        return node.Body is null ? node : node.WithBody(Wrap(node.Body, node, ".ctor"));
    }

    public override SyntaxNode? VisitDestructorDeclaration(DestructorDeclarationSyntax node)
    {
        return node.Body is null ? node : node.WithBody(Wrap(node.Body, node, "finalize"));
    }

    public override SyntaxNode? VisitFieldDeclaration(FieldDeclarationSyntax node)
    {
        if(!test || node.Modifiers.Any(SyntaxKind.ConstKeyword) || node.Declaration.Type is RefTypeSyntax)
        {
            return node;
        }

        var variables = node.Declaration.Variables.Select(v =>
        {
            if(v.Initializer is null)
            {
                return v;
            }

            var label = Label(v, (node.Modifiers.Any(SyntaxKind.StaticKeyword) ? "static-init:" : "instance-init:") + v.Identifier.Text);
            sites.Add(new { path, label, kind = "FieldInitializer" });
            var value = v.Initializer.Value is InitializerExpressionSyntax ? $"new {node.Declaration.Type} {v.Initializer.Value}" : v.Initializer.Value.ToString();
            return v.WithInitializer(v.Initializer.WithValue(SyntaxFactory.ParseExpression(
                $"global::{space}.Probe.Init<{node.Declaration.Type}>({JsonSerializer.Serialize(label)}, () => {value})")));
        });
        return node.WithDeclaration(node.Declaration.WithVariables(SyntaxFactory.SeparatedList(variables)));
    }

    public override SyntaxNode? VisitPropertyDeclaration(PropertyDeclarationSyntax node)
    {
        if(!test || node.Initializer is null || node.Type is RefTypeSyntax)
        {
            return node;
        }

        var label = Label(node, (node.Modifiers.Any(SyntaxKind.StaticKeyword) ? "static-init:" : "instance-init:") + node.Identifier.Text);
        sites.Add(new { path, label, kind = "PropertyInitializer" });
        return node.WithInitializer(node.Initializer.WithValue(SyntaxFactory.ParseExpression(
            $"global::{space}.Probe.Init<{node.Type}>({JsonSerializer.Serialize(label)}, () => {node.Initializer.Value})")));
    }

    public override SyntaxNode? VisitInvocationExpression(InvocationExpressionSyntax node)
    {
        if(node.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "Start" } member)
        {
            var receiver = member.Expression.ToString();
            var label = Label(node, "process-start");
            if(receiver == "Process" || receiver == "System.Diagnostics.Process")
            {
                sites.Add(new { path, label, kind = "ProcessStart" });
                return SyntaxFactory.ParseExpression($"global::{space}.Probe.Spawn({JsonSerializer.Serialize(label)}, () => {node})").WithTriviaFrom(node);
            }

            if(receiver == "process" && node.ArgumentList.Arguments.Count == 0)
            {
                sites.Add(new { path, label, kind = "ProcessStart" });
                return SyntaxFactory.ParseExpression($"global::{space}.Probe.Spawn({JsonSerializer.Serialize(label)}, process)").WithTriviaFrom(node);
            }
        }

        return base.VisitInvocationExpression(node);
    }

    public override SyntaxNode? VisitReturnStatement(ReturnStatementSyntax node)
    {
        if(path.EndsWith("/StdlibParseCache.cs", StringComparison.Ordinal) &&
           node.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault()?.Identifier.Text == "TryGet" && node.Expression is not null)
        {
            return node.WithExpression(SyntaxFactory.ParseExpression($"global::{space}.Probe.Observe(\"stdlib-cache-hit\", {node.Expression})"));
        }

        return base.VisitReturnStatement(node);
    }
}
