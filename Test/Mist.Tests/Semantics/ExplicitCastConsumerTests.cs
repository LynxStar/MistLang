using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ExplicitCastConsumerTests
{
    [Fact]
    public void ADependentDestinationKeepsBothCapturesInWrittenOrderAndRestoresTheOperandScope()
    {
        var f = new BindingFragments();
        var box = f.DeclareClass("Box<,>");
        foreach(var name in new[] { "N", "M" })
        {
            box.TypeParametersList.Add(new TypeParameter(name, box.TypeParametersList.Count, box.Scope, box)
            {
                IsDependent = true,
                Domain = f.Built.Type("Int32"),
            });
        }

        var first = f.Local("n", f.Built.Type("Int32"));
        var second = f.Local("m", f.Built.Type("Int32"));
        using var frame = f.Binding.PushTargetType(f.Built.Type("String"));

        var cast = f.BindExpression<CastExpression>("(Box<n, m>)0");

        Assert.Empty(f.Diagnostics.Admitted);
        Assert.Same(f.Built.Type("String"), f.Binding.TargetType);
        Assert.Equal(["n", "m"], cast.Captures.Select(capture => capture.Name));
        Assert.Same(Assert.IsType<LocalReferenceExpression>(first).Local, Assert.IsType<LocalReferenceExpression>(cast.Captures[0].Initializer).Local);
        Assert.Same(Assert.IsType<LocalReferenceExpression>(second).Local, Assert.IsType<LocalReferenceExpression>(cast.Captures[1].Initializer).Local);
        var destination = Assert.IsType<ConstructedType>(cast.TargetType);
        Assert.Same(cast.Captures[0].Value, destination.TypeArguments[0]);
        Assert.Same(cast.Captures[1].Value, destination.TypeArguments[1]);
        Assert.Same(destination, cast.Type);
    }

    [Fact]
    public void ASelectedConstructedOperatorKeepsItsClosingAndIsMarkedCalled()
    {
        var f = new BindingFragments();
        var box = f.DeclareClass("Box<>");
        var parameter = box.AddTypeParameter("T");
        var open = f.Built.Interner.GetOrCreateConstructedType(box, [parameter]);
        var conversion = new CastOperator(open, new Parameter("value", parameter), false, new MemberModifiers { IsStatic = true })
        {
            DeclaringType = box,
            Scope = new MethodScope(box.Scope) { IsStatic = true },
        };
        box.CastOperatorsList.Add(conversion);

        var cast = f.BindExpression<CastExpression>("(Box<int>)7");

        Assert.Empty(f.Diagnostics.Admitted);
        Assert.True(conversion.IsCalled);
        Assert.Same(conversion, cast.Operator);
        Assert.Same(f.Built.Type("Int32"), cast.OperatorClosing.Apply(parameter, f.Built.Interner));
        Assert.Contains(f.Built.Model.ConstructorConstraintClosures.MemberClosings,
            closing => ReferenceEquals(closing.Node, cast.Node));
    }
}