using System.Reflection;
using Microsoft.CodeAnalysis.CSharp;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class InitializerConstructors
{
    private const string RequiredMember = "System.Runtime.CompilerServices.RequiredMemberAttribute";
    private const string SetsRequiredMembers = "System.Diagnostics.CodeAnalysis.SetsRequiredMembersAttribute";
    private const string Helpers = "MistInitializerConstructors";

    [ThreadStatic]
    private static UnsafeAccessors? accessors;

    public static bool Used => accessors is { } active && (active.Declarations.Count > 0 || active.Holders.Any());

    public static IDisposable Enter(DiagnosticBag diagnostics)
    {
        var scope = new Scope(accessors);
        accessors = new UnsafeAccessors(home: null, "Initialize", diagnostics);
        return scope;
    }

    public static string? Accessor(NewExpression creation, IMistType product, ConcreteType? owner, Constructor? constructor)
    {
        if(owner is null || (constructor is not null && HasAttribute(constructor, SetsRequiredMembers)))
        {
            return null;
        }

        var initialized = new HashSet<IHasAttributes>(ReferenceEqualityComparer.Instance);
        foreach(var entry in creation.Initializer)
        {
            if(entry.Member is PropertyResult property)
            {
                _ = initialized.Add(property.Property);
            }
            else if(entry.Member is FieldResult field)
            {
                _ = initialized.Add(field.Field);
            }
        }

        var required = RequiredMembers(owner).ToList();
        if(required.Count == 0 || !required.TrueForAll(initialized.Contains))
        {
            return null;
        }

        // The bound entries satisfy the CLR required-member list, and the split construction calls each of those entries in source order.
        if(constructor is null)
        {
            return owner is StructType ? $"default({TypeNameEmitter.Emit(product)})" : null;
        }

        return accessors is { } active
            ? $"{TypeNames.Of(Helpers)}.{active.Constructor(constructor, owner, product, preserveNativeDefaults: true)}"
            : null;
    }

    public static string Parameters(Constructor constructor, DiagnosticBag diagnostics)
    {
        return string.Join(", ", constructor.ParametersList.Select((parameter, index) =>
        {
            var declaration = ParameterEmitter.Emit([parameter], diagnostics, method: constructor);
            if(!parameter.HasNativeDefault || index >= constructor.NativeParameterDefaults.Count)
            {
                return declaration;
            }

            // Keep omitted arguments at the call site so C# can apply the constructor's caller-info attributes.
            var callerInfo = string.Concat(parameter.AttributesList.Select(CallerInfo));
            var value = constructor.NativeParameterDefaults[index];
            var optional = $"[{TypeNames.Attribute("System.Runtime.InteropServices.Optional")}] ";
            return value switch
            {
                Missing or DBNull => optional + declaration,
                DateTime date => optional
                    + $"[{TypeNames.Attribute("System.Runtime.CompilerServices.DateTimeConstant")}({date.Ticks}L)] "
                    + callerInfo + declaration,
                not null when TypeNameEmitter.Closed(parameter.Type).FullyQualifiedName == "System.Object" =>
                    optional + BoxedDefault(parameter, value) + callerInfo + declaration,
                _ => $"{callerInfo}{declaration} = {DefaultValue(parameter, value)}",
            };
        }));
    }

    private static string CallerInfo(AttributeData attribute)
    {
        const string suffix = "Attribute";
        var name = attribute.AttributeType.FullyQualifiedName;
        return name switch
        {
            "System.Runtime.CompilerServices.CallerMemberNameAttribute"
                or "System.Runtime.CompilerServices.CallerFilePathAttribute"
                or "System.Runtime.CompilerServices.CallerLineNumberAttribute" => $"[{TypeNames.Attribute(name[..^suffix.Length])}] ",
            "System.Runtime.CompilerServices.CallerArgumentExpressionAttribute"
                when attribute.PositionalArguments is [string parameter] =>
                $"[{TypeNames.Attribute(name[..^suffix.Length])}({SymbolDisplay.FormatLiteral(parameter, quote: true)})] ",
            _ => "",
        };
    }

    private static string BoxedDefault(Parameter parameter, object value)
    {
        if(value is decimal fraction)
        {
            var bits = decimal.GetBits(fraction);
            var scale = (bits[3] >> 16) & 0xFF;
            var sign = (bits[3] >>> 31) * 128;
            return $"[{TypeNames.Attribute("System.Runtime.CompilerServices.DecimalConstant")}({scale}, {sign}, {bits[2]}, {bits[1]}, {bits[0]})] ";
        }

        var literal = NativeLiteral(TypeNameEmitter.Closed(parameter.Type), value);
        var metadataType = TypeNames.Of(value.GetType().FullName!);
        return $"[{TypeNames.Attribute("System.Runtime.InteropServices.DefaultParameterValue")}(({metadataType})({literal}))] ";
    }

    private static string DefaultValue(Parameter parameter, object? value)
    {
        var type = TypeNameEmitter.Closed(parameter.Type);
        return value switch
        {
            null => "default",
            string text => NativeLiteral(type, text),
            _ => $"({TypeNameEmitter.Emit(type)})({NativeLiteral(type, value)})",
        };
    }

    private static string NativeLiteral(IMistType type, object value)
    {
        return value switch
        {
            string text => SymbolDisplay.FormatLiteral(text, quote: true),
            float number when float.IsNaN(number) => "float.NaN",
            float number when float.IsPositiveInfinity(number) => "float.PositiveInfinity",
            float number when float.IsNegativeInfinity(number) => "float.NegativeInfinity",
            double number when double.IsNaN(number) => "double.NaN",
            double number when double.IsPositiveInfinity(number) => "double.PositiveInfinity",
            double number when double.IsNegativeInfinity(number) => "double.NegativeInfinity",
            _ => BodyEmitter.EmitLiteral(new LiteralExpression(null!, value, type)),
        };
    }

    public static void Emit(CSharpWriter writer)
    {
        writer.WriteLine($"internal static class {Helpers}");
        using(writer.Block())
        {
            foreach(var line in accessors!.Declarations.SelectMany(member => member))
            {
                writer.WriteLine(line);
            }

            foreach(var holder in accessors.Holders)
            {
                holder.Write("internal", writer);
            }
        }
    }

    private static IEnumerable<IHasAttributes> RequiredMembers(ConcreteType owner)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        for(var type = owner; type is not null; type = type.BaseType is { } parent ? Defaultability.DeclarationOf(parent) : null)
        {
            var members = type.PropertiesList.Select(property => (property.Name, Member: (IHasAttributes)property))
                .Concat(type.FieldsList.Select(field => (field.Name, Member: (IHasAttributes)field)));
            foreach(var (name, member) in members)
            {
                if(HasAttribute(member, RequiredMember) && names.Add(name))
                {
                    yield return member;
                }
            }
        }
    }

    private static bool HasAttribute(IHasAttributes member, string fullName)
    {
        return member.Attributes.Any(attribute => attribute.AttributeType.FullyQualifiedName == fullName);
    }

    private sealed class Scope(UnsafeAccessors? outer) : IDisposable
    {
        public void Dispose()
        {
            accessors = outer;
        }
    }
}