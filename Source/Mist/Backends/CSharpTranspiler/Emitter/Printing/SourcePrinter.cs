using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis.CSharp;
using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler.Emitter.Cleanup;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.ProgramModel.Model.Enums;
using static Mist.Backends.CSharpTranspiler.Emitter.Printing.NameScope;

namespace Mist.Backends.CSharpTranspiler.Emitter.Printing;

internal sealed record SourceFile(string Name, DeclarationOrigin Origin, string Content);

internal sealed record Sources(string? MainType, ImmutableArray<SourceFile> Files);

internal sealed class SourcePrinter
{
    private readonly StringBuilder source;
    private readonly int depth;
    private readonly Dictionary<CsLocal, string> names;
    private readonly HashSet<string> used;
    private readonly NameScope scope;

    private SourcePrinter(StringBuilder source, int depth, NameScope scope, SourcePrinter? enclosing = null, bool function = false)
    {
        this.source = source;
        this.depth = depth;
        this.scope = scope;
        names = function ? new(enclosing!.names) : enclosing?.names ?? [];
        used = function ? new(enclosing!.used) : enclosing?.used ?? ["_"];
    }

    public static Sources Print(CsProgram program)
    {
        var main = program.Main is { } type ? Qualified(type) : null;
        var declared = NameScope.Declarations(program);
        var children = program.Files.Select(file => file.Declaration).ToLookup(type => type.Type.Parent);
        IEnumerable<CsDeclaration> descendants(CsNamed owner)
        {
            return children[owner].SelectMany(child => descendants(child.Type).Prepend(child));
        }

        return new Sources(main, [.. program.Files.Where(file => file.Declaration.Type.Parent is null)
            .Select(file => new SourcePrinter(new StringBuilder(), 0,
                new NameScope(file.Declaration, declared, descendants(file.Declaration.Type))).PrintFile(file, children))]);
    }

    private SourceFile PrintFile(CsFile file, ILookup<CsNamed?, CsDeclaration> children)
    {
        Line("#nullable enable annotations");
        var declaration = file.Declaration;
        var type = declaration.Type;
        foreach(var name in scope.Imports)
        {
            Line($"using {Identifier(name.Name)} = {Qualified(name)};");
        }

        if(type.Namespace.Length > 0)
        {
            Line($"namespace {Namespace(type.Namespace)};");
        }

        Declaration(declaration, children);
        var suffix = declaration.Arity == 0 ? "" : $"`{declaration.Arity}";
        return new SourceFile(Qualified(type) + suffix + ".g.cs", file.Origin, source.ToString());
    }

    private void Declaration(CsDeclaration declaration, ILookup<CsNamed?, CsDeclaration> children)
    {
        var type = declaration.Type;
        Attributes(declaration.Attributes);
        if(declaration.ExplicitSize is { } size)
        {
            var pack = declaration.Pack is { } alignment ? $", Pack = {alignment}" : "";
            Line($"[{Type(new CsNamed("System.Runtime.InteropServices", "StructLayout"))}({Type(new CsNamed("System.Runtime.InteropServices", "LayoutKind"), true)}.Explicit, Size = {size}{pack})]");
        }

        if(declaration.Flags)
        {
            Line($"[{Type(new CsNamed("System", "Flags"))}]");
        }

        var modifier = declaration.Readonly ? "readonly " : declaration.Static ? "static " : declaration.Sealed && declaration.Kind == CsKind.Class ? "sealed " : "";
        var kind = declaration.Kind == CsKind.RefStruct ? "ref struct" : declaration.Kind.ToString().ToLowerInvariant();
        var contracts = declaration.Contracts.IsEmpty ? "" : " : " + string.Join(", ", declaration.Contracts.Select(type => Type(type)));
        var parameters = declaration.Arity == 0 ? "" : "<" + string.Join(", ", Enumerable.Range(0, declaration.Arity).Select(index => $"T{index}")) + ">";
        Line($"{Access(declaration.Access)} {modifier}{kind} {Identifier(type.Name)}{parameters}{contracts}");
        Braced(inner =>
        {
            inner.Members(declaration);
            foreach(var child in children[type])
            {
                inner.Declaration(child, children);
            }
        });
    }

    private void Members(CsDeclaration declaration)
    {
        foreach(var field in declaration.Fields)
        {
            Attributes(field.Attributes);
            if(field.Offset is { } offset)
            {
                Line($"[{Type(new CsNamed("System.Runtime.InteropServices", "FieldOffset"))}({offset})]");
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
                if(property.Storage != field.Name)
                {
                    Line($"internal {storage}{Type(field.Type)} {Identifier(property.Storage!)}{initial};");
                }
                else
                {
                    Attributes(property.Attributes);
                    var suffix = field.Initial is null ? "" : initial + ";";
                    Line($"{head} {{ {Modifier(property.Get)}get; {Setter(property)}; }}{suffix}");
                }
            }
            else
            {
                Line($"{head}{initial};");
            }
        }

        foreach(var method in declaration.Methods)
        {
            new SourcePrinter(source, depth, scope).Method(method);
        }
    }

    private static string ResultPrefix(bool reference, bool readOnly)
    {
        return readOnly ? "ref readonly " : reference ? "ref " : "";
    }

    private string Parameters(IEnumerable<CsLocal> parameters, CsMethod? method = null)
    {
        var signature = method?.Signature;
        var expanded = parameters.SelectMany((local, index) => local.Expanded.Select(part => (Local: part, Index: part == local ? index : -1))).ToArray();
        string prefix(CsLocal local)
        {
            if(local.Passing == ArgumentPassing.Value && signature is not null)
            {
                if(signature.Extension && local == expanded[0].Local)
                {
                    return "this ";
                }

                if(signature.Params && local == expanded[^1].Local)
                {
                    return "params ";
                }
            }

            return Prefix(local.Passing);
        }

        return string.Join(", ", expanded.Select(item =>
        {
            var attributes = method is not null && item.Index >= 0 && item.Index < method.ParameterAttributes.Length
                ? string.Concat(method.ParameterAttributes[item.Index].Select(attribute => Attribute(attribute) + " ")) : "";
            var type = signature is not null && item.Index >= 0 && item.Index < signature.Parameters.Length
                ? signature.Parameters[item.Index] : item.Local.Type;
            return $"{attributes}{prefix(item.Local)}{Type(type)} {Name(item.Local)}";
        }));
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
            Line(Attribute(attribute));
        }
    }

    private string Attribute(CsAttribute attribute)
    {
        var arguments = attribute.Arguments.Select(pair =>
            (pair.Name is null ? "" : Identifier(pair.Name) + " = ") + Expression(pair.Value));
        return $"[{(attribute.Return ? "return: " : "")}{Type(attribute.Type)}({string.Join(", ", arguments)})]";
    }

    private static string Modifier(Accessibility? access)
    {
        return access is { } value ? Access(value) + " " : "";
    }

    private static string Setter(AccessorLayout? property)
    {
        return Modifier(property?.Set) + (property?.Init == true ? "init" : "set");
    }

    private void Method(CsMethod method)
    {
        used.UnionWith(scope.ReceiverRoots(method));
        Attributes(method.Signature.Attributes);

        if(method.JsonConstructor)
        {
            Line($"[{Type(new CsNamed("System.Text.Json.Serialization", "JsonConstructor"))}]");
        }

        var signature = method.Signature;
        if(!method.SetterParameters.IsEmpty)
        {
            _ = used.Add("value");
        }

        var parameters = Parameters(method.Parameters, method);
        foreach(var (index, input) in method.SetterParameters.Index())
        {
            names[input] = index < method.Parameters.Length ? Name(method.Parameters[index]) : "value";
        }

        var qualifier = method.Implements is { } contract ? Type(contract) + "." : "";
        var access = method.Implements is null ? Access(method.Access) + " " : "";
        var resultPrefix = ResultPrefix(signature.RefResult, signature.ReadonlyResult);
        var head = signature.Result is null ? Identifier(((CsNamed)signature.Owner).Name) : $"{resultPrefix}{Type(signature.Result)} {qualifier}{Identifier(signature.Name)}";
        if(method.Accessors is { Indexed: true } indexer)
        {
            if(indexer.IndexerName is { } name)
            {
                Line($"[global::System.Runtime.CompilerServices.IndexerName(\"{name}\")]");
            }

            head = $"{resultPrefix}{Type(signature.Result!)} {qualifier}this[{parameters}]";
        }
        else if(method.Operator is { } op)
        {
            head = op.Symbol is { } symbol ? $"{Type(signature.Result!)} operator {symbol}"
                : $"{(op.Implicit ? "implicit" : "explicit")} operator {Type(signature.Result!)}";
        }
        else if(method.BinaryOperator is { } binary)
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

        var readOnlyGetter = signature.Readonly && method.Setter is not null;
        var declaration = $"{access}{(method.Virtual ? "virtual " : "")}{(method.Sealed ? "sealed " : "")}{(signature.Readonly && !readOnlyGetter ? "readonly " : "")}{(method.Override ? "override " : "")}{(signature.Static ? "static " : "")}{(signature.Async && !method.Bodyless ? "async " : "")}{head}";
        if(method.Bodyless)
        {
            var initial = method.Initial is null ? "" : $" = {Expression(method.Initial)};";
            var get = method.Accessors?.WriteOnly == true ? "" : "get; ";
            var set = method.Accessors?.HasSetter == true ? Setter(method.Accessors) + "; " : "";
            Line(method.Getter ? $"{declaration} {{ {get}{set}}}{initial}" : $"{declaration}({parameters});");
            return;
        }

        if(method.Getter)
        {
            Line(declaration);
            Braced(inner =>
            {
                if(method.Accessors?.WriteOnly != true)
                {
                    inner.Line($"{Modifier(method.Accessors?.Get)}{(readOnlyGetter ? "readonly " : "")}get");
                    inner.Block(method.Body);
                }

                if(method.Setter is { } setter)
                {
                    inner.Line(Setter(method.Accessors));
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
                    Line($"{(evaluate.Value is CsCall { Target: not CsOperator } or CsNew or CsAwait ? "" : "_ = ")}{Top(evaluate.Value)};");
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
        var nested = new SourcePrinter(buffer, depth, scope, this, function: true);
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
            CsParameterName parameter => SymbolDisplay.FormatLiteral(Name(parameter.Parameter).TrimStart('@'), true),
            CsVariable local => Name(local.Local),
            CsTypeName name => Type(name.Type, true),
            CsMember member => $"{Expression(member.Receiver)}.{Identifier(member.Name)}{ArgumentsOf(member.TypeArguments)}",
            CsElement element => $"{Expression(element.Array)}[{Arguments(element.Indices)}]",
            CsNewArray array => Allocation(array),
            CsNew { Type: CsAnonymous shape } creation =>
                "new { " + string.Join(", ", shape.Names.Zip(creation.Arguments, (name, value) => $"{Identifier(name)} = {Expression(value)}")) + " }",
            CsNew creation => $"new {Type(creation.Type)}({Arguments(creation.Arguments)})",
            CsCall { Target: CsOperator unary, Arguments: [var value] } => $"({unary.Symbol}({Expression(value)}))",
            CsCall { Target: CsOperator binary, Arguments: [var left, var right] } => $"({Expression(left)} {binary.Symbol} {Expression(right)})",
            CsCall call => $"{Expression(call.Target)}({Arguments(call.Arguments)})",
            CsCast { Checked: true } narrow => $"checked(({Type(narrow.Type)}){Expression(narrow.Value)})",
            CsCast { Wrap: true } small when TemporaryFolding.Constant(small) => $"unchecked(({Type(small.Type)}){Expression(small.Value)})",
            CsCast cast => $"(({Type(cast.Type)}){Expression(cast.Value)})",
            CsReference reference => Prefix(reference.Passing) + Expression(reference.Value),
            CsUnary { Kind: CsUnaryKind.Not, Value: CsNotNull test } => $"({Expression(test.Value)} is null)",
            CsUnary { Kind: CsUnaryKind.Complement } unary => $"(~{Expression(unary.Value)})",
            CsUnary { Kind: CsUnaryKind.Negate, Value: CsLiteral or CsMember { Receiver: CsTypeName } } negative => $"unchecked(-({Expression(negative.Value)}))",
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

    private string ArgumentsOf(ImmutableArray<CsType> arguments)
    {
        return arguments.IsEmpty ? "" : $"<{string.Join(", ", arguments.Select(type => Type(type)))}>";
    }

    private string Type(CsType type, bool receiver = false)
    {
        return type switch
        {
            CsVoid => "void",
            CsConstructed closed => Type(closed.Definition, receiver) + ArgumentsOf(closed.Arguments),
            CsNested nested => $"{Type(nested.Owner, receiver)}.{Identifier(nested.Name)}{ArgumentsOf(nested.Arguments)}",
            CsAnonymous => "object",
            CsArray array => Type(array.Element) + "[]",
            CsNullable nullable => Type(nullable.Type) + "?",
            CsNamed named => scope.Reference(named, receiver),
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
        fill(new SourcePrinter(source, depth + 1, scope, this));
        Line("}");
    }

    private void Line(string text)
    {
        _ = source.Append(' ', depth * 4).AppendLine(text);
    }
}