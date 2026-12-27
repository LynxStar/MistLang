using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis.CSharp;
using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler.Staged.Cleanup;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Storage;
using Mist.ProgramModel.Model.Enums;

namespace Mist.Backends.CSharpTranspiler.Staged.Printing;

internal sealed record SourceFile(string Name, DeclarationOrigin Origin, string Content);

internal sealed record Sources(string? MainType, ImmutableArray<SourceFile> Files);

internal sealed class SourcePrinter
{
    private readonly StringBuilder source;
    private readonly int depth;
    private readonly Dictionary<CsLocal, string> names;
    private readonly HashSet<string> used;
    private readonly HashSet<CsNamed> imports;

    private SourcePrinter(StringBuilder source, int depth, HashSet<CsNamed> imports, SourcePrinter? enclosing = null, bool function = false)
    {
        this.source = source;
        this.depth = depth;
        this.imports = imports;
        names = function ? new(enclosing!.names) : enclosing?.names ?? [];
        used = function ? new(enclosing!.used) : enclosing?.used ?? ["_"];
    }

    public static Sources Print(CsProgram program)
    {
        var main = program.Main is { } type ? Qualified(type) : null;
        return new Sources(main, [.. program.Files.Select(file => new SourcePrinter(new StringBuilder(), 0, []).PrintFile(file))]);
    }

    private SourceFile PrintFile(CsFile file)
    {
        Line("#nullable enable annotations");
        var declaration = file.Declaration;
        var type = declaration.Type;
        var references = declaration.Methods.SelectMany(method => TreeWalk.Expressions(method.Body)).OfType<CsTypeName>();
        foreach(var name in references.Select(reference => reference.Type).OfType<CsNamed>().Distinct().OrderBy(Qualified, StringComparer.Ordinal))
        {
            if(name.Namespace is "System" or "System.Globalization" && name.Name != type.Name
                && !declaration.Fields.Any(field => field.Name == name.Name) && !declaration.Methods.Any(method => method.Signature.Name == name.Name))
            {
                _ = imports.Add(name);
                Line($"using {Identifier(name.Name)} = global::{Qualified(name)};");
            }
        }

        if(type.Namespace.Length > 0)
        {
            Line($"namespace {Namespace(type.Namespace)};");
        }

        Attributes(declaration.Attributes);
        if(declaration.ExplicitSize is { } size)
        {
            Line($"[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Explicit, Size = {size})]");
        }

        if(declaration.Flags)
        {
            Line("[global::System.Flags]");
        }

        var modifier = declaration.Readonly ? "readonly " : declaration.Static ? "static " : declaration.Sealed && declaration.Kind == CsKind.Class ? "sealed " : "";
        var kind = declaration.Kind == CsKind.RefStruct ? "ref struct" : declaration.Kind.ToString().ToLowerInvariant();
        var contracts = declaration.Contracts.IsEmpty ? "" : " : " + string.Join(", ", declaration.Contracts.Select(Type));
        var parameters = declaration.Arity == 0 ? "" : "<" + string.Join(", ", Enumerable.Range(0, declaration.Arity).Select(index => $"T{index}")) + ">";
        Line($"{Access(declaration.Access)} {modifier}{kind} {Identifier(type.Name)}{parameters}{contracts}");
        Braced(inner => inner.Members(declaration));
        var suffix = declaration.Arity == 0 ? "" : $"`{declaration.Arity}";
        return new SourceFile(Qualified(type) + suffix + ".g.cs", file.Origin, source.ToString());
    }

    private void Members(CsDeclaration declaration)
    {
        foreach(var field in declaration.Fields)
        {
            if(field.Offset is { } offset)
            {
                Line($"[global::System.Runtime.InteropServices.FieldOffset({offset})]");
            }

            if(declaration.Kind == CsKind.Enum)
            {
                Line($"{Identifier(field.Name)} = {Expression(field.Initial!)},");
                continue;
            }

            var storage = (field.Static ? "static " : "") + (field.Readonly ? "readonly " : "");
            var initial = field.Initial is null ? "" : $" = {Expression(field.Initial)}";
            var head = $"{Access(field.Access)} {storage}{Type(field.Type)} {Identifier(field.Name)}";
            if(field.Property is { } property)
            {
                Attributes(property.Attributes);
                var accessors = property.Setter ? "{ get; set; }" : "{ get; }";
                Line($"{head} {accessors}{(field.Initial is null ? "" : initial + ";")}");
            }
            else
            {
                Line($"{head}{initial};");
            }
        }

        foreach(var method in declaration.Methods)
        {
            new SourcePrinter(source, depth, imports).Method(method);
        }
    }

    private static string ResultPrefix(bool reference, bool readOnly)
    {
        return readOnly ? "ref readonly " : reference ? "ref " : "";
    }

    private string Parameters(IEnumerable<CsLocal> parameters)
    {
        return string.Join(", ", parameters.SelectMany(local => local.Expanded).Select(local => $"{Prefix(local.Passing)}{Type(local.Type)} {Name(local)}"));
    }

    private static string Prefix(ArgumentPassing passing)
    {
        return passing switch
        {
            ArgumentPassing.Value => "",
            ArgumentPassing.Output => "out ",
            ArgumentPassing.Reference => "ref ",
            ArgumentPassing.ReadonlyReference => "in ",
            _ => throw new UnsupportedConstructException($"argument passed by {passing}"),
        };
    }

    private void Attributes(ImmutableArray<CsAttribute> attributes)
    {
        foreach(var attribute in attributes)
        {
            var arguments = attribute.Arguments.Select(pair =>
                (pair.Name is null ? "" : Identifier(pair.Name) + " = ") + Expression(pair.Value));
            Line($"[{Type(attribute.Type)}({string.Join(", ", arguments)})]");
        }
    }

    private void Method(CsMethod method)
    {
        used.UnionWith(imports.Select(type => type.Name));
        Attributes(method.Signature.Attributes);

        if(method.JsonConstructor)
        {
            Line("[global::System.Text.Json.Serialization.JsonConstructor]");
        }

        var signature = method.Signature;
        var parameters = Parameters(method.Parameters);
        var qualifier = method.Implements is { } contract ? Type(contract) + "." : "";
        var access = method.Implements is null ? Access(method.Access) + " " : "";
        var resultPrefix = ResultPrefix(signature.RefResult, signature.ReadonlyResult);
        var head = signature.Result is null ? Identifier(((CsNamed)signature.Owner).Name) : $"{resultPrefix}{Type(signature.Result)} {qualifier}{Identifier(signature.Name)}";
        if(method.BinaryOperator is { } binary)
        {
            head = $"{Type(signature.Result!)} operator {Operator(binary)}";
        }
        else if(method.Complement)
        {
            head = $"{Type(signature.Result!)} operator ~";
        }
        else if(method.Conversion)
        {
            head = $"implicit operator {Type(signature.Result!)}";
        }

        var declaration = $"{access}{(method.Override ? "override " : "")}{(signature.Static ? "static " : "")}{(signature.Async && !method.Bodyless ? "async " : "")}{head}";
        if(method.Bodyless)
        {
            var initial = method.Initial is null ? "" : $" = {Expression(method.Initial)};";
            Line(method.Getter ? $"{declaration} {{ get; }}{initial}" : $"{declaration}({parameters});");
            return;
        }

        if(method.Getter)
        {
            Line(declaration);
            Braced(inner =>
            {
                inner.Line("get");
                inner.Block(method.Body);
                if(method.Setter is { } setter)
                {
                    inner.Line("set");
                    inner.Block(setter);
                }
            });
            return;
        }

        var chain = method.Initializer is { } initializer ? $" : {(initializer.Target.Owner == signature.Owner ? "this" : "base")}({Arguments(initializer.Arguments)})" : "";
        Line($"{declaration}({parameters}){chain}");
        Block(method.Body);
    }

    private void Block(CsBlock block)
    {
        Braced(inner => inner.Statements(block));
    }

    private void Statements(CsBlock block)
    {
        foreach(var step in block.Statements)
        {
            switch(step)
            {
                case CsBlock nested:
                    Block(nested);
                    break;
                case CsDeclarationStatement { Initial: CsLambda { LocalResult: { } resultType } function } named:
                    var parameters = Parameters(function.Parameters);
                    Line($"{(function.Async ? "async " : "")}{ResultPrefix(function.RefResult, function.ReadonlyResult)}{Type(resultType)} {Name(named.Local)}({parameters})");
                    Block(function.Body);
                    break;
                case CsDeclarationStatement declaration:
                    var local = declaration.Local;
                    var prefix = local.Passing == ArgumentPassing.ReadonlyReference ? "ref readonly " : Prefix(local.Passing);
                    var initial = declaration.Initial is null ? "" : $" = {(prefix.Length == 0 ? "" : "ref ")}{Top(declaration.Initial)}";
                    if(prefix.Length != 0 && declaration.Initial is null)
                    {
                        initial = $" = ref {Expression(CsReference.Missing(local.Type))}";
                    }

                    Line($"{(local.Scoped ? "scoped " : "")}{prefix}{Type(local.Type)} {Name(local)}{initial};");
                    break;
                case CsAssign write:
                    Line($"{Expression(write.Target)} = {Expression(write.Value)};");
                    break;
                case CsEvaluate evaluate:
                    Line($"{(evaluate.Value is CsCall or CsNew or CsAwait ? "" : "_ = ")}{Top(evaluate.Value)};");
                    break;
                case CsCatch attempt:
                    Line("try");
                    Block(attempt.Body);
                    Line($"catch ({Type(attempt.Error.Type)} {Name(attempt.Error)})");
                    Block(attempt.Handler);
                    break;
                case CsTry guarded:
                    Line("try");
                    Block(guarded.Body);
                    Line("finally");
                    Block(guarded.Finally);
                    break;
                case CsIf branch:
                    Line($"if ({Expression(branch.Condition)})");
                    Block(branch.Then);
                    if(branch.Else is { } other)
                    {
                        Line("else");
                        Block(other);
                    }

                    break;
                case CsWhile loop:
                    Line($"while ({Expression(loop.Condition)})");
                    Block(loop.Body);
                    break;
                case CsThrow failure:
                    Line($"throw new {Type(failure.Exception)}();");
                    break;
                case CsBreak:
                    Line("break;");
                    break;
                case CsReturn result:
                    Line(result.Value is null ? "return;" : $"return {Top(result.Value)};");
                    break;
                default:
                    throw new UnsupportedConstructException(step.GetType().Name);
            }
        }
    }

    private string Top(CsExpression expression)
    {
        return expression is CsAwait wait ? $"await {Expression(wait.Work)}" : Expression(expression);
    }

    private string Lambda(CsLambda lambda)
    {
        var buffer = new StringBuilder();
        var nested = new SourcePrinter(buffer, depth, imports, this, function: true);
        var parameters = string.Join(", ", lambda.Parameters.Select(local => $"{Type(local.Type)} {nested.Name(local)}"));
        if(lambda.Quoted && lambda.Body.Statements is [CsReturn { Value: { } result }])
        {
            return $"({parameters}) => {nested.Expression(result)}";
        }

        nested.Block(lambda.Body);
        var body = buffer.ToString().TrimEnd();
        return $"{(lambda.Async ? "async " : "")}({parameters}) =>{Environment.NewLine}{body}";
    }

    internal static bool NeedsUnchecked(CsBinary binary)
    {
        return binary.Wrap && TemporaryFolding.Constant(binary);
    }

    private string Expression(CsExpression expression)
    {
        return expression switch
        {
            CsAwait wait => $"(await {Expression(wait.Work)})",
            CsLambda lambda => Lambda(lambda),
            CsConditional conditional => $"({Expression(conditional.Condition)} ? {Expression(conditional.Then)} : {Expression(conditional.Else)})",
            CsChoose choice => $"({Expression(choice.Condition)} ? ref {Expression(choice.Then)} : ref {Expression(choice.Else)})",
            CsAttributeArray array => $"new {Type(array.Element)}[] {{ {Arguments(array.Items)} }}",
            CsTypeOf token => $"typeof({Type(token.Type)})",
            CsDefault missing => $"default({Type(missing.Type)})",
            CsIs test => $"({Expression(test.Value)} is {Type(test.Type)})",
            CsNotNull test => $"({Expression(test.Value)} is not null)",
            CsThis => "this",
            CsLiteral literal => Literal(literal),
            CsVariable local => Name(local.Local),
            CsTypeName name => name.Type is CsNamed named && imports.Contains(named) ? Identifier(named.Name) : Type(name.Type),
            CsMember member => $"{Expression(member.Receiver)}.{Identifier(member.Name)}{ArgumentsOf(member.TypeArguments)}",
            CsElement element => $"{Expression(element.Array)}[{Expression(element.Index)}]",
            CsNewArray array => Allocation(array),
            CsNew { Type: CsAnonymous shape } creation =>
                "new { " + string.Join(", ", shape.Names.Zip(creation.Arguments, (name, value) => $"{Identifier(name)} = {Expression(value)}")) + " }",
            CsNew creation => $"new {Type(creation.Type)}({Arguments(creation.Arguments)})",
            CsCall call => $"{Expression(call.Target)}({Arguments(call.Arguments)})",
            CsCast { Checked: true } narrow => $"checked(({Type(narrow.Type)}){Expression(narrow.Value)})",
            CsCast { Wrap: true } small when TemporaryFolding.Constant(small) => $"unchecked(({Type(small.Type)}){Expression(small.Value)})",
            CsCast cast => $"(({Type(cast.Type)}){Expression(cast.Value)})",
            CsReference reference => Prefix(reference.Passing) + Expression(reference.Value),
            CsUnary { Kind: CsUnaryKind.Complement } unary => $"(~{Expression(unary.Value)})",
            CsUnary { Kind: CsUnaryKind.Negate, Value: CsLiteral literal } => $"unchecked(-({Expression(literal)}))",
            CsUnary unary => $"({(unary.Kind == CsUnaryKind.Not ? "!" : "-")}{Expression(unary.Value)})",
            CsBinary binary => $"{(NeedsUnchecked(binary) ? "unchecked" : "")}({Expression(binary.Left)} {Operator(binary.Kind)} {Expression(binary.Right)})",
            _ => throw new UnsupportedConstructException(expression.GetType().Name),
        };
    }

    private static string Literal(CsLiteral literal)
    {
        return literal.Value switch
        {
            string text => "\"" + text + "\"",
            char character => SymbolDisplay.FormatLiteral(character, true),
            bool boolean => boolean ? "true" : "false",
            double real => real.ToString("R", CultureInfo.InvariantCulture) + "D",
            float single => single.ToString("R", CultureInfo.InvariantCulture) + "F",
            decimal number => number.ToString(CultureInfo.InvariantCulture) + "M",
            IFormattable integer => integer.ToString(null, CultureInfo.InvariantCulture) + literal.Type switch
            {
                CsNamed { Name: "Int64" } => "L",
                CsNamed { Name: "UInt64" } => "UL",
                CsNamed { Name: "UInt32" } => "U",
                _ => "",
            },
            _ => throw new UnsupportedConstructException($"literal {literal.Value.GetType().Name}"),
        };
    }

    private string Arguments(ImmutableArray<CsExpression> arguments)
    {
        return string.Join(", ", arguments.Select(Expression));
    }

    private string Name(CsLocal local)
    {
        if(!names.TryGetValue(local, out var name))
        {
            var candidate = local.Hint;
            for(var suffix = 1; !used.Add(candidate); suffix++)
            {
                candidate = $"{local.Hint}_{suffix}";
            }

            name = Identifier(candidate);
            names.Add(local, name);
        }

        return name;
    }

    private static string Identifier(string name)
    {
        return SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None ? name : "@" + name;
    }

    private static string Namespace(string name)
    {
        return string.Join(".", name.Split('.').Select(Identifier));
    }

    private string Allocation(CsNewArray array)
    {
        var element = array.Element;
        var ranks = "";
        while(element is CsArray nested)
        {
            ranks += "[]";
            element = nested.Element;
        }

        return $"{(array.OnStack ? "stackalloc" : "new")} {Type(element)}[{Expression(array.Size)}]{ranks}";
    }

    private static string ArgumentsOf(ImmutableArray<CsType> arguments)
    {
        return arguments.IsEmpty ? "" : $"<{string.Join(", ", arguments.Select(Type))}>";
    }

    private static string Qualified(CsNamed type)
    {
        return type.Namespace.Length == 0 ? Identifier(type.Name) : $"{Namespace(type.Namespace)}.{Identifier(type.Name)}";
    }

    private static string Type(CsType type)
    {
        return type switch
        {
            CsVoid => "void",
            CsConstructed closed => Type(closed.Definition) + ArgumentsOf(closed.Arguments),
            CsNested nested => $"{Type(nested.Owner)}.{Identifier(nested.Name)}{ArgumentsOf(nested.Arguments)}",
            CsAnonymous => "object",
            CsArray array => Type(array.Element) + "[]",
            CsNamed { Namespace: "System", Name: "Int32" } => "int",
            CsNamed { Namespace: "System", Name: "Boolean" } => "bool",
            CsNamed { Namespace: "System", Name: "Char" } => "char",
            CsNamed { Namespace: "System", Name: "Double" } => "double",
            CsNamed { Namespace: "System", Name: "String" } => "string",
            CsNamed named => "global::" + Qualified(named),
            _ => throw new UnsupportedConstructException(type.GetType().Name),
        };
    }

    private static string Access(Accessibility access)
    {
        return access switch
        {
            Accessibility.Public => "public",
            Accessibility.Private => "private",
            Accessibility.Protected => "protected",
            Accessibility.Internal => "internal",
            _ => throw new UnsupportedConstructException($"access {access}"),
        };
    }

    private static string Operator(CsBinaryKind kind)
    {
        return kind switch
        {
            CsBinaryKind.LeftShift => "<<",
            CsBinaryKind.RightShift => ">>",
            CsBinaryKind.BitwiseAnd => "&",
            CsBinaryKind.BitwiseOr => "|",
            CsBinaryKind.ExclusiveOr => "^",
            CsBinaryKind.AndAlso => "&&",
            CsBinaryKind.OrElse => "||",
            CsBinaryKind.Add => "+",
            CsBinaryKind.Subtract => "-",
            CsBinaryKind.Multiply => "*",
            CsBinaryKind.Divide => "/",
            CsBinaryKind.Remainder => "%",
            CsBinaryKind.Equal => "==",
            CsBinaryKind.NotEqual => "!=",
            CsBinaryKind.Less => "<",
            CsBinaryKind.Greater => ">",
            CsBinaryKind.LessOrEqual => "<=",
            CsBinaryKind.GreaterOrEqual => ">=",
            _ => throw new UnsupportedConstructException($"operator {kind}"),
        };
    }

    private void Braced(Action<SourcePrinter> fill)
    {
        Line("{");
        fill(new SourcePrinter(source, depth + 1, imports, this));
        Line("}");
    }

    private void Line(string text)
    {
        _ = source.Append(' ', depth * 4).AppendLine(text);
    }
}