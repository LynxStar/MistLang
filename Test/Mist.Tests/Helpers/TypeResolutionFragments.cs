using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed class TypeResolutionFragments
{
    public BindingFragments Binding { get; } = new();

    public ScopeResolver Resolver => Binding.Builder.Resolver;

    public IMistType Resolve(string text, Scope? scope = null)
    {
        return Resolver.Resolve(ParsedSyntax.Parse(text, MistParser.WithPositions.ParseTypeReference), scope ?? Binding.Types);
    }

    public LocalDeclarationStatement Declare(string text)
    {
        return Assert.IsType<LocalDeclarationStatement>(
            StatementBinder.BindStatement(ParsedSyntax.Statement(text), Binding.Binding, Binding.Builder));
    }

    public TypeAlias RegisterAlias(string name, string text, params string[] parameters)
    {
        var syntax = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseTypeAliasDeclaration);
        var scope = new FileScope(Binding.Types, Binding.Built.Model, Binding.Diagnostics);
        var alias = new TypeAlias(name, "Probe", scope, null, syntax);
        foreach(var parameter in parameters)
        {
            var slot = DeclarationFragments.Parameter(alias, scope, parameter);
            scope.DeclareTopLevelType(parameter, slot);
        }

        Binding.Register(alias);
        return alias;
    }

    public TypeAliasBuilder ResolveAliasesOnDemand()
    {
        var builder = new TypeAliasBuilder(Binding.Builder, Resolver);
        Resolver.AliasTarget = alias =>
        {
            builder.Build(alias);
            return alias.AliasedType;
        };
        return builder;
    }

    public ClassType RegisterArray()
    {
        var array = Binding.Built.Type("Array<,>");
        _ = DeclarationFragments.Parameter(array, array.Scope, "T");
        var length = new TypeParameter("Length", 1, array.Scope, array);
        array.TypeParametersList.Add(length);
        length.IsDependent = true;
        length.Domain = Binding.Built.Type("Int32");
        Binding.Register(array);
        return array;
    }

    public ClassType Generic(string name, params string[] slots)
    {
        var type = new ClassType(name + "<" + new string(',', slots.Length - 1) + ">", "Probe", Binding.Types, null, null);
        foreach(var slot in slots)
        {
            type.TypeParametersList.Add(new TypeParameter(slot, type.TypeParametersList.Count, type.Scope, type));
        }

        Binding.Register(type);
        return type;
    }

    public static void Pack(TypeParameter parameter, TypePackKind kind, MistType? domain = null, int? length = null)
    {
        parameter.PackKind = kind;
        parameter.IsDependent = true;
        parameter.Domain = domain;
        parameter.PackLength = length;
    }
}