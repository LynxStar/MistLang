using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

var repo = Path.GetFullPath(args[1]);
var output = Path.GetFullPath(args[2]);
var roots = new[] { "Test/Mist.Tests", "Test/Mist.CLI.Tests", "Test/Mist.StormIntegration.Tests", "Source/Storm.SourceGenerator/Test/Storm.SourceGenerator.Tests", "Source/Mist" };
var rows = new List<object>();
var selectedFiles = new List<string>();
var changed = new List<object>();
string Owner(SyntaxNode node)
{
    var ns = node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Select(n => n.Name.ToString()).Reverse();
    var types = node.Ancestors().OfType<TypeDeclarationSyntax>().Select(t => t.Identifier.Text).Reverse();
    return string.Join(".", ns.Concat(types));
}
string[] Attributes(SyntaxList<AttributeListSyntax> lists)
{
    return lists.SelectMany(l => l.Attributes).Select(a => a.ToString()).ToArray();
}
foreach(var relative in roots.SelectMany(root => Directory.GetFiles(Path.Combine(repo, root), "*.cs", SearchOption.AllDirectories))
    .Select(p => Path.GetRelativePath(repo, p)).Where(p => !p.Contains("/obj/") && !p.Contains("/bin/") && !p.Contains("/Generated/")).Order(StringComparer.Ordinal))
{
    var full = Path.Combine(repo, relative);
    var original = File.ReadAllText(full);
    var tree = CSharpSyntaxTree.ParseText(original, new CSharpParseOptions(LanguageVersion.Preview));
    var root = tree.GetRoot();
    var members = root.DescendantNodes().Where(n => n is BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax or PropertyDeclarationSyntax or FieldDeclarationSyntax or TypeDeclarationSyntax)
        .Select(n => new
        {
            line = n.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
            kind = n.Kind().ToString(), owner = Owner(n),
            name = n switch
            {
                MethodDeclarationSyntax m => m.Identifier.Text,
                ConstructorDeclarationSyntax c => c.Identifier.Text,
                DestructorDeclarationSyntax d => d.Identifier.Text,
                LocalFunctionStatementSyntax l => l.Identifier.Text,
                PropertyDeclarationSyntax p => p.Identifier.Text,
                FieldDeclarationSyntax f => string.Join(",", f.Declaration.Variables.Select(v => v.Identifier.Text)),
                TypeDeclarationSyntax declaration => declaration.Identifier.Text,
                _ => ""
            },
            attributes = n switch
            {
                MemberDeclarationSyntax m => Attributes(m.AttributeLists),
                LocalFunctionStatementSyntax l => Attributes(l.AttributeLists),
                _ => []
            },
            bases = n is TypeDeclarationSyntax t ? t.BaseList?.ToString() : null,
            body = n is TypeDeclarationSyntax ? null : n.ToString(),
            signature = n switch
            {
                MethodDeclarationSyntax m => m.Modifiers + " " + m.ReturnType + " " + m.Identifier + m.ParameterList.ToString(),
                ConstructorDeclarationSyntax c => c.Modifiers + " " + c.Identifier + c.ParameterList.ToString(),
                _ => null
            },
            calls = n is TypeDeclarationSyntax ? [] : n.DescendantNodes().OfType<InvocationExpressionSyntax>().Select(i => new
            {
                line = i.GetLocation().GetLineSpan().StartLinePosition.Line + 1, spanStart = i.SpanStart, spanLength = i.Span.Length,
                expression = i.Expression.ToString(),
                arguments = i.ArgumentList.ToString(),
                loops = i.Ancestors().TakeWhile(a => a != n).Count(a => a is ForStatementSyntax or ForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax),
                lambda = i.Ancestors().TakeWhile(a => a != n).Any(a => a is LambdaExpressionSyntax)
            }).ToArray(),
            creations = n is TypeDeclarationSyntax ? [] : n.DescendantNodes().OfType<ObjectCreationExpressionSyntax>().Select(o => o.Type.ToString()).ToArray()
        }).ToArray();
    rows.Add(new { path = relative, sha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(full))), members });
    if((args[0] == "apply" && !relative.StartsWith("Source/Mist/", StringComparison.Ordinal)) ||
       (args[0] == "surveys" && relative.StartsWith("Source/Mist/ProgramAnalysis/", StringComparison.Ordinal)))
    {
        var rewriter = new CountRewriter(relative, args[0] == "surveys");
        var rewritten = rewriter.Visit(root)!.ToFullString();
        if(rewriter.Sites.Count > 0)
        {
            selectedFiles.Add(relative);
            var backup = Path.Combine(output, "backup", relative);
            Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
            File.Copy(full, backup, false);
            File.WriteAllText(full, rewritten);
            changed.Add(new { path = relative, sites = rewriter.Sites });
        }
    }
}
Directory.CreateDirectory(output);
File.WriteAllText(Path.Combine(output, "source-index.json"), JsonSerializer.Serialize(rows));
if(args[0] is "apply" or "surveys")
{
    foreach(var project in roots.Where(r => args[0] == "surveys" ? r == "Source/Mist" : r != "Source/Mist").SelectMany(r => Directory.GetFiles(Path.Combine(repo, r), "*.csproj", SearchOption.TopDirectoryOnly)))
    {
        var relative = Path.GetRelativePath(repo, project);
        if(!selectedFiles.Any(f => f.StartsWith(Path.GetDirectoryName(relative)! + "/", StringComparison.Ordinal)))
        {
            continue;
        }

        var backup = Path.Combine(output, "backup", relative);
        Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
        File.Copy(project, backup, false);
        var helper = Path.Combine(repo, "tools/test-ledger/reference-probe/IdentityTemplate.cs");
        File.WriteAllText(project, File.ReadAllText(project).Replace("</Project>", $"<ItemGroup><Compile Include=\"{helper}\" /></ItemGroup></Project>"));
        changed.Add(new { path = relative, sites = Array.Empty<string>() });
    }

    File.WriteAllText(Path.Combine(output, "changed.json"), JsonSerializer.Serialize(changed));
}
Console.WriteLine($"Indexed {rows.Count} source files; count probe modifies {selectedFiles.Count} source files.");

sealed class CountRewriter(string path, bool surveys) : CSharpSyntaxRewriter
{
    public List<string> Sites { get; } = [];
    public override SyntaxNode? VisitMethodDeclaration(MethodDeclarationSyntax node)
    {
        var type = node.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault()?.Identifier.Text;
        var name = node.Identifier.Text;
        var chosen = (type, name) is ("DeclaredPredicates", "Of") or ("DeclarationSites", "Of") or ("PurityInference", "Settle") or ("FlowGraphs", "Built");
        if(!surveys || !chosen || node.Body is null)
        {
            return base.VisitMethodDeclaration(node);
        }

        var label = path + ":" + (node.GetLocation().GetLineSpan().StartLinePosition.Line + 1) + ":" + type + "." + name;
        Sites.Add(label);
        return node.WithBody(node.Body.WithStatements(node.Body.Statements.Insert(0, SyntaxFactory.ParseStatement(
            $"_ = global::MistReferenceIdentity.Observe({JsonSerializer.Serialize(label)}, 0);"))));
    }

    public override SyntaxNode? VisitInvocationExpression(InvocationExpressionSyntax node)
    {
        var rewritten = (InvocationExpressionSyntax)base.VisitInvocationExpression(node)!;
        if(surveys || node.Expression.ToString() is not ("CSharpCompilation.Create" or "MetadataReference.CreateFromFile" or "CSharpSyntaxTree.ParseText"))
        {
            return rewritten;
        }

        var label = path + ":" + (node.GetLocation().GetLineSpan().StartLinePosition.Line + 1) + ":" + node.SpanStart + ":" + node.Span.Length + ":" + node.Expression;
        Sites.Add(label);
        return SyntaxFactory.ParseExpression($"global::MistReferenceIdentity.Observe({JsonSerializer.Serialize(label)}, {rewritten})").WithTriviaFrom(node);
    }
}
