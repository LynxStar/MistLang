// The base's T is bound by the derived declaration's base clause and only then by the receiver, so a
// closed base and a renamed one distinguish composition from a receiver-only substitution.

using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class InheritedGenericMethodTests
{
    [Theory]
    [InlineData("var got = box.Get();", "int")]
    [InlineData("var inner = renamed.Get();", "string")]
    [InlineData("var swapped = box.With(9);", "Container<int>")]
    [InlineData("var replaced = renamed.With(\"s\");", "Container<string>")]
    public void AnInheritedMethodAnswersThroughTheBaseClauseAndTheReceiver(string statement, string expected)
    {
        var call = Assert.IsType<InvocationExpression>(new Fixture().Types.Declare(statement).Initializer);

        Assert.NotNull(call.Method);
        Assert.Equal(expected, TypeDisplay.Mist(call.Type));
    }

    [Fact]
    public void AConformerDeclarationHidesTheSlotItImplements()
    {
        var f = new TypeResolutionFragments();
        var integer = f.Binding.Built.Type("Int32");
        var contract = new AbstractType("Transformable<>", "Probe", f.Binding.Types, null, null);
        var parameter = DeclarationFragments.Parameter(contract, contract.Scope, "T");
        _ = BindingFragments.Member(contract, "Transform", parameter, parameter);
        var doubler = HandBuiltModel.Class("Doubler");
        doubler.BaseAbstractTypes.Add(f.Binding.Built.Interner.GetOrCreateConstructedType(contract, [integer]));
        var implementation = BindingFragments.Member(doubler, "Transform", integer, integer);
        _ = f.Binding.Local("doubler", doubler);

        var call = Assert.IsType<InvocationExpression>(f.Declare("var doubled = doubler.Transform(21);").Initializer);

        Assert.Same(implementation, call.Method);
        Assert.DoesNotContain(f.Binding.Diagnostics.ToImmutableArray(), d => d.Number.Value == "MIST0386");
    }

    [Fact]
    public void ABareNameInsideTheDerivedTypeReachesTheInheritedMethod()
    {
        var f = new Fixture();
        var body = new BindingContext(new BodyScope(new MethodScope(f.Renamed.Scope)), f.Renamed.TypeParametersList[0]);

        var call = Assert.IsType<InvocationExpression>(PostfixBinder.BindPostfix(
            ParsedSyntax.Postfix("Get()"), body, f.Types.Binding.Builder));

        Assert.Empty(f.Types.Binding.Diagnostics.ToImmutableArray().Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Equal("Get", call.Method?.Name);
        Assert.Equal("U", TypeDisplay.Mist(call.Type));
    }

    private sealed class Fixture
    {
        public TypeResolutionFragments Types { get; } = new();

        public StructType Renamed { get; }

        public Fixture()
        {
            var f = Types.Binding;
            var interner = f.Built.Interner;
            var integer = f.Built.Type("Int32");
            var container = HandBuiltModel.Struct("Container<>");
            var value = DeclarationFragments.Parameter(container, container.Scope, "T");
            _ = BindingFragments.Member(container, "Get", value);
            _ = BindingFragments.Member(container, "With", interner.GetOrCreateConstructedType(container, [value]), value);

            var box = HandBuiltModel.Struct("IntBox");
            box.BaseType = interner.GetOrCreateConstructedType(container, [integer]);
            Renamed = HandBuiltModel.Struct("Renamed<>");
            var renamed = DeclarationFragments.Parameter(Renamed, Renamed.Scope, "U");
            Renamed.BaseType = interner.GetOrCreateConstructedType(container, [renamed]);

            _ = f.Local("box", box);
            _ = f.Local("renamed", interner.GetOrCreateConstructedType(Renamed, [f.Built.Type("String")]));
        }
    }
}