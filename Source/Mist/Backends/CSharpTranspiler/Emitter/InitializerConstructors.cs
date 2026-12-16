using System.Reflection;
using Microsoft.CodeAnalysis.CSharp;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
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
            ? $"{TypeNames.Of(Helpers)}.{active.Constructor(constructor, owner, product)}"
            : null;
    }

    public static void EmitDefaults(Constructor constructor, NewExpression creation, CSharpWriter writer)
    {
        var parameterTypes = creation.ParameterTypes;
        for(var index = creation.Arguments.Count; index < constructor.NativeParameterDefaults.Count; index++)
        {
            var parameter = constructor.ParametersList[index];
            if(!parameter.HasNativeDefault)
            {
                break;
            }

            if(index > 0)
            {
                writer.Append(", ");
            }

            var boundType = parameterTypes is not null && index < parameterTypes.Count ? parameterTypes[index] : parameter.Type;
            var type = TypeNameEmitter.Closed(boundType);
            var value = constructor.NativeParameterDefaults[index] switch
            {
                null => "default",
                Missing or DBNull when type.FullyQualifiedName == "System.Object" => $"{TypeNames.Of("System.Type")}.Missing",
                Missing or DBNull => "default",
                string text => SymbolDisplay.FormatLiteral(text, quote: true),
                DateTime date => $"new {TypeNames.Of("System.DateTime")}({date.Ticks}L)",
                float number when float.IsNaN(number) => "float.NaN",
                float number when float.IsPositiveInfinity(number) => "float.PositiveInfinity",
                float number when float.IsNegativeInfinity(number) => "float.NegativeInfinity",
                double number when double.IsNaN(number) => "double.NaN",
                double number when double.IsPositiveInfinity(number) => "double.PositiveInfinity",
                double number when double.IsNegativeInfinity(number) => "double.NegativeInfinity",
                var literal => BodyEmitter.EmitLiteral(new LiteralExpression(null!, literal, type)),
            };
            writer.Append($"({TypeNameEmitter.Emit(type)})({value})");
        }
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