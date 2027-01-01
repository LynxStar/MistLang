// Feature: type-aliases, Property 1: Parsing produces correct AST structure
// **Validates: Requirements 2.1, 2.2, 2.3**

using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Mist.Generated;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public class TypeAliasParserPropertyTests
{
    public static Arbitrary<TypeAliasSourceScenario> ArbitraryTypeAliasSourceScenario()
    {
        return MistTypeAliasGenerator.ArbitraryTypeAliasSourceScenario();
    }

    private static TypeAliasDeclarationNode ExtractTypeAlias(CompilationUnitNode cu)
    {
        var item = cu.Items.FirstOrDefault()
            ?? throw new InvalidOperationException("No top-level items in compilation unit");

        return item switch
        {
            TypeItemTopLevelItemNode { TypeDeclaration: TypeAliasTypeTypeDeclarationNode aliasType }
                => aliasType.TypeAliasDeclaration,
            _ => throw new InvalidOperationException(
                $"Expected TypeItemTopLevelItemNode with TypeAliasTypeTypeDeclarationNode but got {item.GetType().Name}")
        };
    }

    private static IReadOnlyList<string> GetTypeParameterNames(TypeParameterListNode? typeParams)
    {
        if(typeParams is null)
        {
            return Array.Empty<string>();
        }

        var names = new List<string> { typeParams.TypeParameter.GetName().Lexeme };
        foreach(var param in typeParams.TypeParameters)
        {
            names.Add(param.GetName().Lexeme);
        }

        return names;
    }

    [Property(MaxTest = 100, Arbitrary = new[] { typeof(TypeAliasParserPropertyTests) })]
    public Property Parsing_TypeAlias_ProducesCorrectAstStructure(TypeAliasSourceScenario scenario)
    {
        var cu = ParsedSyntax.ParseFileOrFail(scenario.Source, "test.mist");
        var aliasDecl = ExtractTypeAlias(cu);

        var nameMatches = aliasDecl.Name.Lexeme == scenario.AliasName;

        bool typeParamsCorrect;
        if(scenario.TypeParameterCount == 0)
        {
            typeParamsCorrect = aliasDecl.TypeParams is null;
        }
        else
        {
            if(aliasDecl.TypeParams is null)
            {
                typeParamsCorrect = false;
            }
            else
            {
                var actualNames = GetTypeParameterNames(aliasDecl.TypeParams);
                typeParamsCorrect = actualNames.Count == scenario.TypeParameterCount
                    && actualNames.SequenceEqual(scenario.TypeParameterNames);
            }
        }

        var typeRefPresent = aliasDecl.Type is not null;

        return (nameMatches && typeParamsCorrect && typeRefPresent).ToProperty()
            .Label($"Name match: {nameMatches}, TypeParams correct: {typeParamsCorrect}, TypeRef present: {typeRefPresent}")
            .Label($"Source: {scenario.Source}")
            .Label($"Expected name: {scenario.AliasName}, Actual: {aliasDecl.Name.Lexeme}")
            .Label($"Expected param count: {scenario.TypeParameterCount}, Actual: {GetTypeParameterNames(aliasDecl.TypeParams).Count}");
    }
}