using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class StorageProjectionTests
{
    [Theory]
    [InlineData("Item1")]
    [InlineData("Slot1")]
    public void ABareOpenProjectionUsesTheConstructedInstance(string name)
    {
        var (bundle, pack, _) = Bundle();
        _ = PropertyPack(bundle, pack);
        var model = new HandBuiltModel();
        var context = new BuilderContext(model.Model, new DiagnosticBag(), NullAmbientTypeProvider.Instance);
        var body = new BindingContext(new BodyScope(new MethodScope(bundle.Scope)), null);

        var bound = IdentifierBinder.BindIdentifier(BindingFragments.Identifier(name), body, context);

        var access = Assert.IsType<MemberAccessExpression>(bound);
        _ = Assert.IsType<ThisExpression>(access.Receiver);
        Assert.Same(pack.ElementAt(0), access.Type);
    }

    [Theory]
    [InlineData("Item1", 0, "Int32")]
    [InlineData("Item2", 1, "String")]
    public void ClosedPackProjectionRetainsItsAggregateAndElement(string name, int index, string type)
    {
        var (bundle, _, aggregate) = Bundle();
        var model = new HandBuiltModel();
        var context = new BuilderContext(model.Model, new DiagnosticBag(), new NullAmbientTypeProvider());
        var receiver = new ConstructedType(bundle,
            [new LiftedType(model.Type("Type"), new TypePackValue([model.Type("Int32"), model.Type("String")]))]);

        var result = Assert.IsType<FieldResult>(SpreadProjection.Find(receiver, bundle, name, context));

        Assert.Same(aggregate, result.Field.StorageSource);
        Assert.Equal(index, result.Field.StorageElementIndex);
        Assert.Same(model.Type(type), result.Field.Type);
    }

    [Fact]
    public void ClosedPropertyPackProjectionRetainsItsAggregateAndElement()
    {
        var (bundle, pack, _) = Bundle();
        var aggregate = PropertyPack(bundle, pack);
        var model = new HandBuiltModel();
        var context = new BuilderContext(model.Model, new DiagnosticBag(), new NullAmbientTypeProvider());
        var receiver = new ConstructedType(bundle,
            [new LiftedType(model.Type("Type"), new TypePackValue([model.Type("Int32"), model.Type("String")]))]);

        var result = Assert.IsType<PropertyResult>(SpreadProjection.Find(receiver, bundle, "Slot2", context));

        Assert.Same(aggregate, result.Property.StorageSource);
        Assert.Equal(1, result.Property.StorageElementIndex);
        Assert.Same(model.Type("String"), result.Property.Type);
    }

    [Fact]
    public void FixedArityPropertyProjectionRetainsItsAggregateAndElement()
    {
        var (bundle, pack, _) = Bundle();
        pack.PackLength = 2;
        var aggregate = PropertyPack(bundle, pack);

        var result = Assert.IsType<PropertyResult>(TypeMemberLookup.Find(bundle,
            LookupRequest.Member("Slot2", MemberVisibility.InstanceOnly, null)));

        Assert.Same(aggregate, result.Property.StorageSource);
        Assert.Equal(1, result.Property.StorageElementIndex);
        Assert.Same(pack.ElementAt(1), result.Property.Type);
    }

    [Theory]
    [InlineData("Item1", "Int32")]
    [InlineData("Item2", null)]
    public void AnElementOfAnOpenPackHasTheElementsOwnType(string name, string? closed)
    {
        var (bundle, pack, _) = Bundle();
        var model = new HandBuiltModel();
        var context = new BuilderContext(model.Model, new DiagnosticBag(), new NullAmbientTypeProvider());
        var receiver = new ConstructedType(bundle,
            [new LiftedType(model.Type("Type"), new TypePackValue([model.Type("Int32"), new SpreadType(pack)]))]);

        var result = Assert.IsType<FieldResult>(SpreadProjection.Find(receiver, bundle, name, context));
        var read = TypeSubstitution.ForMember(receiver, result, interner: null).Apply(result.Field.Type, interner: null);

        Assert.Same(closed is null ? pack.ElementAt(0) : model.Type(closed), read);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AnElementIsCountedThroughAnOpenPackOnlyWhereItComesLast(bool followed, bool counted)
    {
        var (_, inherited, _) = Bundle();
        var (_, pack, _) = Bundle();
        var model = new HandBuiltModel();
        IMistType[] written = followed ? [new SpreadType(pack), model.Type("Int32")] : [new SpreadType(pack)];
        var closing = TypeSubstitution.Empty.With(inherited, new LiftedType(model.Type("Type"), new TypePackValue(written)));

        Assert.Same(counted ? pack.ElementAt(1) : inherited.ElementAt(1), closing.Apply(inherited.ElementAt(1), interner: null));
    }

    [Fact]
    public void AnElementKeepsTheSpreadWhereMoreFollowsIt()
    {
        var (bundle, pack, _) = Bundle();
        var model = new HandBuiltModel();
        var context = new BuilderContext(model.Model, new DiagnosticBag(), new NullAmbientTypeProvider());
        var receiver = new ConstructedType(bundle,
            [new LiftedType(model.Type("Type"), new TypePackValue([new SpreadType(pack), model.Type("Boolean")]))]);

        var field = Assert.IsType<FieldResult>(SpreadProjection.Find(receiver, bundle, "Item1", context)).Field;

        Assert.Same(pack, Assert.IsType<SpreadType>(field.Type).Operand);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AnElementOfAPlainTupleHasTheElementsOwnTypeOnlyWhereThePackComesLast(bool followed, bool known)
    {
        var (_, pack, _) = Bundle();
        IMistType spread = new SpreadType(pack);
        var tuple = new TupleType(followed ? [spread, new HandBuiltModel().Type("Boolean")] : [spread]);

        Assert.Same(known ? pack.ElementAt(0) : spread, SpreadProjection.OneOf(tuple, tuple.PositionalFields[0]));
    }

    [Fact]
    public void ClosedPackProjectionDoesNotAnswerToALeadingZero()
    {
        var (bundle, _, _) = Bundle();
        var model = new HandBuiltModel();
        var context = new BuilderContext(model.Model, new DiagnosticBag(), new NullAmbientTypeProvider());
        var receiver = new ConstructedType(bundle,
            [new LiftedType(model.Type("Type"), new TypePackValue([model.Type("Int32")]))]);

        Assert.Null(SpreadProjection.Find(receiver, bundle, "Item01", context));
    }

    [Fact]
    public void AnExplicitLeadingZeroNameDoesNotCollideWithASpread()
    {
        var (bundle, pack, _) = Bundle();
        pack.PackLength = 2;
        var declared = new Field("Item01", ErrorType.Instance, default, DeclarationFragments.Public);
        bundle.FieldsList.Add(declared);
        var diagnostics = new DiagnosticBag();

        SpreadMember.ValidateStems(bundle, HandBuiltModel.Node(), diagnostics);
        var found = TypeMemberLookup.Find(bundle, LookupRequest.Member("Item01", MemberVisibility.InstanceOnly, null));

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Same(declared, Assert.IsType<FieldResult>(found).Field);
    }

    [Fact]
    public void FixedArityProjectionRetainsItsAggregateAndElement()
    {
        var (bundle, pack, aggregate) = Bundle();
        pack.PackLength = 2;

        var result = Assert.IsType<FieldResult>(TypeMemberLookup.Find(bundle,
            LookupRequest.Member("Item2", MemberVisibility.InstanceOnly, null)));

        Assert.Same(aggregate, result.Field.StorageSource);
        Assert.Equal(1, result.Field.StorageElementIndex);
        Assert.Same(pack.ElementAt(1), result.Field.Type);
    }

    private static Property PropertyPack(StructType bundle, TypeParameter pack)
    {
        var aggregate = new Property("Slot", new TupleType([new SpreadType(pack)]),
            new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = bundle,
        };
        bundle.PropertiesList.Add(aggregate);
        return aggregate;
    }

    private static (StructType Bundle, TypeParameter Pack, Field Aggregate) Bundle()
    {
        var bundle = HandBuiltModel.Struct("Bundle<>");
        var pack = new TypeParameter("Ts", 0, bundle.Scope, bundle) { PackKind = TypePackKind.Unbracketed };
        bundle.TypeParametersList.Add(pack);
        var aggregate = new Field("Item", new TupleType([new SpreadType(pack)]), default,
            new MemberModifiers { Accessibility = Accessibility.Public });
        bundle.FieldsList.Add(aggregate);
        return (bundle, pack, aggregate);
    }

    [Fact]
    public void TuplePositionsCountEveryElementOfAFixedPackBeforeTheSuffix()
    {
        var (_, pack, _) = Bundle();
        pack.PackLength = 2;
        var suffix = HandBuiltModel.Struct("Suffix");
        var tuple = new TupleType([new SpreadType(pack), suffix]);

        var second = TypeMemberLookup.Find(tuple, LookupRequest.Member("Item2", MemberVisibility.InstanceOnly, null));
        var third = TypeMemberLookup.Find(tuple, LookupRequest.Member("Item3", MemberVisibility.InstanceOnly, null));

        Assert.Same(pack.ElementAt(1), Assert.IsType<FieldResult>(second).Field.Type);
        Assert.Same(suffix, Assert.IsType<FieldResult>(third).Field.Type);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InferredLocalAndOverloadFollowTheElementInEachClosingOfTheSameWidth(bool forwarded)
    {
        var f = new BindingFragments();
        var (bundle, pack, _) = Bundle();
        var boolean = f.Built.Type("Boolean");
        var octet = f.Built.Type("Byte");
        var tuple = new TupleType([new SpreadType(pack), boolean]);
        var body = BindingFragments.At<BlockNode>();
        body.Statements = [new VariableDeclarationStatementStatementNode
        {
            VariableDeclaration = new InferredVariableDeclarationVariableDeclarationStatementNode
            {
                Name = BindingFragments.Token("x"),
                Initializer = BindingFragments.Expression(BindingFragments.Identifier("a"),
                    new MemberAccessSuffixPostfixSuffixNode { Name = BindingFragments.Token("Item2") }),
            },
        }];
        var method = new Method("Go", f.Built.Type("Void"), [new Parameter("a", tuple)], default)
        {
            DeclaringType = bundle,
            Scope = new MethodScope(bundle.Scope),
            Body = new Block(body),
        };
        bundle.MethodsList.Add(method);
        var overloads = new[] { octet, boolean }.Select(type =>
            new Method("F", type, [new Parameter("value", type)], default)).ToArray();
        var helper = new Method("Show", f.Built.Type("Void"), [], default);
        var parameter = new TypeParameter("T", 0, bundle.Scope, null) { DeclaringMethod = helper };
        helper.TypeParametersList.Add(parameter);
        f.Built.Model.GenericCalls.Record(helper, [boolean]);
        foreach(var type in new IMistType[] { octet, forwarded ? parameter : boolean })
        {
            _ = f.Built.Interner.GetOrCreateConstructedType(bundle,
                [new LiftedType(f.Built.Type("Type"), new TypePackValue([f.Built.Type("Int32"), type]))]);
        }

        MemberBinder.BindAll([bundle], f.Builder);
        f.Builder.TupleReads.Settle(f.Builder);

        var choice = Assert.IsType<IfStatement>(Assert.Single(method.Body.Statements));
        var condition = Assert.IsType<BinaryExpression>(choice.Condition);
        Assert.Same(boolean, Assert.IsType<TypeLiteralExpression>(condition.Right).ReferencedType);
        var branches = new[] { Assert.IsType<Block>(choice.ElseBranch), choice.ThenBranch };
        for(var index = 0; index < branches.Length; index++)
        {
            var local = Assert.IsType<LocalDeclarationStatement>(Assert.Single(branches[index].Statements));
            Assert.Same(overloads[index].ReturnType, local.Local.Type);
            var call = OverloadResolution.Select(overloads, [local.Initializer!], null, null, f.Built.Interner);
            Assert.Same(overloads[index], call.Selected);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGetterAnswersAClosingThatALaterTreeAdds(bool addsClosing)
    {
        var f = new BindingFragments();
        var (bundle, pack, _) = Bundle();
        var boolean = f.Built.Type("Boolean");
        var octet = f.Built.Type("Byte");
        var position = new TuplePositionType(new TupleType([new SpreadType(pack), boolean]), 1);
        var (reading, constructing) = (getter(), getter());
        close(octet);

        Assert.True(f.Builder.TupleReads.TryDefer(reading, reading, bundle, block: null, boolean,
            () => reading.ExpressionBody = new DefaultExpression(BindingFragments.At<BlockNode>(), f.Builder.TupleReads.Read(position))));
        Assert.True(f.Builder.TupleReads.TryDefer(constructing, constructing, bundle, block: null, boolean, () => close(addsClosing ? boolean : octet)));
        f.Builder.TupleReads.Settle(f.Builder);

        if(!addsClosing)
        {
            Assert.Same(octet, reading.ExpressionBody!.Type);
            return;
        }

        var choice = Assert.IsType<IfStatement>(Assert.Single(reading.Body!.Statements));
        Assert.Same(boolean, returned(choice.ThenBranch));
        Assert.Same(octet, returned(Assert.IsType<Block>(choice.ElseBranch)));

        void close(IMistType second)
        {
            _ = f.Built.Interner.GetOrCreateConstructedType(bundle,
                [new LiftedType(f.Built.Type("Type"), new TypePackValue([f.Built.Type("Int32"), second]))]);
        }

        static PropertyAccessor getter()
        {
            return new PropertyAccessor
            {
                ExpressionBody = new UnresolvedExpression(BindingFragments.Expression(BindingFragments.Identifier("a"),
                    new MemberAccessSuffixPostfixSuffixNode { Name = BindingFragments.Token("Item2") })),
            };
        }

        static IMistType returned(Block branch)
        {
            return Assert.IsType<ReturnStatement>(Assert.Single(branch.Statements)).Value!.Type;
        }
    }

    [Fact]
    public void EveryFiniteClosingReachesTheReadHoweverManyThereAre()
    {
        var f = new BindingFragments();
        var (bundle, _, _) = Bundle();
        var (caller, first, second) = Caller();
        var boolean = f.Built.Type("Boolean");
        var octet = f.Built.Type("Byte");
        close(f.Built.Type("Int32"), second);
        for(var index = 0; index < 200; index++)
        {
            _ = f.Built.Interner.GetOrCreateConstructedType(caller, [HandBuiltModel.Class($"K{index}"), octet]);
        }

        _ = f.Built.Interner.GetOrCreateConstructedType(caller, [f.Built.Type("Int32"), boolean]);

        Assert.Equal([octet, boolean], Reads(f, bundle, new TupleType([new SpreadType(bundle.TypeParametersList[0]), boolean]), 1));

        close(first, boolean);
        Assert.Equal(201, Reads(f, bundle, new TupleType([new SpreadType(bundle.TypeParametersList[0]), boolean]), 0).Count);

        void close(params IMistType[] elements)
        {
            Close(f, bundle, elements);
        }
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void ATypeThatForwardingNestsWithoutEndIsKnownOnlyWhereItIsNotRead(int index, bool isKnown)
    {
        var f = new BindingFragments();
        var (bundle, pack, _) = Bundle();
        var (caller, first, second) = Caller();
        var boolean = f.Built.Type("Boolean");
        Close(f, bundle, [first, boolean, second]);
        _ = f.Built.Interner.GetOrCreateConstructedType(caller, [f.Built.Type("Int32"), boolean]);
        _ = f.Built.Interner.GetOrCreateConstructedType(caller, [f.Built.Interner.GetOrCreateTupleType([first, second]), first]);

        var reads = Reads(f, bundle, new TupleType([new SpreadType(pack), boolean]), index);

        Assert.Equal(isKnown, reads.TrueForAll(type => ReferenceEquals(type, boolean)));
        Assert.Equal(isKnown, !reads.Exists(type => type is TuplePositionType));
    }

    [Fact]
    public void AReadThatKeepsBuildingItsOwnLargerClosingLosesItsType()
    {
        var f = new BindingFragments();
        var (bundle, pack, _) = Bundle();
        Close(f, bundle, [f.Built.Type("Int32")]);

        var reading = Settled(f, bundle, pack, read => Close(f, bundle, [f.Built.Interner.GetOrCreateTupleType([read, read])]));

        _ = Assert.IsType<TuplePositionType>(reading.ExpressionBody!.Type);
    }

    [Theory]
    [InlineData(64, false)]
    [InlineData(65, true)]
    public void ManyClosingsShareOneTreeThatNeedsNoElementType(int closings, bool isShared)
    {
        var f = new BindingFragments();
        var (bundle, pack, _) = Bundle();
        for(var index = 0; index < closings; index++)
        {
            Close(f, bundle, [HandBuiltModel.Class($"K{index}")]);
        }

        var reading = Settled(f, bundle, pack, static _ => { });

        Assert.Equal(isShared, reading.Body is null);
        Assert.Equal(isShared, reading.ExpressionBody?.Type is TuplePositionType);
    }

    [Fact]
    public void ManyBranchesNestNoDeeperThanTheirSquareRoot()
    {
        var f = new BindingFragments();
        var (bundle, pack, _) = Bundle();
        for(var index = 0; index < 100; index++)
        {
            Close(f, bundle, [HandBuiltModel.Class($"K{index}")]);
        }

        var reading = Settled(f, bundle, pack, read =>
        {
            if(read is TuplePositionType)
            {
                f.Builder.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.PackElementOfUnknownType, BindingFragments.At<BlockNode>(), null, new NameValue("Item1"), new NameValue("Ts"));
            }
        });

        var (types, depth) = branches(Assert.Single(reading.Body!.Statements));
        Assert.Equal(100, types.Distinct().Count());
        Assert.Equal(18, depth);

        static (List<IMistType> Types, int Depth) branches(Statement statement)
        {
            if(statement is IfStatement choice)
            {
                var (then, otherwise) = (branches(choice.ThenBranch), branches(choice.ElseBranch!));
                return ([.. then.Types, .. otherwise.Types], 1 + Math.Max(then.Depth, otherwise.Depth));
            }

            return statement is Block { Statements: [var only] } ? branches(only) : ([Assert.IsType<ReturnStatement>(statement).Value!.Type], 0);
        }
    }

    private static PropertyAccessor Settled(BindingFragments f, StructType bundle, TypeParameter pack, Action<IMistType> use)
    {
        var boolean = f.Built.Type("Boolean");
        var position = new TuplePositionType(new TupleType([new SpreadType(pack), boolean]), 0);
        var reading = new PropertyAccessor
        {
            ExpressionBody = new UnresolvedExpression(BindingFragments.Expression(BindingFragments.Identifier("a"),
                new MemberAccessSuffixPostfixSuffixNode { Name = BindingFragments.Token("Item1") })),
        };

        Assert.True(f.Builder.TupleReads.TryDefer(reading, reading, bundle, block: null, boolean, () =>
        {
            var read = f.Builder.TupleReads.Read(position);
            use(read);
            reading.ExpressionBody = new DefaultExpression(BindingFragments.At<BlockNode>(), read);
        }));
        f.Builder.TupleReads.Settle(f.Builder);
        return reading;
    }

    [Fact]
    public void AClosingBuiltFromAnUntypedReadHoldsEveryElementThatReadCanAnswer()
    {
        var f = new BindingFragments();
        var (source, pack, _) = Bundle();
        var (target, held, _) = Bundle();
        var boolean = f.Built.Type("Boolean");
        var octet = f.Built.Type("Byte");
        Close(f, source, [octet]);
        Close(f, source, [boolean]);
        Close(f, target, [new TuplePositionType(new TupleType([new SpreadType(pack), boolean]), 0)]);

        Assert.Equal([octet, boolean], Reads(f, target, new TupleType([new SpreadType(held), boolean]), 0));
    }

    private static List<IMistType> Reads(BindingFragments f, StructType bundle, TupleType tuple, int index)
    {
        var closings = new PackClosings(f.Built.Model, [bundle.TypeParametersList], answersSlots: false);
        return [.. closings.Of([bundle.TypeParametersList]).Select(closing => new TupleReadBinding([closing]).Read(new TuplePositionType(tuple, index))).Distinct()];
    }

    private static void Close(BindingFragments f, StructType bundle, IReadOnlyList<IMistType> elements)
    {
        _ = f.Built.Interner.GetOrCreateConstructedType(bundle, [new LiftedType(f.Built.Type("Type"), new TypePackValue(elements))]);
    }

    private static (StructType Caller, TypeParameter First, TypeParameter Second) Caller()
    {
        var caller = HandBuiltModel.Struct("Caller");
        var first = new TypeParameter("T", 0, caller.Scope, caller);
        var second = new TypeParameter("U", 1, caller.Scope, caller);
        caller.TypeParametersList.AddRange([first, second]);
        return (caller, first, second);
    }

    [Fact]
    public void AReadAnswersTheWrittenElementOrTheOneItsClosingsShare()
    {
        var model = new HandBuiltModel();
        var (bundle, pack, _) = Bundle();
        var written = new TypeParameter("T", 1, bundle.Scope, bundle);
        var position = new TuplePositionType(new TupleType([new SpreadType(pack), written]), 1);
        var number = model.Type("Int32");
        var text = model.Type("String");

        Assert.Same(written, read([number]));
        Assert.Same(text, read([number, text]));
        Assert.Same(text, read([number, text], [text, text]));
        Assert.Same(position, read([number, text], [number, number]));

        IMistType read(params IMistType[][] closings)
        {
            return new TupleReadBinding([.. closings.Select(held =>
                TypeSubstitution.ForParameters([pack], [new LiftedType(model.Type("Type"), new TypePackValue(held))]))]).Read(position);
        }
    }

    [Theory]
    [InlineData(false, "Item1")]
    [InlineData(true, "Item1")]
    [InlineData(true, "Item2")]
    public void ACallerDoesNotProveAnOpenElementsType(bool methodPack, string item)
    {
        var f = new BindingFragments();
        var (bundle, pack, _) = Bundle();
        var body = BindingFragments.At<BlockNode>();
        var method = new Method("Go", f.Built.Type("Void"), [], default)
        {
            DeclaringType = bundle,
            Scope = new MethodScope(bundle.Scope),
            Body = new Block(body),
        };
        var held = new LiftedType(f.Built.Type("Type"), new TypePackValue([f.Built.Type("Int32"), f.Built.Type("Byte")]));
        if(methodPack)
        {
            pack = new TypeParameter("Us", 0, bundle.Scope, null) { DeclaringMethod = method, PackKind = TypePackKind.Unbracketed };
            method.TypeParametersList.Add(pack);
            f.Built.Model.GenericCalls.Record(method, [held]);
        }
        else
        {
            _ = f.Built.Interner.GetOrCreateConstructedType(bundle, [held]);
        }

        var tuple = new TupleType([new SpreadType(pack), f.Built.Type("Boolean")]);
        method.ParametersList.Add(new Parameter("a", tuple));
        body.Statements = [new VariableDeclarationStatementStatementNode
        {
            VariableDeclaration = new InferredVariableDeclarationVariableDeclarationStatementNode
            {
                Name = BindingFragments.Token("x"),
                Initializer = BindingFragments.Expression(BindingFragments.Identifier("a"),
                    new MemberAccessSuffixPostfixSuffixNode { Name = BindingFragments.Token(item) }),
            },
        }];
        bundle.MethodsList.Add(method);

        MemberBinder.BindAll([bundle], f.Builder);
        f.Builder.TupleReads.Settle(f.Builder);

        var local = Assert.IsType<LocalDeclarationStatement>(Assert.Single(method.Body.Statements));
        _ = Assert.IsType<TuplePositionType>(local.Local.Type);
    }

    [Fact]
    public void APatternTestsTheOpenValueEvenWhenTheReadChoseAConcreteType()
    {
        var (bundle, pack, _) = Bundle();
        var tuple = new TupleType([new SpreadType(pack), bundle]);
        var member = TypeMemberLookup.Find(tuple, LookupRequest.Member("Item1", MemberVisibility.InstanceOnly, null));
        var node = BindingFragments.At<BlockNode>();
        var read = new MemberAccessExpression(node, new DefaultExpression(node, tuple), "Item1", bundle, member: member);

        var pattern = new PatternNode
        {
            OrPattern = new OrPatternNode
            {
                Left = new AndPatternNode { Left = new DirectPatternUnaryPatternNode { Primary = new TypePatternPrimaryPatternNode() } },
            },
        };

        var tested = TupleReadBinding.PatternInput(read, [pattern]);

        Assert.Same(UnknownType.Instance, tested.Type);
        Assert.Same(read, Assert.IsType<CastExpression>(tested).Operand);
    }

    [Theory]
    [InlineData(Accessibility.Private)]
    [InlineData(Accessibility.Protected)]
    public void AHiddenElementStaysOpenOutsideItsOwner(Accessibility visibility)
    {
        var f = new BindingFragments();
        var (bundle, pack, _) = Bundle();
        var hidden = new ClassType("Hidden", "", null, HandBuiltModel.Class("Other"), null)
        {
            Modifiers = new MemberModifiers { Accessibility = visibility },
        };
        Close(f, bundle, [hidden]);

        var reading = Settled(f, bundle, pack, static _ => { });

        _ = Assert.IsType<TuplePositionType>(reading.ExpressionBody!.Type);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AHiddenArgumentKeepsTheSameOverloadWhenEverySlotAgrees(bool constructs)
    {
        var f = new BindingFragments();
        var (bundle, pack, _) = Bundle();
        var hidden = new ClassType("Hidden", "", null, HandBuiltModel.Class("Other"), null)
        {
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Private },
        };
        Close(f, bundle, [hidden]);
        var owner = HandBuiltModel.Class("C");
        var number = f.Built.Type("Int32");
        var boolean = f.Built.Type("Boolean");
        foreach(var type in new IMistType[] { UnknownType.Instance, boolean })
        {
            owner.ConstructorsList.Add(new Constructor("C", owner, [new Parameter("x", type)], default) { DeclaringType = owner });
            owner.MethodsList.Add(new Method("F", owner, [new Parameter("x", type), new Parameter("n", number)], default) { DeclaringType = owner });
        }

        var position = new TuplePositionType(new TupleType([new SpreadType(pack), boolean]), 0);
        var node = BindingFragments.Expression(BindingFragments.Identifier("a"),
            new MemberAccessSuffixPostfixSuffixNode { Name = BindingFragments.Token("Item1") });
        var reading = new PropertyAccessor { ExpressionBody = new UnresolvedExpression(node) };
        Assert.True(f.Builder.TupleReads.TryDefer(reading, reading, bundle, block: null, owner, () =>
        {
            var argument = new DefaultExpression(node, f.Builder.TupleReads.Read(position));
            reading.ExpressionBody = constructs
                ? new NewExpression(node, owner, [argument], owner.ConstructorsList[0], [], null)
                : new InvocationExpression(node, new DefaultExpression(node, owner), [argument, new DefaultExpression(node, number)], owner, owner.MethodsList[0], null);
        }));

        f.Builder.TupleReads.Settle(f.Builder);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void MethodPackArgumentsStayWithTheirReceiver()
    {
        var f = new BindingFragments();
        var (bundle, pack, _) = Bundle();
        var method = new Method("Go", f.Built.Type("Void"), [], default) { DeclaringType = bundle };
        var other = new TypeParameter("Us", 0, bundle.Scope, null) { DeclaringMethod = method, PackKind = TypePackKind.Unbracketed };
        method.TypeParametersList.Add(other);
        foreach(var type in new[] { "Int32", "String" })
        {
            var held = new LiftedType(f.Built.Type("Type"), new TypePackValue([f.Built.Type(type)]));
            var receiver = f.Built.Interner.GetOrCreateConstructedType(bundle, [held]);
            f.Built.Model.GenericCalls.Record(method, [held], receiver);
        }

        var closings = new PackClosings(f.Built.Model, [method.TypeParametersList, bundle.TypeParametersList], answersSlots: false);
        var pairs = closings.Of([method.TypeParametersList, bundle.TypeParametersList]).ToList();

        Assert.Equal(2, pairs.Count);
        Assert.All(pairs, pair => Assert.Same(pair.Bindings[pack], pair.Bindings[other]));
    }

    [Fact]
    public void EveryAccessToANumberedItemCountsThroughAnOpenPack()
    {
        var (_, pack, _) = Bundle();
        var tuple = new TupleType([new SpreadType(pack), HandBuiltModel.Struct("Suffix")]);
        var named = new NamedTupleType(tuple, [null, "tail"]);

        var second = TypeMemberLookup.Find(named, LookupRequest.Member("Item2", MemberVisibility.InstanceOnly, null));
        var tail = TypeMemberLookup.Find(named, LookupRequest.Member("tail", MemberVisibility.InstanceOnly, null));

        Assert.Equal((tuple, 1), Assert.IsType<FieldResult>(second).TuplePosition);
        Assert.Null(Assert.IsType<FieldResult>(tail).TuplePosition);

        var f = new BindingFragments();
        _ = f.Local("a", named);
        var suffix = new MemberAccessSuffixPostfixSuffixNode { Name = BindingFragments.Token("Item2") };
        foreach(var access in new[] { StorageAccess.Write, StorageAccess.ReadWrite })
        {
            using var target = f.Binding.PushWriteTarget(suffix, access);
            var bound = Assert.IsType<MemberAccessExpression>(f.Bind(BindingFragments.Identifier("a"), suffix));
            Assert.Equal((tuple, 1), Assert.IsType<FieldResult>(bound.Member).TuplePosition);
        }
    }
}