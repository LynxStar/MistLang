using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

// Tier 2: directly settle hand-built method groups against function slots and report refusals.
[Trait("Tier", "2")]
public sealed class MethodGroupBindingRefusalTests
{
    [Theory]
    [InlineData("generic-method-group-the-target-cannot-close", 2)]
    [InlineData("generic-method-value-with-type-arguments-it-cannot-take", 3)]
    [InlineData("method-group-with-no-function-target", 1)]
    public void TargetMustCloseExactlyTheDeclaredSignature(string refusal, int expectedCount)
    {
        var f = new BindingFragments();
        var intType = f.Built.Type("Int32");
        var longType = f.Built.Type("Int64");
        if(refusal == "method-group-with-no-function-target")
        {
            refuse(f.Function("Twice", intType, intType), intType);
        }
        else if(refusal == "generic-method-group-the-target-cannot-close")
        {
            var first = f.Function("First", intType);
            var parameter = BindingFragments.Parameter(first, "T");
            first = generic("First", parameter, parameter, parameter);
            first.TypeParametersList.Add(parameter);
            refuse(first, new FunctionType([intType, longType], longType));
            var either = f.Function("Either", intType);
            var t = BindingFragments.Parameter(either, "T");
            var r = BindingFragments.Parameter(either, "R");
            either.ParametersList.Add(new Parameter("value", f.Built.Interner.GetOrCreateUnionType([t, r])));
            refuse(either, new FunctionType([f.Built.Interner.GetOrCreateUnionType([intType, f.Built.Type("String")])], intType));
            _ = Assert.IsType<FunctionReferenceExpression>(MethodGroupConversion.Convert(Group(first), new FunctionType([intType, intType], intType), f.Built.Interner));
        }
        else
        {
            var prototype = f.Function("Same", intType);
            var t = BindingFragments.Parameter(prototype, "T");
            var same = generic("Same", t, t);
            same.TypeParametersList.Add(t);
            refuse(same, new FunctionType([intType], intType), [intType, f.Built.Type("String")]);
            refuse(same, new FunctionType([longType], longType), [intType]);
            var good = Group(same, [intType]);
            _ = Assert.IsType<FunctionReferenceExpression>(MethodGroupConversion.Convert(good, new FunctionType([intType], intType), f.Built.Interner));
            var owner = HandBuiltModel.Class("Api");
            owner.FieldsList.Add(new Field("Count", intType, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = owner });
            _ = f.Local("api", owner);
            var nonMethod = BindingFragments.At<GenericMethodGroupSuffixPostfixSuffixNode>();
            nonMethod.Name = BindingFragments.Token("Count");
            nonMethod.TypeArgs = BindingFragments.TypeArguments("Int32");
            _ = f.Bind(BindingFragments.Identifier("api"), nonMethod);
        }

        var diagnostics = f.Diagnostics.ToImmutableArray();
        Assert.Equal(expectedCount, diagnostics.Length);
        Assert.All(diagnostics.Take(refusal == "generic-method-value-with-type-arguments-it-cannot-take" ? 2 : expectedCount), diagnostic =>
        {
            Assert.Equal("MIST0387", diagnostic.Number.Value);
            Assert.Equal(31, diagnostic.Position().Start.Column);
        });
        if(refusal == "generic-method-value-with-type-arguments-it-cannot-take")
        {
            Assert.Equal("MIST0388", diagnostics[2].Number.Value);
        }

        void refuse(Method method, IMistType target, IReadOnlyList<IMistType>? stated = null)
        {
            var settled = MethodGroupConversion.Settle([Group(method, stated)], [new Parameter("callback", target)], TypeSubstitution.Empty, f.Builder);
            _ = Assert.IsType<ErrorExpression>(Assert.Single(settled));
        }

        Method generic(string name, IMistType returns, params IMistType[] parameters)
        {
            return f.Function(name, returns, parameters);
        }
    }

    [Fact]
    public void MissingSelectedParameterSilencesAGroupWhoseCallAlreadyFailed()
    {
        var f = new BindingFragments();
        var settled = MethodGroupConversion.Settle([Group(f.Function("Twice", f.Built.Type("Int32"), f.Built.Type("Int32")))], null, TypeSubstitution.Empty, f.Builder);
        _ = Assert.IsType<ErrorExpression>(Assert.Single(settled));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(false, "it is computed", "MIST0178")]
    [InlineData(true, "it is computed", "MIST0178")]
    [InlineData(false, null, null)]
    [InlineData(true, null, null)]
    public void AnOverloadedGroupSaysWhyAnEnumCannotFillItsBound(bool stated, string? obstacle, string? expected)
    {
        var f = new BindingFragments();
        var (mode, group) = EnumGroup(f, obstacle, stated);

        var settled = MethodGroupConversion.Settle(
            [group], [new Parameter("callback", new FunctionType([mode], f.Built.Type("String")))], TypeSubstitution.Empty, f.Builder);

        Assert.Equal(expected is null, Assert.Single(settled) is FunctionReferenceExpression);
        var reported = f.Diagnostics.ToImmutableArray().SingleOrDefault();
        Assert.Equal(expected, reported?.Number.Value);
        Assert.Equal(expected is not null, reported?.Message.EndsWith("because it is computed.", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void AnOverloadedGroupThatMissesItsTargetIsNotBlamedOnTheEnum()
    {
        var f = new BindingFragments();
        var (_, group) = EnumGroup(f, "it is computed", stated: true);

        _ = MethodGroupConversion.Settle(
            [group], [new Parameter("callback", new FunctionType([f.Built.Type("Int32")], f.Built.Type("String")))], TypeSubstitution.Empty, f.Builder);

        Assert.Equal("MIST0387", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACallGivenARefusedGroupKeepsTheReason(bool inferred)
    {
        var f = new BindingFragments();
        var (text, number) = (f.Built.Type("String"), f.Built.Type("Int32"));
        var (mode, group) = EnumGroup(f, "it is computed", stated: false);
        List<Method> candidates = [];
        if(inferred)
        {
            var apply = f.Function("Apply", f.Built.Type("Void"));
            var (input, result) = (BindingFragments.Parameter(apply, "T"), BindingFragments.Parameter(apply, "R"));
            apply.ParametersList.AddRange([new Parameter("value", input), new Parameter("callback", new FunctionType([input], result))]);
            candidates.Add(apply);
        }
        else
        {
            candidates.AddRange([
                f.Function("Take", text, mode, new FunctionType([number], text)), f.Function("Take", text, mode, new FunctionType([mode], text))]);
        }

        var choice = OverloadResolution.Select(candidates, [HandBuiltModel.Literal(mode), group], null, null, f.Built.Interner);

        Assert.Null(choice.Selected);
        Assert.Equal("it is computed", choice.RefusedEnum?.Reason);
        Assert.Same(group.Node, choice.RefusedEnum?.Node);
    }

    [Theory]
    [InlineData(true, "it is computed", true)]
    [InlineData(false, "it is computed", true)]
    [InlineData(true, null, true)]
    [InlineData(false, null, true)]
    [InlineData(true, "it is computed", false)]
    [InlineData(false, "it is computed", false)]
    public void TupleGroupRefusalRequiresTheOtherElementToFit(bool stated, string? obstacle, bool fits)
    {
        var f = new BindingFragments();
        var (text, number) = (f.Built.Type("String"), f.Built.Type("Int32"));
        var (mode, group) = EnumGroup(f, obstacle, stated);
        var value = HandBuiltModel.Literal(fits ? number : text);
        var tuple = new TupleLiteralExpression(HandBuiltModel.Node(), [group, value], [null, null], new TupleType([group.Type, value.Type]));
        var takeMode = f.Function("Take", text, new TupleType([new FunctionType([mode], text), number]));
        var takeNumber = f.Function("Take", text, new TupleType([new FunctionType([number], text), number]));

        var choice = OverloadResolution.Select([takeNumber, takeMode], [tuple], null, null, f.Built.Interner);

        Assert.Same(obstacle is null ? takeMode : null, choice.Selected);
        Assert.Equal(fits ? obstacle : null, choice.RefusedEnum?.Reason);
        Assert.Same(fits && obstacle is not null ? group.Node : null, choice.RefusedEnum?.Node);
    }

    private static (EnumType Mode, MethodGroupExpression Group) EnumGroup(BindingFragments f, string? obstacle, bool stated)
    {
        var mode = HandBuiltModel.Enum("Mode", f.Built.Type("Int32"));
        mode.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        mode.WhyNotAmbient = () => obstacle;
        var owner = HandBuiltModel.Class("Q");
        var system = new ClassType("Enum", "System", null, null, null) { Assembly = MistAssembly.Ambient, IsAbstract = true };
        var other = new AbstractType("IFoo", "A", new Scope(null), null, null);

        return (mode, new MethodGroupExpression(HandBuiltModel.Node(30), null, "Three", [declare(system), declare(other)], null)
        {
            StatedTypeArguments = stated ? [mode] : null,
        });

        Method declare(IMistType bound)
        {
            var item = new TypeParameter("T", 0, new Scope(null), null);
            item.ConstraintsList.Add(new TypeConstraint(bound));
            var method = DeclarationFragments.Method(owner, "Three", f.Built.Type("String"), item);
            method.TypeParametersList.Add(item);
            method.ConstraintOverloadName = $"Three{owner.MethodsList.Count}";
            return method;
        }
    }

    private static MethodGroupExpression Group(Method method, IReadOnlyList<IMistType>? stated = null)
    {
        return new(HandBuiltModel.Node(30), null, method.Name, [method], null)
        {
            StatedTypeArguments = stated,
        };
    }
}