using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class NestedTypeResolutionTests
{
    [Fact]
    public void AStaticMemberOnANestedType_ResolvesThroughQualification()
    {
        AssertStaticCall(["Outer", "Inner"], "Read", "Outer.Inner.Read()");
    }

    [Fact]
    public void QualificationChainsThroughFourLevelsOfNesting()
    {
        AssertStaticCall(["Level1", "Level2", "Level3", "Level4"], "Depth", "Level1.Level2.Level3.Level4.Depth()");
    }

    [Fact]
    public void ATypeParameterReachedByMemberAccess_StaysAMemberAccess()
    {
        var f = new TypeResolutionFragments();
        _ = f.RegisterArray();
        _ = f.Binding.Local("numbers", f.Resolver.ConstructArray(f.Binding.Built.Type("Int32"), length: null));

        var bound = PostfixBinder.BindPostfix(ParsedSyntax.Postfix("numbers.Length"), f.Binding.Binding, f.Binding.Builder);

        _ = Assert.IsType<MemberAccessExpression>(bound);
    }

    [Fact]
    public void ANestedTypeIsRecordedOnItsDeclaringType()
    {
        var f = new BindingFragments();

        var result = Register(f, "public class Outer { public class Inner { } }");

        var outer = Assert.Single(result.Types);
        var nested = Assert.Single(outer.NestedTypes);
        Assert.Equal("Inner", nested.Name);
        Assert.Same(outer, nested.DeclaringType);
    }

    [Fact]
    public void ANestedTypeIsRegisteredUnderItsDottedPath()
    {
        var f = new BindingFragments();

        _ = Register(f, "public class Level1 { public class Level2 { public class Level3 { public class Level4 { } } } }");

        Assert.True(f.Built.Model.TypesByFQN.ContainsKey("Probe.Level1.Level2.Level3.Level4"));
    }

    [Fact]
    public void ANestedTypeSeesTheEnclosingTypesTypeParameters()
    {
        var f = new TypeResolutionFragments();
        var box = f.Generic("Box", "T");
        var node = ParsedSyntax.Parse("public class Wrapper { public T Item; }", MistParser.WithPositions.ParseTypeDeclaration);
        var wrapper = new ClassType("Wrapper", "Probe", box.Scope, box, node);
        var parameter = box.TypeParametersList[0];

        new ConcreteTypeBuilder(f.Binding.Builder, f.Resolver).Build(wrapper);

        Assert.Same(parameter, Assert.Single(wrapper.FieldsList).Type);
    }

    private static TypeBuilderResult Register(BindingFragments f, string text)
    {
        var node = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseCompilationUnit);
        return new TypeBuilder(f.Builder).Build(f.Types, "Probe", node, MistAssembly.Synthetic);
    }

    private static void AssertStaticCall(string[] path, string methodName, string text)
    {
        var f = new BindingFragments();
        var type = HandBuiltModel.Class(path[0]);
        f.Register(type);
        foreach(var name in path.Skip(1))
        {
            var nested = new ClassType(name, "Probe", type.Scope, type, null) { Modifiers = DeclarationFragments.Public };
            type.NestedTypes.Add(nested);
            _ = f.Built.Model.RegisterType(nested);
            type = nested;
        }

        var method = new Method(methodName, f.Built.Type("String"), [], DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = type,
        };
        type.MethodsList.Add(method);

        var call = Assert.IsType<InvocationExpression>(PostfixBinder.BindPostfix(ParsedSyntax.Postfix(text), f.Binding, f.Builder));

        Assert.Same(method, call.Method);
    }
}