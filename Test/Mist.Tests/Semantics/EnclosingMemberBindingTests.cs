using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class EnclosingMemberBindingTests
{
    private readonly HandBuiltModel built = new();
    private readonly DiagnosticBag diagnostics = new();
    private readonly BuilderContext context;
    private readonly ClassType outer;
    private readonly ClassType own;
    private readonly ConstructedType closing;
    private readonly CloneScope clone;

    // class Outer<T> { static T seed; static T Size; static T Next(); static T Echo<U>(); class Own { } }   type Mine = new Outer<int>.Own;
    public EnclosingMemberBindingTests()
    {
        context = new BuilderContext(built.Model, diagnostics, NullAmbientTypeProvider.Instance);
        _ = built.Model.RegisterType(built.Type("Int32"));
        outer = new ClassType("Outer<>", "Probe", new ProgramScope(built.Model), null, null);
        var parameter = new TypeParameter("T", 0, outer.Scope, outer);
        outer.TypeParametersList.Add(parameter);
        var modifiers = new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true };
        outer.FieldsList.Add(new Field("seed", parameter, OwnershipKind.Unrestricted, modifiers) { DeclaringType = outer });
        outer.PropertiesList.Add(new Property("Size", parameter, modifiers) { DeclaringType = outer });
        outer.MethodsList.Add(new Method("Next", parameter, [], modifiers) { DeclaringType = outer, Scope = outer.Scope });
        var echo = new Method("Echo", parameter, [], modifiers) { DeclaringType = outer, Scope = outer.Scope };
        echo.TypeParametersList.Add(new TypeParameter("U", 0, outer.Scope, outer));
        outer.MethodsList.Add(echo);
        own = new ClassType("Own", "Probe", outer.Scope, outer, null);
        outer.NestedTypes.Add(own);
        closing = built.Interner.GetOrCreateConstructedType(outer, [built.Type("Int32")]);
        clone = new CloneScope(outer.Scope, own, new Scope(null)) { Clone = HandBuiltModel.Class("Mine"), Arguments = [], Enclosing = closing };
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("seed")]
    [InlineData("Size")]
    public void ABareStaticOfTheTypeAroundACloneSource_IsReadThroughThatTypeAtItsArgument(string name)
    {
        var read = Assert.IsType<MemberAccessExpression>(IdentifierBinder.BindIdentifier(BindingFragments.Identifier(name), Within(clone), context));

        Assert.Same(closing, Assert.IsType<TypeReferenceExpression>(read.Receiver).ReferencedType);
        Assert.Same(built.Type("Int32"), read.Type);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ABareStaticMethodOfTheTypeAroundACloneSource_IsAGroupOnThatType()
    {
        var group = Assert.IsType<MethodGroupExpression>(IdentifierBinder.BindIdentifier(BindingFragments.Identifier("Next"), Within(clone), context));

        Assert.Same(closing, Assert.IsType<TypeReferenceExpression>(group.Receiver).ReferencedType);
        Assert.Same(closing, group.ReceiverConstructed);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACallStatingItsTypeArgumentsOnABareStaticAroundACloneSource_IsMadeOnThatType()
    {
        var call = Assert.IsType<InvocationExpression>(PostfixBinder.BindGenericInvocation(
            new GenericInvocationExpressionPrimaryNode { Name = BindingFragments.Token("Echo"), TypeArgs = BindingFragments.TypeArguments("Int32") },
            Within(clone), context));

        Assert.Same(closing, Assert.IsType<TypeReferenceExpression>(Assert.IsType<MemberAccessExpression>(call.Receiver).Receiver).ReferencedType);
        Assert.Same(built.Type("Int32"), call.Type);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ATypeNamedInABodyBoundForAConstruction_IsClosedByTheTypesAroundThatConstruction()
    {
        var source = built.Interner.GetOrCreateConstructedType(own, [], closing);

        Assert.Same(closing, context.Resolver.EnclosingConstruction(own, new ConstructionScope(own.Scope, source)));
        Assert.Null(context.Resolver.EnclosingConstruction(own, own.Scope));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ATypeNamedInABodyBoundForAConstructionOfAGenericClone_IsClosedByTheConstructionsArgument()
    {
        var mine = new ClassType("Mine<>", "Probe", new Scope(null), null, null);
        var parameter = new TypeParameter("V", 0, mine.Scope, mine);
        mine.TypeParametersList.Add(parameter);
        var around = new CloneScope(outer.Scope, own, new Scope(null))
        {
            Clone = mine,
            Arguments = [],
            Enclosing = built.Interner.GetOrCreateConstructedType(outer, [parameter]),
        };
        var source = built.Interner.GetOrCreateConstructedType(mine, [built.Type("Int32")]);

        Assert.Same(closing, context.Resolver.EnclosingConstruction(own, new ConstructionScope(around, source)));
    }

    private static BindingContext Within(Scope scope)
    {
        return new BindingContext(new BodyScope(scope), null);
    }
}