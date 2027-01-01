// Feature: newtypes, Property 1: Parsing produces correct AST structure
// **Validates: Requirements 1.1**

using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Mist.Generated;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public class NewtypeParserPropertyTests
{
    public static Arbitrary<NewtypeSourceScenario> ArbitraryNewtypeSourceScenario()
    {
        return MistNewtypeGenerator.ArbitraryNewtypeSourceScenario();
    }

    private static NewtypeDeclarationNode ExtractNewtypeDeclaration(CompilationUnitNode cu)
    {
        var item = cu.Items.FirstOrDefault()
            ?? throw new InvalidOperationException("No top-level items in compilation unit");

        if(item is TypeItemTopLevelItemNode { TypeDeclaration: NewtypeTypeTypeDeclarationNode newtypeType })
        {
            return newtypeType.NewtypeDeclaration;
        }

        throw new InvalidOperationException(
            $"Expected TypeItemTopLevelItemNode with NewtypeTypeTypeDeclarationNode but got {item.GetType().Name}");
    }

    private static string ExtractTypeReferenceText(TypeReferenceNode typeRef, string source)
    {
        return typeRef.First switch
        {
            PrimitiveSingleTypeRefSingleTypeRefNode primitiveRef => EmitPrimitiveType(primitiveRef.PrimitiveType),
            NamedSingleTypeRefSingleTypeRefNode namedRef => ExtractSpanText(namedRef.Name, source),
            _ => throw new InvalidOperationException(
                $"Unexpected TypeReferenceNode variant: {typeRef.First.GetType().Name}")
        };
    }

    private static string ExtractSpanText(Storm.Runtime.SyntaxNode node, string source)
    {
        var span = node.Span;
        if(span.Length > 0 && span.Start + span.Length <= source.Length)
        {
            return source.Substring(span.Start, span.Length);
        }

        return "";
    }

    private static string EmitPrimitiveType(PrimitiveTypeNode primitiveType)
    {
        return primitiveType switch
        {
            IntTypePrimitiveTypeNode => "int",
            UintTypePrimitiveTypeNode => "uint",
            LongTypePrimitiveTypeNode => "long",
            UlongTypePrimitiveTypeNode => "ulong",
            ShortTypePrimitiveTypeNode => "short",
            UshortTypePrimitiveTypeNode => "ushort",
            ByteTypePrimitiveTypeNode => "byte",
            SbyteTypePrimitiveTypeNode => "sbyte",
            FloatTypePrimitiveTypeNode => "float",
            DoubleTypePrimitiveTypeNode => "double",
            DecimalTypePrimitiveTypeNode => "decimal",
            BoolTypePrimitiveTypeNode => "bool",
            CharTypePrimitiveTypeNode => "char",
            StringTypePrimitiveTypeNode => "string",
            _ => "object",
        };
    }

    [Property(MaxTest = 100, Arbitrary = new[] { typeof(NewtypeParserPropertyTests) })]
    public Property Parsing_Newtype_ProducesCorrectAstStructure(NewtypeSourceScenario scenario)
    {
        var cu = ParsedSyntax.ParseFileOrFail(scenario.Source, "test.mist");
        var newtypeDecl = ExtractNewtypeDeclaration(cu);

        var nameMatches = newtypeDecl.Name.Lexeme == scenario.NewtypeName;

        var sourceTypeText = ExtractTypeReferenceText(newtypeDecl.SourceType, scenario.Source);
        var sourceTypeMatches = sourceTypeText == scenario.SourceTypeText;

        return (nameMatches && sourceTypeMatches).ToProperty()
            .Label($"Name match: {nameMatches}, SourceType match: {sourceTypeMatches}")
            .Label($"Source: {scenario.Source}")
            .Label($"Expected name: {scenario.NewtypeName}, Actual: {newtypeDecl.Name.Lexeme}")
            .Label($"Expected sourceType: {scenario.SourceTypeText}, Actual: {sourceTypeText}");
    }
}