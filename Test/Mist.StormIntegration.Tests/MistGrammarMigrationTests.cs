using System.Collections.Immutable;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Storm.SourceGenerator.Emit;
using Storm.SourceGenerator.IR;
using Storm.SourceGenerator.Resolve;

namespace Mist.StormIntegration.Tests;

[Trait("Tier", "4")]
public class MistGrammarMigrationTests
{
    private const string KeywordsGrammar = @"
token NAMESPACE = ""namespace"";
token USING     = ""using"";
token CLASS     = ""class"";
token STRUCT    = ""struct"";
token PUBLIC    = ""public"";
token PRIVATE   = ""private"";
token STATIC    = ""static"";
token VOID      = ""void"";
token NEW       = ""new"";
token RETURN    = ""return"";
token IF        = ""if"";
token ELSE      = ""else"";
token WHILE     = ""while"";
token FOR       = ""for"";
token FOREACH   = ""foreach"";
token IN        = ""in"";
token BREAK     = ""break"";
token VAR       = ""var"";
token TRUE      = ""true"";
token FALSE     = ""false"";
token THIS      = ""this"";
token INT       = ""int"";
token UINT      = ""uint"";
token LONG      = ""long"";
token ULONG     = ""ulong"";
token SHORT   = ""short"";
token USHORT  = ""ushort"";
token BYTE    = ""byte"";
token SBYTE   = ""sbyte"";
token FLOAT   = ""float"";
token DOUBLE  = ""double"";
token DECIMAL = ""decimal"";
token BOOL    = ""bool"";
token CHAR    = ""char"";
token STRING  = ""string"";
";

    private const string SharedOperatorsAndRules = @"
token LOGICAL_AND           = ""&&"";
token LOGICAL_OR            = ""||"";
token EQUAL_EQUAL           = ""=="";
token NOT_EQUAL             = ""!="";
token LESS_THAN_OR_EQUAL    = ""<="";
token GREATER_THAN_OR_EQUAL = "">="";
token PLUS                  = ""+"";
token MINUS                 = ""-"";
token STAR                  = ""*"";
token SLASH                 = ""/"";
token MODULO                = ""%"";
token EQUAL                 = ""="";
token LESS_THAN             = ""<"";
token GREATER_THAN          = "">"";
token EXCLAMATION           = ""!"";
token DOT                   = ""."";
token COMMA                 = "","";
token SEMICOLON             = "";"";
token COLON                 = "":"";
token LEFT_PARENTHESIS      = ""("";
token RIGHT_PARENTHESIS     = "")"";
token LEFT_BRACE            = ""{"";
token RIGHT_BRACE           = ""}"";
token LEFT_BRACKET          = ""["";
token RIGHT_BRACKET         = ""]"";
";

    private const string SharedEscapeSequence = @"
fragment ESCAPE_SEQUENCE   = ""\\\\"" | ""\\\"""" | ""\\n"" | ""\\r"" | ""\\t"" | ""\\0"" | ""\\'"";
";

    private const string OriginalGrammar = KeywordsGrammar + @"
hidden token WHITESPACE   = [ \t\r\n]+;
hidden token LINE_COMMENT = ""//"" [^\n]*;
" + SharedOperatorsAndRules + @"
fragment HEX_DIGIT        = [0-9a-fA-F];
fragment INT_SUFFIX        = [lLuU] | ""UL"" | ""ul"" | ""Ul"" | ""uL"" | ""Lu"" | ""lU"" | ""LU"" | ""lu"";
fragment FLOAT_SUFFIX      = [fFdDmM];
" + SharedEscapeSequence + @"
token HEX_LITERAL     = ""0"" [xX] HEX_DIGIT+ INT_SUFFIX?;
token INTEGER_LITERAL  = [0-9]+ INT_SUFFIX?;
token FLOAT_LITERAL    = [0-9]+ ""."" [0-9]+ FLOAT_SUFFIX?
                       | [0-9]+ FLOAT_SUFFIX;
token CHAR_LITERAL     = ""'"" (ESCAPE_SEQUENCE | [^'\\]) ""'"";
token STRING_LITERAL   = ""\"""" (ESCAPE_SEQUENCE | [^""\\])* ""\"""";
token IDENTIFIER = [a-zA-Z_][a-zA-Z0-9_]*;
rule Start = IDENTIFIER;
";

    private const string MigratedGrammar = KeywordsGrammar + @"
hidden token WHITESPACE   = `\s+`;
hidden token LINE_COMMENT = ""//"" `[^\n]*`;
" + SharedOperatorsAndRules + @"
fragment HEX_DIGIT        = `[0-9a-fA-F]`;
fragment INT_SUFFIX        = `[lLuU]` | ""UL"" | ""ul"" | ""Ul"" | ""uL"" | ""Lu"" | ""lU"" | ""LU"" | ""lu"";
fragment FLOAT_SUFFIX      = `[fFdDmM]`;
" + SharedEscapeSequence + @"
token HEX_LITERAL     = ""0"" `[xX]` HEX_DIGIT+ INT_SUFFIX?;
token INTEGER_LITERAL  = `[0-9]+` INT_SUFFIX?;
token FLOAT_LITERAL    = `[0-9]+` ""."" `[0-9]+` FLOAT_SUFFIX?
                       | `[0-9]+` FLOAT_SUFFIX;
token CHAR_LITERAL     = ""'"" (ESCAPE_SEQUENCE | `[^'\\]`) ""'"";
token STRING_LITERAL   = ""\"""" (ESCAPE_SEQUENCE | `[^""\\]`)* ""\"""";
token IDENTIFIER = `[a-zA-Z_][a-zA-Z0-9_]*`;
rule Start = IDENTIFIER;
";

    private static Func<string, string?> InMemoryFileReader(Dictionary<string, string> files)
    {
        return path =>
        {
            var normalized = StormImportResolver.CanonicalizePath(path);
            if(files.TryGetValue(normalized, out var contents))
            {
                return contents;
            }

            return null;
        };
    }

    private static readonly object EmitLock = new();

    private static (string runtimeSource, string lexerSource) GenerateLexerCode(
        string grammarBody, string grammarName, string ns)
    {
        var fullGrammar = $"grammar {grammarName};\n{grammarBody}";
        var files = new Dictionary<string, string>
        {
            ["root/main.storm"] = fullGrammar
        };

        var resolver = new StormImportResolver(InMemoryFileReader(files));
        var resolution = resolver.Resolve("root/main.storm");
        var stormGrammar = StormGrammar.Build(resolution);
        var loweringResult = GrammarIRLowering.Lower(stormGrammar);

        Assert.True(loweringResult.Succeeded,
            "Grammar lowering failed: " +
            string.Join(", ", loweringResult.Diagnostics.Select(d => d.Message)));
        Assert.NotNull(loweringResult.Grammar);

        var context = new EmissionContext(ns, grammarName, loweringResult.Grammar!);
        string runtimeSource, lexerSource;
        lock(EmitLock)
        {
            runtimeSource = AstEmitter.EmitRuntimeTypes();
            lexerSource = LexerEmitter.Emit(context);
        }

        return (runtimeSource, lexerSource);
    }

    /// <summary>
    /// Lets the emitted SyntaxNode compile without a reference to the Mist assembly.
    /// </summary>
    private const string NodeOriginStub = @"
namespace Mist.Common.Source
{
    public abstract record NodeOrigin;
}
";

    private static Assembly CompileLexer(string runtimeSource, string lexerSource)
    {
        var syntaxTrees = new[]
        {
            CSharpSyntaxTree.ParseText(runtimeSource),
            CSharpSyntaxTree.ParseText(lexerSource),
            CSharpSyntaxTree.ParseText(NodeOriginStub),
        };

        var references = new MetadataReference[]
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(ImmutableArray).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(System.Text.RegularExpressions.Regex).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Enumerable).Assembly.Location),
            MetadataReference.CreateFromFile(Assembly.Load("System.Runtime").Location),
            MetadataReference.CreateFromFile(Assembly.Load("System.Collections").Location),
            MetadataReference.CreateFromFile(Assembly.Load("System.Collections.Immutable").Location),
        };

        var compilation = CSharpCompilation.Create(
            "DynamicLexer_" + Guid.NewGuid().ToString("N"),
            syntaxTrees,
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        using var ms = new MemoryStream();
        var result = compilation.Emit(ms);

        Assert.True(result.Success,
            "Compilation failed:\n" +
            string.Join("\n", result.Diagnostics
                .Where(d => d.Severity == DiagnosticSeverity.Error)
                .Select(d => d.GetMessage())));

        _ = ms.Seek(0, SeekOrigin.Begin);
        return Assembly.Load(ms.ToArray());
    }

    private static List<(int kind, string name, string lexeme)> Tokenize(
        Assembly assembly, string ns, string grammarName, string input)
    {
        var sourceTextType = assembly.GetType("Storm.Runtime.SourceText")!;
        var diagnosticBagType = assembly.GetType("Storm.Runtime.DiagnosticBag")!;
        var tokenKind = assembly.GetType($"{ns}.TokenKind")!;
        var lexerType = assembly.GetType($"{ns}.{grammarName}Lexer")!;

        var source = Activator.CreateInstance(sourceTextType, "test.mist", input)!;
        var diagnostics = Activator.CreateInstance(diagnosticBagType)!;

        var lexMethod = lexerType.GetMethod("Lex", BindingFlags.Public | BindingFlags.Static)!;
        var tokenStream = lexMethod.Invoke(null, new[] { source, diagnostics })!;

        var allTokensProp = tokenStream.GetType().GetProperty("AllTokens")!;
        var allTokens = allTokensProp.GetValue(tokenStream)!;

        var enumerator = ((System.Collections.IEnumerable)allTokens).GetEnumerator();
        var tokens = new List<(int kind, string name, string lexeme)>();

        while(enumerator.MoveNext())
        {
            var token = enumerator.Current!;
            var tokenType = token.GetType();
            var kind = (int)tokenType.GetProperty("Kind")!.GetValue(token)!;
            var lexeme = (string)tokenType.GetProperty("Lexeme")!.GetValue(token)!;
            tokens.Add((kind, Enum.GetName(tokenKind, kind)!, lexeme));
        }

        return tokens;
    }

    private static readonly Lazy<(Assembly Original, Assembly Migrated)> Lexers = new(() =>
    {
        // Generate assemblies fresh to avoid thread-static interference
        var (origRuntime, origLexer) = GenerateLexerCode(OriginalGrammar, "Original", "Original.Generated");
        var (migrRuntime, migrLexer) = GenerateLexerCode(MigratedGrammar, "Migrated", "Migrated.Generated");
        return (CompileLexer(origRuntime, origLexer), CompileLexer(migrRuntime, migrLexer));
    });

    [Fact]
    public void CompiledLexers_DistinguishKeywordFromIdentifierAndPreserveComment()
    {
        AssertTokenization("if iffy // comment\n",
            ("IF", "if"),
            ("WHITESPACE", " "),
            ("IDENTIFIER", "iffy"),
            ("WHITESPACE", " "),
            ("LINE_COMMENT", "// comment"),
            ("WHITESPACE", "\n"),
            ("EndOfFile", ""));
    }

    [Fact]
    public void CompiledLexers_PreserveEscapedLiteralsAndNumericSuffixes()
    {
        AssertTokenization("\"a\\tb\" '\\n' 42u 0xFFUL 0.5f",
            ("STRING_LITERAL", "\"a\\tb\""),
            ("WHITESPACE", " "),
            ("CHAR_LITERAL", "'\\n'"),
            ("WHITESPACE", " "),
            ("INTEGER_LITERAL", "42u"),
            ("WHITESPACE", " "),
            ("HEX_LITERAL", "0xFFUL"),
            ("WHITESPACE", " "),
            ("FLOAT_LITERAL", "0.5f"),
            ("EndOfFile", ""));
    }

    private static void AssertTokenization(string input, params (string kind, string lexeme)[] expected)
    {
        var (origAsm, migrAsm) = Lexers.Value;
        var original = Tokenize(origAsm, "Original.Generated", "Original", input);
        var migrated = Tokenize(migrAsm, "Migrated.Generated", "Migrated", input);

        Assert.Equal(expected, original.Select(token => (token.name, token.lexeme)));
        Assert.Equal(original, migrated);
    }
}