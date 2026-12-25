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
        Assert.Equal<DeclaredType>(nameable ? [] : [inner], StampVisibility.Hidden(inner));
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
        Assert.Equal<DeclaredType>([inner], StampVisibility.Hidden(inner));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("itself")]
    [InlineData("argument")]
    [InlineData("tuple")]
    [InlineData("union")]
    [InlineData("function")]
    [InlineData("refinement")]
    public void HiddenEnum_HidesEveryTypeSpelledWithIt(string shape)
    {
        foreach(var link in new[] { Accessibility.Public, Accessibility.Private, Accessibility.Protected })
        {
            var mode = new EnumType("Mode", "Probe", new Scope(null), Top("Outer"), null) { Modifiers = new MemberModifiers { Accessibility = link } };
            IMistType spelled = shape switch
            {
                "argument" => Construct(shapes.Box(isStruct: true), mode),
                "tuple" => new TupleType([shapes.Integer, mode]),
                "union" => new UnionType([shapes.Integer, mode]),
                "function" => new FunctionType([mode], shapes.Integer),
                "refinement" => HandBuiltModel.Refined(mode, "Some"),
                _ => mode,
            };

            Assert.Equal<DeclaredType>(link == Accessibility.Public ? [] : [mode], StampVisibility.Hidden(spelled));
            Assert.Equal(link != Accessibility.Private, StampVisibility.Reaches(new ClassType("Derived", "Probe", new Scope(null), null, null) { BaseType = mode.DeclaringType }, mode));
        }
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ConstructedType_IsHiddenByAHiddenTypeArgument()
    {
        var hidden = Nested("Hidden", Top("Program"), Accessibility.Private);
        var box = shapes.Box(isStruct: true);

        Assert.True(StampVisibility.Nameable(Construct(box, Top("Seven"))));
        Assert.Equal<DeclaredType>([hidden], StampVisibility.Hidden(Construct(box, Construct(box, hidden))));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(Accessibility.Public, true)]
    [InlineData(Accessibility.Private, false)]
    public void EnumArgument_IsHiddenByItsOwnLink(Accessibility link, bool nameable)
    {
        var program = Top("Program");
        var mode = new EnumType("Mode", "Probe", new Scope(null), program, null) { Modifiers = new MemberModifiers { Accessibility = link } };
        var box = Construct(shapes.Box(isStruct: true), mode);

        Assert.Equal(nameable, StampVisibility.Nameable(box));
        Assert.True(StampVisibility.Reaches(program, mode));
        Assert.Equal(nameable, StampVisibility.Reaches(Top("Other"), mode));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ConstructedType_IsHiddenByAHiddenDefinition()
    {
        var cell = Nested("Cell", Top("Program"), Accessibility.Private);
        _ = Parameter(cell);

        Assert.Equal<DeclaredType>([cell], StampVisibility.Hidden(Construct(cell, Top("Seven"))));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void Tuple_IsHiddenByAHiddenElement()
    {
        var hidden = Nested("Hidden", Top("Program"), Accessibility.Private);

        Assert.True(StampVisibility.Nameable(new TupleType([shapes.Integer, Top("Seven")])));
        Assert.Equal<DeclaredType>([hidden], StampVisibility.Hidden(new TupleType([shapes.Integer, hidden])));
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
    public void NestedType_IsHiddenByAHiddenArgumentOfItsEnclosingClosing()
    {
        var hidden = Nested("Hidden", Top("Program"), Accessibility.Private);
        var generic = Top("Generic");
        _ = Parameter(generic);
        var open = Nested("Open", generic, Accessibility.Public);

        Assert.Equal<DeclaredType>([hidden], StampVisibility.Hidden(new ConstructedType(open, [], Construct(generic, hidden))));
        Assert.True(StampVisibility.Nameable(new ConstructedType(open, [], Construct(generic, shapes.Integer))));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void PublicType_NestedInAGenericStillOpen_IsHidden()
    {
        var generic = Top("Generic");
        _ = Parameter(generic);
        var bare = Nested("Bare", generic, Accessibility.Public);
        var coin = Nested("Coin", generic, Accessibility.Public);
        _ = Parameter(coin);
        var derived = Top("Derived");
        var carried = Parameter(derived, "U");

        Assert.Equal<DeclaredType>([bare], StampVisibility.Hidden(bare));
        Assert.Equal<DeclaredType>([coin], StampVisibility.Hidden(Construct(coin, shapes.Integer)));
        Assert.Equal<DeclaredType>([bare], StampVisibility.Hidden(new ConstructedType(bare, [], Construct(generic, carried))));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void APublicTypeNestedInAnOpenGeneric_IsRegisteredByTheBodyThatMentionsItAndNotByTheRegistrar()
    {
        var model = new ProgramModelClass();
        var generic = HandBuiltModel.Class("Generic<>");
        _ = Parameter(generic);
        var disc = Nested("Disc", generic, Accessibility.Public);
        _ = Slot(disc, "Y", shapes.Integer, HandBuiltModel.Literal(shapes.Integer, 9L));
        var blank = Generic("Blank");
        model.GenericCalls.Record(blank, [disc]);
        var runtime = new CSharpWriter();

        using(StorageStamping.Enter(model))
        {
            _ = StorageStamping.Fill(blank.TypeParametersList[0], onStack: false);
            Assert.Equal(["MistDefault<Disc>.Ensure(() => Disc.__CreateDefault());"], StorageStamping.Registrations(Body(Reference(blank, [disc])), generic));
            StorageStamping.Emit(runtime);
        }

        Assert.DoesNotContain("Disc", runtime.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Accessibility.Private)]
    [InlineData(Accessibility.Protected)]
    [Trait("Tier", "2")]
    public void GetterRegistersTheOpenNestedTypeWithoutNamingAnotherOwnersHiddenArgument(Accessibility access)
    {
        var cell = Top("Cell");
        _ = Parameter(cell);
        var inner = Nested("Inner", cell, Accessibility.Private);
        var leaf = Nested("Leaf", inner, Accessibility.Private);
        var hidden = new EnumType("Mode", "Probe", new Scope(null), Top("Other"), null) { Modifiers = new MemberModifiers { Accessibility = access } };
        var closed = new ConstructedType(leaf, [], new ConstructedType(inner, [], Construct(cell, hidden)));
        var getter = new PropertyAccessor { Body = Body(Reference(Generic("Blank"), [leaf])) };

        using var holding = FieldReceiver.Holding(inner, "Inner", []);
        var mentioned = StampVisibility.Mentioned(getter.Body);

        Assert.True(StampVisibility.Registers(getter.Body, mentioned, null, leaf));
        Assert.False(StampVisibility.Registers(getter.Body, mentioned, null, closed));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ABody_SpellsANestedTypeOnlyThroughTypeParametersItsOwnTypeDeclares()
    {
        var body = Body(HandBuiltModel.Literal(shapes.Integer, 0L));
        var generic = HandBuiltModel.Class("Generic<>");
        _ = Parameter(generic);
        var cell = Nested("Cell", generic, Accessibility.Protected);
        var derived = HandBuiltModel.Class("Derived<>");
        var carried = Parameter(derived, "U");
        var own = new ConstructedType(cell, [], Construct(generic, carried));

        Assert.True(StampVisibility.Spells(generic, body, cell));
        Assert.True(StampVisibility.Spells(Nested("Inner", generic, Accessibility.Public), body, cell));
        Assert.False(StampVisibility.Spells(derived, body, cell));
        Assert.True(StampVisibility.Spells(derived, body, own));
        Assert.False(StampVisibility.Spells(generic, body, own));
        Assert.True(StampVisibility.Spells(HandBuiltModel.Class("Closed"), body, new ConstructedType(cell, [], Construct(generic, shapes.Integer))));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnExtensionBody_SpellsANestedTypeOnlyThroughItsOwnBlocksTypeParameters()
    {
        var body = Body(HandBuiltModel.Literal(shapes.Integer, 0L));
        var generic = HandBuiltModel.Class("Generic<>");
        _ = Parameter(generic);
        var disc = Nested("Disc", generic, Accessibility.Public);
        var (block, carried) = Extension();
        var own = new ConstructedType(disc, [], Construct(generic, carried));

        Assert.False(StampVisibility.Spells(null, body, own));
        using var extension = ReceiverSpelling.EnterExtension(block);
        Assert.True(StampVisibility.Spells(null, body, own));
        Assert.True(StampVisibility.Spells(null, body, new ConstructedType(disc, [], Construct(generic, shapes.Integer))));
        Assert.False(StampVisibility.Spells(null, body, disc));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnExtensionBody_RegistersANestedTypeInItsBlocksTermsAndNeverInTheDeclaringTypes()
    {
        var model = new ProgramModelClass();
        var generic = HandBuiltModel.Class("Generic<>");
        _ = Parameter(generic);
        var disc = Nested("Disc", generic, Accessibility.Public);
        _ = Slot(disc, "Y", shapes.Integer, HandBuiltModel.Literal(shapes.Integer, 9L));
        var (block, carried) = Extension();
        var own = new ConstructedType(disc, [], Construct(generic, carried));
        var blank = Generic("Blank");
        model.GenericCalls.Record(blank, [disc]);
        model.GenericCalls.Record(blank, [own]);

        using(StorageStamping.Enter(model))
        using(ReceiverSpelling.EnterExtension(block))
        {
            Assert.Equal(
                ["MistDefault<Probe.Generic<U>.Disc>.Ensure(() => Probe.Generic<U>.Disc.__CreateDefault());"],
                StorageStamping.Registrations(Body(Reference(blank, [own])), null));
        }
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AMethodsOwnTypeParameter_IsSpelledOnlyByThatMethodsBody()
    {
        var body = Body(HandBuiltModel.Literal(shapes.Integer, 0L));
        var method = new Method("Go", shapes.Integer, [], new MemberModifiers { IsStatic = true }) { Body = body };
        var parameter = new TypeParameter("V", 0, new Scope(null), null) { DeclaringMethod = method };
        var owner = Top("Program");
        var cell = Nested("Cell", owner, Accessibility.Private);
        _ = Parameter(cell);

        Assert.True(StampVisibility.Spells(owner, body, Construct(cell, parameter)));
        Assert.False(StampVisibility.Spells(owner, Body(HandBuiltModel.Literal(shapes.Integer, 1L)), Construct(cell, parameter)));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ADerivedBody_RegistersAProtectedNestedTypeInItsOwnTerms()
    {
        var model = new ProgramModelClass();
        var generic = HandBuiltModel.Class("Generic<>");
        _ = Parameter(generic);
        var cell = Nested("Cell", generic, Accessibility.Protected);
        _ = Slot(cell, "Y", shapes.Integer, HandBuiltModel.Literal(shapes.Integer, 9L));
        var derived = HandBuiltModel.Class("Derived<>");
        var basis = Construct(generic, Parameter(derived, "U"));
        derived.BaseType = basis;
        var closed = HandBuiltModel.Class("Closed");
        closed.BaseType = Construct(generic, shapes.Integer);
        var own = new ConstructedType(cell, [], basis);
        var blank = Generic("Blank");
        model.GenericCalls.Record(blank, [cell]);
        model.GenericCalls.Record(blank, [own]);

        using(StorageStamping.Enter(model))
        {
            Assert.Equal(["MistDefault<Cell>.Ensure(() => Cell.__CreateDefault());"], registered(cell, generic));
            Assert.Equal(["MistDefault<Probe.Generic<U>.Cell>.Ensure(() => Probe.Generic<U>.Cell.__CreateDefault());"], registered(own, derived));
            Assert.Empty(registered(new ConstructedType(cell, [], Construct(generic, shapes.Integer)), closed));
        }

        IEnumerable<string> registered(IMistType mentioned, ClassType owner)
        {
            return StorageStamping.Registrations(Body(Reference(blank, [mentioned])), owner);
        }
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

        Assert.Equal<DeclaredType>([hidden], StampVisibility.Mentioned(Body(call)));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void Mentioned_FindsAHiddenTypeArgumentOfAGenericMethodReference()
    {
        var hidden = Nested("Hidden", Top("Program"), Accessibility.Private);

        Assert.Equal<DeclaredType>([hidden], StampVisibility.Mentioned(Body(Reference(Generic("Blank"), [hidden]))));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void Mentioned_FindsAHiddenTypeArgumentOfAGenericMemberCall()
    {
        var hidden = Nested("Hidden", Top("Program"), Accessibility.Private);
        var access = new MemberAccessExpression(
            HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), Top("Program")), "Blank", shapes.Integer, [hidden]);

        Assert.Equal<DeclaredType>([hidden], StampVisibility.Mentioned(Body(access)));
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

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void RefStructDefaultsAreNeverRegisteredEvenInsideAnOpenGeneric(bool structOwner, bool isRef)
    {
        var model = new ProgramModelClass();
        var owner = shapes.Type("Owner", isStruct: structOwner);
        var parameter = Parameter(owner);
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        var nested = Nested("Cell", owner, Accessibility.Private);
        nested.Modifiers = nested.Modifiers with { IsRef = isRef };
        _ = Slot(nested, "Y", shapes.Integer, HandBuiltModel.Literal(shapes.Integer, 9L));
        var own = new ConstructedType(nested, [], Construct(owner, parameter));
        var blank = Generic("Blank");
        model.GenericCalls.Record(blank, [own]);

        using var stamping = StorageStamping.Enter(model);
        var registrations = StorageStamping.Registrations(Body(Reference(blank, [own])), owner).ToList();

        Assert.Equal(isRef ? 0 : 1, registrations.Count);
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

    private static (ExtensionBlock Block, TypeParameter Parameter) Extension()
    {
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null);
        var parameter = new TypeParameter("U", 0, block.Scope, null);
        block.TypeParametersList.Add(parameter);
        return (block, parameter);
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