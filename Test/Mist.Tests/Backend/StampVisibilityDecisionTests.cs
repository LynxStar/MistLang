using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.GenericDefaultShapes;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Backend;

public sealed class StampVisibilityDecisionTests
{
    private readonly GenericDefaultShapes shapes = new();

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(Accessibility.Public, true)]
    [InlineData(Accessibility.Internal, true)]
    [InlineData(Accessibility.Private, false)]
    [InlineData(Accessibility.Protected, false)]
    public void NestedType_IsNameableFromTheTopLevelOnlyThroughAPublicOrInternalLink(Accessibility link, bool nameable)
    {
        var inner = Nested("Inner", Top("Outer"), link);

        Assert.Equal(nameable, StampVisibility.Nameable(inner));
        Assert.Equal<ConcreteType>(nameable ? [] : [inner], StampVisibility.Hidden(inner));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(Accessibility.Private)]
    [InlineData(Accessibility.Protected)]
    public void PublicType_BehindAHiddenDeclaringLink_IsHiddenItself(Accessibility outerLink)
    {
        var middle = Nested("Middle", Top("Outer"), outerLink);
        var inner = Nested("Inner", Nested("Between", middle, Accessibility.Public), Accessibility.Public);

        Assert.False(StampVisibility.Nameable(inner));
        Assert.Equal<ConcreteType>([inner], StampVisibility.Hidden(inner));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ConstructedType_IsHiddenByAHiddenTypeArgument()
    {
        var hidden = Nested("Hidden", Top("Program"), Accessibility.Private);
        var box = shapes.Box(isStruct: true);

        Assert.True(StampVisibility.Nameable(Construct(box, Top("Seven"))));
        Assert.Equal<ConcreteType>([hidden], StampVisibility.Hidden(Construct(box, Construct(box, hidden))));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ConstructedType_IsHiddenByAHiddenDefinition()
    {
        var cell = Nested("Cell", Top("Program"), Accessibility.Private);
        _ = Parameter(cell);

        Assert.Equal<ConcreteType>([cell], StampVisibility.Hidden(Construct(cell, Top("Seven"))));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void Tuple_IsHiddenByAHiddenElement()
    {
        var hidden = Nested("Hidden", Top("Program"), Accessibility.Private);

        Assert.True(StampVisibility.Nameable(new TupleType([shapes.Integer, Top("Seven")])));
        Assert.Equal<ConcreteType>([hidden], StampVisibility.Hidden(new TupleType([shapes.Integer, hidden])));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void BodyWithoutATrackedEnclosingType_IsTrustedOnItsMention()
    {
        var middle = Nested("Middle", Top("Outer"), Accessibility.Private);
        var inner = Nested("Inner", middle, Accessibility.Private);

        Assert.True(StampVisibility.Reaches(null, inner));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void BodyInsideTheHidingType_ReachesItsPrivateNestedType()
    {
        var program = Top("Program");
        var hidden = Nested("Hidden", program, Accessibility.Private);
        var sibling = Nested("Sibling", program, Accessibility.Public);
        var generic = Top("Generic");
        var cell = Nested("Cell", generic, Accessibility.Private);
        _ = Parameter(generic);

        Assert.True(StampVisibility.Reaches(program, hidden));
        Assert.True(StampVisibility.Reaches(sibling, hidden));
        Assert.True(StampVisibility.Reaches(Construct(generic, shapes.Integer), cell));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void BodyOutsideTheHidingType_DoesNotReachItsPrivateNestedType()
    {
        var hidden = Nested("Hidden", Top("Program"), Accessibility.Private);

        Assert.False(StampVisibility.Reaches(Top("Other"), hidden));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void BodyOfADerivedType_ReachesAProtectedNestedTypeButNotAPrivateOne()
    {
        var ancestor = HandBuiltModel.Class("Base");
        var generic = HandBuiltModel.Class("Generic<>");
        _ = Parameter(generic);
        var derived = HandBuiltModel.Class("Derived");
        derived.BaseType = ancestor;
        var closed = HandBuiltModel.Class("Closed");
        closed.BaseType = Construct(generic, shapes.Integer);
        var guarded = Nested("Guarded", ancestor, Accessibility.Protected);

        Assert.True(StampVisibility.Reaches(ancestor, guarded));
        Assert.True(StampVisibility.Reaches(derived, guarded));
        Assert.True(StampVisibility.Reaches(Nested("Inner", derived, Accessibility.Public), guarded));
        Assert.True(StampVisibility.Reaches(closed, Nested("Cell", generic, Accessibility.Protected)));
        Assert.False(StampVisibility.Reaches(derived, Nested("Secret", ancestor, Accessibility.Private)));
        Assert.False(StampVisibility.Reaches(derived, Nested("Low", guarded, Accessibility.Protected)));
        Assert.False(StampVisibility.Reaches(Top("Other"), guarded));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void EveryHiddenLink_MustEncloseTheBody()
    {
        var outer = Top("Outer");
        var middle = Nested("Middle", outer, Accessibility.Private);
        var inner = Nested("Inner", middle, Accessibility.Private);

        Assert.False(StampVisibility.Reaches(outer, inner));
        Assert.True(StampVisibility.Reaches(middle, inner));
        Assert.False(StampVisibility.Reaches(Top("Other"), Nested("Exposed", middle, Accessibility.Public)));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void Mentioned_FindsAHiddenTypeInsideANestedExpressionsConstructedType()
    {
        var hidden = Nested("Hidden", Top("Program"), Accessibility.Private);
        var call = new InvocationExpression(
            HandBuiltModel.Node(), Reference(Generic("Take"), []), [new DefaultExpression(HandBuiltModel.Node(), Construct(shapes.Box(isStruct: true), hidden))],
            shapes.Integer, null, null);

        Assert.Equal<ConcreteType>([hidden], StampVisibility.Mentioned(Body(call)));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void Mentioned_FindsAHiddenTypeArgumentOfAGenericMethodReference()
    {
        var hidden = Nested("Hidden", Top("Program"), Accessibility.Private);

        Assert.Equal<ConcreteType>([hidden], StampVisibility.Mentioned(Body(Reference(Generic("Blank"), [hidden]))));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void Mentioned_FindsAHiddenTypeArgumentOfAGenericMemberCall()
    {
        var hidden = Nested("Hidden", Top("Program"), Accessibility.Private);
        var access = new MemberAccessExpression(
            HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), Top("Program")), "Blank", shapes.Integer, [hidden]);

        Assert.Equal<ConcreteType>([hidden], StampVisibility.Mentioned(Body(access)));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TopLevelRegistrar_NamesThePublicInstantiationButNotThePrivateNestedOne()
    {
        var model = new ProgramModelClass();
        var hidden = Nested("Hidden", Top("Program"), Accessibility.Private);
        _ = Slot(hidden, "Y", shapes.Integer, HandBuiltModel.Literal(shapes.Integer, 9L));
        var seven = shapes.Type("Seven", isStruct: true);
        _ = Slot(seven, "Y", shapes.Integer, HandBuiltModel.Literal(shapes.Integer, 7L));
        var blank = Generic("Blank");
        model.GenericCalls.Record(blank, [seven]);
        model.GenericCalls.Record(blank, [hidden]);
        var runtime = new CSharpWriter();

        using(StorageStamping.Enter(model))
        {
            _ = StorageStamping.Fill(blank.TypeParametersList[0], onStack: false);
            StorageStamping.Emit(runtime);
        }

        Assert.Contains("if(type == typeof(Seven))", runtime.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Hidden", runtime.ToString(), StringComparison.Ordinal);
    }

    private static StructType Top(string name)
    {
        return Nested(name, null, Accessibility.Public);
    }

    private static StructType Nested(string name, MistType? declaringType, Accessibility link)
    {
        return new StructType(name, "Probe", new Scope(null), declaringType, null)
        {
            Modifiers = new MemberModifiers { Accessibility = link },
        };
    }

    private Method Generic(string name)
    {
        var method = new Method(name, shapes.Integer, [], new MemberModifiers { IsStatic = true });
        var parameter = new TypeParameter("T", 0, new Scope(null), null) { DeclaringMethod = method };
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        method.TypeParametersList.Add(parameter);
        return method;
    }

    private static MethodReferenceExpression Reference(Method method, IReadOnlyList<IMistType> typeArguments)
    {
        return new MethodReferenceExpression(HandBuiltModel.Node(), method, typeArguments);
    }

    private static Block Body(Expression expression)
    {
        return HandBuiltModel.Block(new ExpressionStatement(expression));
    }
}