using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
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
    private readonly ClassType near;
    private readonly ClassType box;
    private readonly EnumType level;

    // class Outer<T> { static T seed; static T Size { get; } static T Next(); static T Echo<U>(); class Own { } class Box { static T held; } enum Level { Low } }   type Mine = new Outer<int>.Own;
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
        near = new ClassType("Near", "Probe", outer.Scope, outer, null);
        box = new ClassType("Box", "Probe", outer.Scope, outer, null) { Modifiers = modifiers with { IsStatic = false } };
        box.FieldsList.Add(new Field("held", parameter, OwnershipKind.Unrestricted, modifiers) { DeclaringType = box });
        level = new EnumType("Level", "Probe", outer.Scope, outer, null) { Modifiers = box.Modifiers };
        level.MembersList.Add(new EnumMember("Low", false, null));
        outer.NestedTypes.AddRange([box, level]);
        closing = built.Interner.GetOrCreateConstructedType(outer, [built.Type("Int32")]);
        clone = new CloneScope(outer.Scope, own, new Scope(null)) { Clone = HandBuiltModel.Class("Mine"), Arguments = [], Enclosing = closing };
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ABareStaticFieldOfTheTypeAroundACloneSource_StaysThatFieldAndIsWrittenThroughTheTypeAtItsArgument()
    {
        var read = Assert.IsType<FieldReferenceExpression>(IdentifierBinder.BindIdentifier(BindingFragments.Identifier("seed"), Within(clone), context));

        Assert.Same(outer.FieldsList[0], read.Field);
        Assert.Same(closing, WrittenOn(read.Through));
        Assert.Same(built.Type("Int32"), read.Type);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ABareStaticPropertyOfTheTypeAroundACloneSource_StaysThatPropertyAndIsWrittenThroughTheTypeAtItsArgument()
    {
        var read = Assert.IsType<PropertyReferenceExpression>(IdentifierBinder.BindIdentifier(BindingFragments.Identifier("Size"), Within(clone), context));

        Assert.Same(outer.PropertiesList[0], read.Property);
        Assert.Same(closing, WrittenOn(read.Through));
        Assert.Same(built.Type("Int32"), read.Type);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void ABareStaticInACloneDeclaredInsideTheTypeThatAnswers_IsWrittenThroughThatTypeInAConversionOrOverAnotherClosing(bool converts, bool isOwn)
    {
        var enclosing = isOwn ? built.Interner.GetOrCreateConstructedType(outer, [outer.TypeParametersList[0]]) : closing;
        var near = new CloneScope(outer.Scope, own, new Scope(null)) { Clone = new ClassType("Near", "Probe", outer.Scope, outer, null), Arguments = [], Enclosing = enclosing };
        var conversion = new CastOperator(own, new Parameter("value", near.Clone), isImplicit: false, new MemberModifiers { IsStatic = true });
        Scope scope = converts ? new ConversionScope(near) { Conversion = conversion } : near;

        var read = Assert.IsType<FieldReferenceExpression>(IdentifierBinder.BindIdentifier(BindingFragments.Identifier("seed"), Within(scope), context));

        Assert.Same(converts || !isOwn ? enclosing : null, WrittenOn(read.Through));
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

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Own", false)]
    [InlineData("Near", true)]
    public void ACloneDeclaredInsideTheGenericAroundItsSource_IsClosedByTheSourcesArgumentOnlyWhereItsOwnNameIsWritten(string written, bool isClosed)
    {
        var near = new ClassType("Near", "Probe", outer.Scope, outer, null);
        var around = new CloneScope(outer.Scope, own, new Scope(null)) { Clone = near, Arguments = [], Enclosing = closing };

        Assert.Same(isClosed ? closing : null, context.Resolver.EnclosingConstruction(near, around, written));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Level", true)]
    [InlineData("Box", true)]
    [InlineData("Own", true)]
    [InlineData("Level", false)]
    [InlineData("Box", false)]
    public void ANestedTypeNamedBareInACloneBody_IsClosedAsTheSourceIsExceptTheSourceItself(string written, bool isApart)
    {
        var near = CloneWithin(isApart ? closing : built.Interner.GetOrCreateConstructedType(outer, [outer.TypeParametersList[0]]));

        var named = Assert.IsType<TypeReferenceExpression>(IdentifierBinder.BindIdentifier(BindingFragments.Identifier(written), Within(near), context)).ReferencedType;

        Assert.Same(isApart && written != "Own" ? closing : null, (named as ConstructedType)?.Enclosing);
        Assert.Same(written switch { "Own" => near.Clone, "Box" => box, _ => level }, (named as ConstructedType)?.Definition ?? named);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AStaticOfANestedTypeNamedBareInACloneBody_IsReadFromThatTypeAtTheSourcesArgument()
    {
        var read = Assert.IsType<MemberAccessExpression>(ExpressionBinder.BindExpression(
            BindingFragments.Expression(BindingFragments.Identifier("Box"), new MemberAccessSuffixPostfixSuffixNode { Name = BindingFragments.Token("held") }),
            Within(CloneWithin(closing)), context));

        Assert.Same(closing, Assert.IsType<ConstructedType>(WrittenOn(read)).Enclosing);
        Assert.Same(built.Type("Int32"), read.Type);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AVariantPatternInACloneBody_TestsForTheEnumAtTheSourcesArgument()
    {
        var primary = BindingFragments.At<BareTypePatternPrimaryPatternNode>();
        primary.Type = new TypeReferenceNode
        {
            First = new NamedSingleTypeRefSingleTypeRefNode
            {
                Name = new QualifiedIdentifierNode { IDENTIFIER = BindingFragments.Token("Level"), IDENTIFIERs = [BindingFragments.Token("Low")] },
            },
        };
        var held = built.Interner.GetOrCreateConstructedType(level, [], closing);
        var pattern = new PatternNode
        {
            OrPattern = new OrPatternNode { Left = new AndPatternNode { Left = new DirectPatternUnaryPatternNode { Primary = primary } } },
        };

        var tested = Assert.IsType<ComparisonPattern>(PatternBinder.Bind(pattern, held, Within(CloneWithin(closing)), context));

        Assert.Same(held, tested.Bound.Type);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ANestedTypeInheritedFromAClosedBase_IsClosedAsThatBaseIs()
    {
        var derived = new ClassType("Derived", "Probe", new ProgramScope(built.Model), null, null) { BaseType = closing };

        var named = Assert.IsType<TypeReferenceExpression>(IdentifierBinder.BindIdentifier(BindingFragments.Identifier("Box"), Within(derived.Scope), context));

        Assert.Same(closing, Assert.IsType<ConstructedType>(named.ReferencedType).Enclosing);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("another closing")]
    [InlineData("its own closing")]
    [InlineData("no base")]
    public void ABareNestedTypeNamedInAClassNestedBesideIt_IsClosedByTheBaseItIsInheritedThrough(string basis)
    {
        var beside = new ClassType("Beside", "Probe", outer.Scope, outer, null)
        {
            BaseType = basis switch
            {
                "another closing" => closing,
                "its own closing" => built.Interner.GetOrCreateConstructedType(outer, outer.TypeParametersList),
                _ => null,
            },
        };
        outer.NestedTypes.Add(beside);

        var named = Assert.IsType<TypeReferenceExpression>(IdentifierBinder.BindIdentifier(BindingFragments.Identifier("Own"), Within(beside.Scope), context));

        Assert.Same(basis == "another closing" ? built.Interner.GetOrCreateConstructedType(own, [], closing) : own, named.ReferencedType);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    private CloneScope CloneWithin(ConstructedType enclosing)
    {
        return new CloneScope(outer.Scope, own, new Scope(null)) { Clone = near, Itself = near, Arguments = [], Enclosing = enclosing };
    }

    private static IMistType? WrittenOn(MemberAccessExpression? access)
    {
        return (access?.Receiver as TypeReferenceExpression)?.ReferencedType;
    }

    private static BindingContext Within(Scope scope)
    {
        return new BindingContext(new BodyScope(scope), null);
    }
}