using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class PurityModifierBindingTests
{
    [Theory]
    [InlineData("public class Box { public pure int M() { return 1; } }")]
    [InlineData("public struct Box { public pure int M() { return 1; } }")]
    [InlineData("public class Box { public static pure int M() { return 1; } }")]
    [InlineData("public struct Box { public pure readonly int M() { return 1; } }")]
    public void ProgramModel_PureOnAMemberImpliesReadonly(string declaration)
    {
        var modifiers = MethodNamed(TypeIn(declaration), "M").Modifiers;

        Assert.True(modifiers.IsPure);
        Assert.True(modifiers.IsReadonly);
        Assert.False(modifiers.IsLocal);
    }

    [Theory]
    [InlineData("public class Box { public local readonly int M() { return 1; } }")]
    [InlineData("public class Box { public readonly local int M() { return 1; } }")]
    public void ProgramModel_LocalReadonlyIsLocalAndReadonlyButNotPure(string declaration)
    {
        var modifiers = MethodNamed(TypeIn(declaration), "M").Modifiers;

        Assert.True(modifiers.IsLocal);
        Assert.True(modifiers.IsReadonly);
        Assert.False(modifiers.IsPure);
    }

    [Fact]
    public void ProgramModel_LocalAloneIsNeitherReadonlyNorPure()
    {
        var modifiers = MethodNamed(TypeIn("public class Box { public local int M() { return 1; } }"), "M").Modifiers;

        Assert.True(modifiers.IsLocal);
        Assert.False(modifiers.IsReadonly);
        Assert.False(modifiers.IsPure);
    }

    [Fact]
    public void ProgramModel_APureMemberOfALocalTypeIsPureRatherThanLocal()
    {
        var modifiers = MethodNamed(TypeIn("public local class Box { public pure int Q() { return 1; } }"), "Q").Modifiers;

        Assert.True(modifiers.IsPure);
        Assert.True(modifiers.IsReadonly);
        Assert.False(modifiers.IsLocal);
    }

    [Theory]
    [InlineData("pure int F(int x) { return x; } var r = F(1);")]
    [InlineData("local int F(int x) { return x; } var r = F(1);")]
    [InlineData("local readonly int F(int x) { return x; } var r = F(1);")]
    public void ProgramModel_ALocalFunctionCarriesItsPromise(string statement)
    {
        var fragments = new BindingFragments();
        var body = fragments.BindStatements(statement);

        Assert.Empty(fragments.Diagnostics.Admitted);
        var modifiers = body.Statements.OfType<LocalFunctionStatement>().Single().Function.Modifiers;

        Assert.Equal(statement.StartsWith("pure", StringComparison.Ordinal), modifiers.IsPure);
        Assert.Equal(statement.StartsWith("pure", StringComparison.Ordinal) || statement.Contains("readonly", StringComparison.Ordinal), modifiers.IsReadonly);
        Assert.Equal(statement.StartsWith("local", StringComparison.Ordinal), modifiers.IsLocal);
    }

    [Theory]
    [InlineData("public class Box { public pure local int M() { return 1; } }")]
    [InlineData("public class Box { public local pure int M() { return 1; } }")]
    [InlineData("public pure local class Box { }")]
    [InlineData("public local pure struct Box { }")]
    public void ProgramModel_PureAndLocalOnOneDeclarationAreRefused(string declaration)
    {
        AssertSingleError(declaration, "MIST0318");
    }

    [Theory]
    [InlineData("public class Box { public local static int S() { return 1; } }")]
    [InlineData("public class Box { public static local int S() { return 1; } }")]
    [InlineData("public class Box { public local Box() { } }")]
    public void ProgramModel_LocalRequiresAnInstance(string declaration)
    {
        AssertSingleError(declaration, "MIST0320");
    }

    [Theory]
    [InlineData("public class Box { public pure int Item; }")]
    [InlineData("public class Box { public local int Item; }")]
    [InlineData("public pure type Step = int;")]
    [InlineData("public pure type Meters = new Unit;")]
    [InlineData("public pure enum Color : int { Red = 1 }")]
    [InlineData("public class Box { public static local Box operator +(Box a, Box b) { return a; } }")]
    [InlineData("public class Box { public static local implicit operator int(Box b) { return 1; } }")]
    public void ProgramModel_PurityModifiersAreRefusedWhereNoScopeMakesThePromise(string declaration)
    {
        AssertSingleError(declaration, "MIST0321");
    }

    [Theory]
    [InlineData("public struct Box { public pure readonly int M() { return 1; } }")]
    [InlineData("public class Box { public readonly pure int M() { return 1; } }")]
    public void ProgramModel_ReadonlyBesidePureIsReportedAsImplied(string declaration)
    {
        var diagnostics = BindDeclaration(declaration).Diagnostics.Admitted;

        var info = Assert.Single(diagnostics, diagnostic => diagnostic.Number.Value == "MIST0319");
        Assert.Equal(DiagnosticSeverity.Info, info.Severity);
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    [Theory]
    [InlineData("public class Box { public pure int M() { return 1; } }")]
    [InlineData("public class Box { public local int M() { return 1; } }")]
    [InlineData("public class Box { public local readonly int M() { return 1; } }")]
    [InlineData("public class Box { public readonly local int M() { return 1; } }")]
    [InlineData("public class Box { public pure Box() { } }")]
    [InlineData("public class Box { public pure int P { get { return 1; } } }")]
    [InlineData("public class Box { public local int P { get { return 1; } } }")]
    [InlineData("public class Box { public local readonly int this[int i] { get { return i; } } }")]
    [InlineData("public class Box { public pure int this[int i] { get { return i; } } }")]
    [InlineData("public class Box { public static pure Box operator +(Box a, Box b) { return a; } }")]
    [InlineData("public class Box { public static pure implicit operator int(Box b) { return 1; } }")]
    [InlineData("public pure class Box { }")]
    [InlineData("public local class Box { }")]
    [InlineData("public local readonly class Box { }")]
    [InlineData("public readonly local class Box { }")]
    [InlineData("public pure struct Box { }")]
    [InlineData("public local struct Box { }")]
    [InlineData("public pure abstract Box { pure int M(); }")]
    [InlineData("public local abstract Box { local readonly int M(); }")]
    public void ProgramModel_AdmittedSpellingsReportNothing(string declaration)
    {
        Assert.Empty(BindDeclaration(declaration).Diagnostics.Admitted);
    }

    private static void AssertSingleError(string declaration, string id)
    {
        var error = Assert.Single(BindDeclaration(declaration).Errors());

        Assert.Equal(id, error.Number.Value);
    }

    private static ConcreteType TypeIn(string declaration)
    {
        var fragments = new BindingFragments();
        var node = Assert.IsType<BodyTypeTypeDeclarationNode>(ParsedSyntax.Parse(declaration, MistParser.WithPositions.ParseTypeDeclaration));
        var type = BuildConcrete(fragments, node);

        Assert.Empty(fragments.Errors());
        return type;
    }

    private static BindingFragments BindDeclaration(string declaration)
    {
        var fragments = new BindingFragments();
        var node = ParsedSyntax.Parse(declaration, MistParser.WithPositions.ParseTypeDeclaration);
        switch(node)
        {
            case BodyTypeTypeDeclarationNode { TypeBody.Keyword: AbstractKeywordTypeKeywordNode } body:
                var contract = new AbstractType(body.TypeBody.Name.Lexeme, "Probe", fragments.Types, null, body);
                fragments.Register(contract);
                new AbstractTypeBuilder(fragments.Builder, fragments.Builder.Resolver).Build(contract);
                break;
            case BodyTypeTypeDeclarationNode body:
                _ = BuildConcrete(fragments, body);
                break;
            case EnumTypeTypeDeclarationNode enumeration:
                _ = fragments.BuildEnum(enumeration.EnumDeclaration.Name.Lexeme, declaration);
                break;
            case TypeAliasTypeTypeDeclarationNode alias:
                _ = fragments.BuildAlias(alias.TypeAliasDeclaration.Name.Lexeme, declaration);
                break;
            case NewtypeTypeTypeDeclarationNode newtype:
                var copied = ParsedSyntax.Parse("public struct Unit { public int Value; }", MistParser.WithPositions.ParseTypeDeclaration);
                var clone = new StructType(newtype.NewtypeDeclaration.Name.Lexeme, "Probe", fragments.Types, null, copied)
                {
                    NewtypeDeclaration = newtype.NewtypeDeclaration,
                };
                new ConcreteTypeBuilder(fragments.Builder, fragments.Builder.Resolver).SetModifiers(clone);
                break;
            default:
                throw new InvalidOperationException($"Unexpected declaration {node.GetType().Name}.");
        }

        return fragments;
    }

    private static ConcreteType BuildConcrete(BindingFragments fragments, BodyTypeTypeDeclarationNode node)
    {
        var name = node.TypeBody.Name.Lexeme;
        return node.TypeBody.Keyword is StructKeywordTypeKeywordNode
            ? fragments.BuildConcrete(new StructType(name, "Probe", fragments.Types, null, node))
            : fragments.BuildConcrete(new ClassType(name, "Probe", fragments.Types, null, node));
    }

    private static Method MethodNamed(ConcreteType type, string name)
    {
        return type.MethodsList.Single(method => method.Name == name);
    }
}