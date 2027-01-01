using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

namespace Mist.StormIntegration.Tests;

internal static class StormSurface
{
    private const BindingFlags Public = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    public static IEnumerable<Type> TypesOf(Assembly assembly)
    {
        return assembly.GetTypes().Where(type => type.IsVisible && type.Namespace is "Mist.Generated" or "Storm.Runtime");
    }

    public static IEnumerable<string> Members(Type type)
    {
        yield return $"{type.FullName} : {(type.IsInterface ? "" : Name(type.BaseType!))}";

        foreach(var implemented in type.GetInterfaces().Where(implemented => implemented.Namespace == "Mist.Generated"))
        {
            yield return $"{type.FullName} : {implemented.FullName}";
        }

        if(type.IsEnum)
        {
            foreach(var value in Enum.GetValues(type))
            {
                yield return $"{type.FullName}.{value} = {(int)value}";
            }

            yield break;
        }

        foreach(var property in type.GetProperties(Public))
        {
            yield return $"{type.FullName}.{property.Name} : {Name(property.PropertyType)} {(property.SetMethod?.IsPublic == true ? "get set" : "get")}";
        }

        foreach(var field in type.GetFields(Public))
        {
            yield return $"{type.FullName}.{field.Name} : {Name(field.FieldType)}";
        }

        foreach(var method in type.GetMethods(Public).Where(method => !method.IsSpecialName && !(method.Name == "Children" && type.Name != "SyntaxNode")))
        {
            yield return $"{type.FullName}.{method.Name}({string.Join(", ", method.GetParameters().Select(parameter => Name(parameter.ParameterType)))}) : {Name(method.ReturnType)}";
        }

        foreach(var constructor in type.GetConstructors())
        {
            yield return $"{type.FullName}({string.Join(", ", constructor.GetParameters().Select(parameter => Name(parameter.ParameterType)))})";
        }
    }

    public static string Read(Assembly assembly, string source)
    {
        var parser = assembly.GetType("Mist.Generated.MistParser")!;
        var diagnostics = Activator.CreateInstance(runtime("DiagnosticBag"))!;
        var text = Activator.CreateInstance(runtime("SourceText"), "probe.mist", source);
        var stream = assembly.GetType("Mist.Generated.MistLexer")!.GetMethod("Lex")!.Invoke(null, [text, diagnostics])!;
        var parsed = Assert.IsAssignableFrom<ITuple>(parser.GetNestedType("WithPositions")!.GetMethod("ParseCompilationUnit")!.Invoke(null, [stream, diagnostics]));
        var root = parsed[0];
        if(root is not null)
        {
            _ = root.GetType().GetMethod("SetParentLinks")!.Invoke(root, null);
        }

        var output = new StringBuilder();
        Write(Get(stream, "AllTokens"), null, output);
        _ = output.Append('\n').Append(parsed[1]).Append('/').Append(parsed[2]).Append('\n');
        Write(Get(diagnostics, "Entries"), null, output);
        _ = output.Append('\n');
        Write(root, null, output);
        return output.ToString();

        Type runtime(string name)
        {
            return assembly.GetType("Storm.Runtime." + name)!;
        }
    }

    private static object? Get(object owner, string property)
    {
        return owner.GetType().GetProperty(property)!.GetValue(owner);
    }

    // A token nothing matched has a null lexeme in C# and an empty one in Mist, so both print as empty.
    private static void Write(object? value, object? parent, StringBuilder output)
    {
        switch(value)
        {
            case null:
                _ = output.Append('-');
                return;
            case string or int or Enum:
                _ = output.Append(value);
                return;
            case IEnumerable items:
                _ = output.Append('[');
                foreach(var item in items)
                {
                    Write(item, parent, output);
                    _ = output.Append(' ');
                }

                _ = output.Append(']');
                return;
        }

        var type = value.GetType();
        var isNode = type.GetProperty("Parent") is not null;
        if(isNode)
        {
            _ = output.Append('\n').Append(ReferenceEquals(Get(value, "Parent"), parent) ? "" : "!parent ");
        }

        _ = output.Append(type.Name).Append('{');
        foreach(var property in type.GetProperties().Where(property => property.Name is not "Parent" and not "Origin").OrderBy(property => property.Name, StringComparer.Ordinal))
        {
            _ = output.Append(property.Name).Append('=');
            Write(property.GetValue(value), isNode ? value : parent, output);
            _ = output.Append(';');
        }

        foreach(var field in type.GetFields().OrderBy(field => field.Name, StringComparer.Ordinal))
        {
            _ = output.Append(field.Name).Append('=');
            Write(field.GetValue(value), parent, output);
            _ = output.Append(';');
        }

        _ = output.Append('}');
        if(isNode)
        {
            _ = output.Append(" children ").AppendJoin(',', ((IEnumerable)type.GetMethod("Children")!.Invoke(value, null)!).Cast<object?>()
                .Select(child => child is null ? "-" : $"{child.GetType().Name}@{Get(Get(child, "Span")!, "Start")}"));
        }
    }

    private static string Name(Type type)
    {
        return type.IsGenericType
            ? $"{type.Namespace}.{type.Name}<{string.Join(", ", type.GetGenericArguments().Select(Name))}>"
            : type.FullName ?? type.Name;
    }
}