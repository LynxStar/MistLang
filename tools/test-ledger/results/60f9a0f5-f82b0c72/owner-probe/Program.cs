using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

// usage: OwnerProbe <repo> <index|apply> <scratch-dir> [skip-file]
// index writes sites.json only. apply also rewrites the four test projects, keeping a backup of
// every file it changes. skip-file lists site keys (path|type|member) that are left untouched.
var repo = Path.GetFullPath(args[0]);
var apply = args[1] == "apply";
var scratch = Path.GetFullPath(args[2]);
var skips = args.Length > 3 ? File.ReadAllLines(args[3]).Where(l => l.Length > 0 && l[0] != '#').ToHashSet() : new HashSet<string>();
Directory.CreateDirectory(scratch);
var backup = Path.Combine(scratch, "backup");
var projects = new[]
{
    "Test/Mist.Tests/Mist.Tests.csproj", "Test/Mist.CLI.Tests/Mist.CLI.Tests.csproj",
    "Test/Mist.StormIntegration.Tests/Mist.StormIntegration.Tests.csproj",
    "Source/Storm.SourceGenerator/Test/Storm.SourceGenerator.Tests/Storm.SourceGenerator.Tests.csproj"
};
var changed = new List<string>();
var sites = new List<Site>();
var template = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "OwnerTemplate.cs"));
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
    var name = Path.GetFileNameWithoutExtension(project);
    var space = "M3043_" + name.Replace('.', '_');
    var next = 5;
    foreach(var (id, member) in new[] { "empty", "object", "nested-outer", "nested-inner", "init-byte100" }.Index())
    {
        sites.Add(new Site(name, id, "Control", "control:" + member, "", 0, "", member, true));
    }

    foreach(var fullPath in Directory.GetFiles(Path.Combine(repo, directory), "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
    {
        var path = Path.GetRelativePath(repo, fullPath);
        if(path.Contains("/obj/") || path.Contains("/bin/") || path.Contains("/Generated/"))
        {
            continue;
        }

        var original = File.ReadAllText(fullPath);
        var root = CSharpSyntaxTree.ParseText(original, new CSharpParseOptions(LanguageVersion.Preview)).GetRoot();
        var rewriter = new Rewriter(path, name, space, sites, skips, () => next++);
        var rewritten = rewriter.Visit(root)!.ToFullString();
        if(apply && rewritten != original)
        {
            Save(path);
            File.WriteAllText(fullPath, rewritten);
        }
    }

    if(apply)
    {
        var helper = Path.Combine(scratch, space + ".cs");
        File.WriteAllText(helper, template.Replace("OWNER_NAMESPACE", space).Replace("OWNER_SITE_COUNT", next.ToString()).Replace("OWNER_ASSEMBLY", name));
        Save(project);
        var xml = File.ReadAllText(Path.Combine(repo, project));
        File.WriteAllText(Path.Combine(repo, project), xml.Replace("</Project>", $"<ItemGroup><Compile Include=\"{helper}\" /></ItemGroup></Project>"));
    }
}

if(apply)
{
    File.WriteAllText(Path.Combine(scratch, "changed.json"), JsonSerializer.Serialize(changed));
}

File.WriteAllText(Path.Combine(scratch, "sites.json"), JsonSerializer.Serialize(sites));
Console.WriteLine($"{(apply ? "Instrumented" : "Indexed")} {sites.Count(s => s.Instrumented)} of {sites.Count} sites; changed {changed.Count} files.");

sealed record Site(string Project, int Id, string Kind, string Label, string Path, int Line, string Type, string Member, bool Instrumented);

sealed class Rewriter(string path, string project, string space, List<Site> sites, HashSet<string> skips, Func<int> next) : CSharpSyntaxRewriter
{
    private static readonly string[] testAttributes = ["Fact", "Theory", "Property"];

    private int Add(SyntaxNode node, string kind, string member, bool instrument = true)
    {
        var type = string.Join(".", node.AncestorsAndSelf().OfType<BaseTypeDeclarationSyntax>().Reverse().Select(t => t.Identifier.Text));
        var line = node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
        var wanted = instrument && !skips.Contains(path + "|" + type + "|" + member);
        var id = wanted ? next() : -1;
        sites.Add(new Site(project, id, kind, path + ":" + line + ":" + type + "." + member, path, line, type, member, wanted));
        return id;
    }

    private static bool IsTest(MethodDeclarationSyntax node) => node.AttributeLists.SelectMany(a => a.Attributes).Any(a =>
        testAttributes.Any(n => a.Name.ToString().EndsWith(n, StringComparison.Ordinal)));

    private StatementSyntax Bracket(string call, int id) =>
        SyntaxFactory.ParseStatement($"using var __mist3043 = global::{space}.Owner.{call}({id});");

    public override SyntaxNode? VisitClassDeclaration(ClassDeclarationSyntax node)
    {
        if(node.Members.OfType<MethodDeclarationSyntax>().Any(IsTest) && node.ParameterList is null &&
           !node.Modifiers.Any(SyntaxKind.StaticKeyword) && !node.Members.OfType<ConstructorDeclarationSyntax>().Any(c => !c.Modifiers.Any(SyntaxKind.StaticKeyword)))
        {
            Add(node, "ImplicitConstructor", "implicit-ctor", false);
        }

        return base.VisitClassDeclaration(node);
    }

    public override SyntaxNode? VisitConstructorDeclaration(ConstructorDeclarationSyntax node)
    {
        var visited = (ConstructorDeclarationSyntax)base.VisitConstructorDeclaration(node)!;
        var member = node.Modifiers.Any(SyntaxKind.StaticKeyword) ? ".cctor" : ".ctor";
        if(visited.Body is null && visited.ExpressionBody is null)
        {
            return visited;
        }

        var id = Add(node, "ConstructorDeclaration", member);
        if(id < 0)
        {
            return visited;
        }

        if(visited.Body is not null)
        {
            return visited.WithBody(visited.Body.WithStatements(visited.Body.Statements.Insert(0, Bracket("Enter", id))));
        }

        var body = SyntaxFactory.Block(Bracket("Enter", id), SyntaxFactory.ExpressionStatement(visited.ExpressionBody!.Expression.WithoutTrivia()));
        return visited.WithExpressionBody(null).WithSemicolonToken(default).WithBody(body.WithTrailingTrivia(SyntaxFactory.EndOfLine("\n")));
    }

    public override SyntaxNode? VisitMethodDeclaration(MethodDeclarationSyntax node)
    {
        var visited = (MethodDeclarationSyntax)base.VisitMethodDeclaration(node)!;
        if(!IsTest(node) || (visited.Body is null && visited.ExpressionBody is null))
        {
            return visited;
        }

        var returns = node.ReturnType.ToString();
        var asynchronous = node.Modifiers.Any(SyntaxKind.AsyncKeyword);
        var task = returns.StartsWith("Task", StringComparison.Ordinal) || returns.StartsWith("ValueTask", StringComparison.Ordinal) ||
            returns.Contains(".Task", StringComparison.Ordinal) || returns.Contains(".ValueTask", StringComparison.Ordinal);
        var property = node.AttributeLists.SelectMany(a => a.Attributes).Any(a => a.Name.ToString().EndsWith("Property", StringComparison.Ordinal));
        var kind = (property ? "Property" : "Test") + (asynchronous ? "BodyAsyncCountOnly" : task ? "BodyTaskSyncPart" : "Body");
        var id = Add(node, kind, node.Identifier.Text + "/" + node.ParameterList.Parameters.Count);
        if(id < 0)
        {
            return visited;
        }

        var first = asynchronous ? SyntaxFactory.ParseStatement($"global::{space}.Owner.Count({id});") : Bracket("EnterBody", id);
        if(visited.Body is not null)
        {
            return visited.WithBody(visited.Body.WithStatements(visited.Body.Statements.Insert(0, first)));
        }

        var expression = visited.ExpressionBody!.Expression.WithoutTrivia();
        StatementSyntax last = returns == "void" || (asynchronous && returns is "Task" or "ValueTask")
            ? SyntaxFactory.ExpressionStatement(expression)
            : SyntaxFactory.ReturnStatement(expression.WithLeadingTrivia(SyntaxFactory.Space));
        return visited.WithExpressionBody(null).WithSemicolonToken(default)
            .WithBody(SyntaxFactory.Block(first, last).WithTrailingTrivia(SyntaxFactory.EndOfLine("\n")));
    }

    public override SyntaxNode? VisitFieldDeclaration(FieldDeclarationSyntax node)
    {
        if(node.Modifiers.Any(SyntaxKind.ConstKeyword) || node.Declaration.Type is RefTypeSyntax or PointerTypeSyntax or FunctionPointerTypeSyntax)
        {
            return node;
        }

        var prefix = node.Modifiers.Any(SyntaxKind.StaticKeyword) ? "static-init:" : "instance-init:";
        var variables = node.Declaration.Variables.Select(v =>
        {
            if(v.Initializer is null)
            {
                return v;
            }

            var id = Add(v, "FieldInitializer", prefix + v.Identifier.Text);
            if(id < 0)
            {
                return v;
            }

            var value = v.Initializer.Value is InitializerExpressionSyntax ? $"new {node.Declaration.Type} {v.Initializer.Value}" : v.Initializer.Value.ToString();
            return v.WithInitializer(v.Initializer.WithValue(SyntaxFactory.ParseExpression(
                $"global::{space}.Owner.Init<{node.Declaration.Type.WithoutTrivia()}>({id}, () => {value})").WithTriviaFrom(v.Initializer.Value)));
        });
        return node.WithDeclaration(node.Declaration.WithVariables(SyntaxFactory.SeparatedList(variables, node.Declaration.Variables.GetSeparators())));
    }

    public override SyntaxNode? VisitPropertyDeclaration(PropertyDeclarationSyntax node)
    {
        if(node.Initializer is null || node.Type is RefTypeSyntax or PointerTypeSyntax)
        {
            return node;
        }

        var id = Add(node, "PropertyInitializer", (node.Modifiers.Any(SyntaxKind.StaticKeyword) ? "static-init:" : "instance-init:") + node.Identifier.Text);
        if(id < 0)
        {
            return node;
        }

        return node.WithInitializer(node.Initializer.WithValue(SyntaxFactory.ParseExpression(
            $"global::{space}.Owner.Init<{node.Type.WithoutTrivia()}>({id}, () => {node.Initializer.Value})").WithTriviaFrom(node.Initializer.Value)));
    }
}
