using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class PositionArgumentTests
{
    [Theory]
    [InlineData("element", "Int32", true)]
    [InlineData("element", "String", false)]
    [InlineData("projected", "Int32", true)]
    [InlineData("projected", "String", false)]
    [InlineData("tuple", "Int32", true)]
    [InlineData("tuple", "String", false)]
    [InlineData("local", "Int32", true)]
    [InlineData("local", "String", false)]
    [InlineData("lambda", "Int32", true)]
    [InlineData("lambda", "String", false)]
    [InlineData("index", "Int32", true)]
    [InlineData("index", "String", false)]
    [InlineData("index tuple", "Int32", true)]
    [InlineData("index tuple", "String", false)]
    public void ACallIsChosenByTheElementWhereverItStands(string form, string element, bool takesNumber)
    {
        var f = new BindingFragments();

        var (chosen, narrow) = Bound(f, form, f.Built.Type(element));

        Assert.Equal(takesNumber, ReferenceEquals(narrow, chosen));
        Assert.NotNull(chosen);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("element")]
    [InlineData("tuple")]
    [InlineData("lambda")]
    [InlineData("index")]
    public void AHiddenElementKeepsTheOverloadItsRealTypeChooses(string form)
    {
        var f = new BindingFragments();
        var hidden = new ClassType("Hidden", "", null, HandBuiltModel.Class("Other"), null)
        {
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Private },
        };

        var (chosen, narrow) = Bound(f, form, hidden);

        Assert.NotNull(chosen);
        Assert.NotSame(narrow, chosen);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(true, false, "String", "Boolean")]
    [InlineData(true, true, "String", "Boolean")]
    [InlineData(false, false, "String", "Int32")]
    [InlineData(false, true, "String", "Int32")]
    public void AChainIsRefusedOnlyWhereItsClosingsChooseDifferently(bool agrees, bool nests, params string[] elements)
    {
        var f = new BindingFragments();
        var (owner, pack) = Owner(f, [.. elements.Select(f.Built.Type)]);
        var parent = HandBuiltModel.Class("Parent");
        owner.BaseType = parent;
        var number = f.Built.Type("Int32");
        foreach(var type in new IMistType[] { UnknownType.Instance, nests ? f.Built.Interner.GetOrCreateTupleType([number, number]) : number })
        {
            parent.ConstructorsList.Add(new Constructor("Parent", parent, [new Parameter("x", type)], DeclarationFragments.Public) { DeclaringType = parent });
        }

        var item = Item();
        var constructor = new Constructor("Owner", owner, [new Parameter("a", Shape(f, pack))], DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Scope = new MethodScope(owner.Scope),
            Body = new Block(BindingFragments.At<BlockNode>()),
            ChainNode = new BaseChainConstructorChainNode { Arguments = BindingFragments.Arguments(nests ? Pair(item) : item) },
        };
        owner.ConstructorsList.Add(constructor);

        MemberBinder.BindAll([owner], f.Builder);
        f.Builder.TupleReads.Settle(f.Builder);

        Assert.Same(parent.ConstructorsList[0], constructor.ChainedConstructor);
        Assert.Equal(agrees ? [] : [ProgramModelDiagnostics.PackElementOfUnknownType.Number], f.Diagnostics.ToImmutableArray().Select(diagnostic => diagnostic.Number));
    }

    [Theory]
    [InlineData("left")]
    [InlineData("right")]
    [InlineData("uncalled")]
    [InlineData("hidden")]
    [InlineData("optional")]
    [InlineData("negate")]
    [InlineData("condition")]
    [InlineData("increment")]
    [InlineData("invalid condition")]
    [InlineData("local increment")]
    public void AnOperatorBindsTheElementAtTheNumberedPosition(string form)
    {
        var f = new BindingFragments();
        var value = HandBuiltModel.Class("Value");
        var element = form switch
        {
            "condition" => f.Built.Type("Boolean"),
            "negate" => value,
            _ => f.Built.Type("Int32"),
        };
        var (owner, pack) = Owner(f, form switch
        {
            "uncalled" => [],
            "hidden" => [new ClassType("Hidden", "", null, HandBuiltModel.Class("Other"), null)
            {
                Modifiers = new MemberModifiers { Accessibility = Accessibility.Private },
            }],
            "optional" => [f.Built.Interner.GetOrCreateUnionType([element, f.Built.Type("Void")])],
            _ => [element],
        });
        _ = f.Local("a", Shape(f, pack));
        _ = f.Local("v", value);
        foreach(var type in new IMistType[] { UnknownType.Instance, element })
        {
            var other = new Parameter("v", value);
            var x = new Parameter("x", type);
            value.OperatorsList.Add(new Operator(OperatorKind.Plus, value, form == "left" ? [x, other] : [other, x],
                new MemberModifiers { IsStatic = true })
            { DeclaringType = value });
        }

        value.OperatorsList.Add(new Operator(OperatorKind.Minus, value, [new Parameter("v", value)],
            new MemberModifiers { IsStatic = true })
        { DeclaringType = value });
        var v = BindingFragments.Expression(BindingFragments.Identifier("v"));
        var reading = new PropertyAccessor { ExpressionBody = new UnresolvedExpression(Item()) };
        Assert.True(f.Builder.TupleReads.TryDefer(reading, reading, owner, block: null, element, () =>
        {
            var binding = new BindingContext(new BodyScope(f.Scope), null);
            var item = ExpressionBinder.BindExpression(Item(), binding, f.Builder);
            reading.ExpressionBody = form switch
            {
                "condition" or "invalid condition" => StatementBinder.AsCondition(item, binding.Scope, f.Builder),
                "local increment" => CompoundAssignmentBinder.BindIncrement(item.Node!,
                    new LocalReferenceExpression(item.Node!, new LocalVariable("held", item.Type)), "++", IncrementForm.Postfix, binding, f.Builder),
                "increment" => CompoundAssignmentBinder.BindIncrement(item.Node!, item, "++", IncrementForm.Postfix, binding, f.Builder),
                "negate" => ExpressionBinder.BindExpression(MistAstGenerator.MakeNegate(Item()), binding, f.Builder),
                _ => ExpressionBinder.BindExpression(form == "left" ? MistAstGenerator.MakeAdditive(Item(), v)
                    : MistAstGenerator.MakeAdditive(v, Item()), binding, f.Builder),
            };
        }));
        f.Builder.TupleReads.Settle(f.Builder);

        switch(form)
        {
            case "invalid condition":
                Assert.Equal(ProgramModelDiagnostics.PackElementOfUnknownType.Number, Assert.Single(f.Diagnostics.ToImmutableArray()).Number);
                return;
            case "local increment":
                var local = Assert.IsType<LocalReferenceExpression>(Assert.IsType<CompoundAssignmentExpression>(reading.ExpressionBody).Target);
                Assert.Same(element, local.Type);
                Assert.False(local.IsNarrowed);
                break;
            case "condition":
                Assert.Same(element, reading.ExpressionBody!.Type);
                break;
            case "increment":
                Assert.Same(element, Assert.IsType<CompoundAssignmentExpression>(reading.ExpressionBody).Target.Type);
                break;
            case "optional":
            case "hidden":
            case "uncalled":
                Assert.Same(value.OperatorsList[0], Assert.IsType<BinaryExpression>(reading.ExpressionBody).Operator);
                break;
            case "negate":
                Assert.Same(value.OperatorsList[2], Assert.IsType<UnaryExpression>(reading.ExpressionBody).Operator);
                break;
            default:
                Assert.Same(value.OperatorsList[1], Assert.IsType<BinaryExpression>(reading.ExpressionBody).Operator);
                break;
        }

        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StringAdditionKeepsAnOpenElementOnEitherSide(bool first)
    {
        var f = new BindingFragments();
        var text = f.Built.Type("String");
        var optional = f.Built.Interner.GetOrCreateUnionType([f.Built.Type("Int32"), f.Built.Type("Void")]);
        var (owner, pack) = Owner(f, optional, text);
        _ = f.Local("a", Shape(f, pack));
        _ = f.Local("s", text);
        var s = BindingFragments.Expression(BindingFragments.Identifier("s"));
        var addition = first ? MistAstGenerator.MakeAdditive(Item(), s) : MistAstGenerator.MakeAdditive(s, Item());
        var reading = new PropertyAccessor { ExpressionBody = new UnresolvedExpression(addition) };
        Assert.True(f.Builder.TupleReads.TryDefer(reading, reading, owner, block: null, text, () =>
            reading.ExpressionBody = ExpressionBinder.BindExpression(addition, new BindingContext(new BodyScope(f.Scope), null), f.Builder)));
        f.Builder.TupleReads.Settle(f.Builder);

        var binary = Assert.IsType<BinaryExpression>(reading.ExpressionBody);
        Assert.Same(text, binary.Type);
        _ = Assert.IsType<TuplePositionType>((first ? binary.Left : binary.Right).Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void PlainClassesChoosingTheSameProjectedOverloadShareOneBody()
    {
        var f = new BindingFragments();
        var first = new ClassType("First", "Probe", f.Types, null, new BodyTypeTypeDeclarationNode());
        var second = new ClassType("Second", "Probe", f.Types, null, new BodyTypeTypeDeclarationNode());

        var (chosen, narrow) = Bound(f, "projected", first, second);

        Assert.NotNull(chosen);
        Assert.NotSame(narrow, chosen);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("derived")]
    [InlineData("struct")]
    public void ElementsChoosingTheSameProjectedOverloadShareOneBody(string kind)
    {
        var f = new BindingFragments();
        var parent = HandBuiltModel.Class("Parent");
        IMistType element(string name)
        {
            return kind == "struct" ? new StructType(name, "Probe", f.Types, null, new BodyTypeTypeDeclarationNode())
                : new ClassType(name, "Probe", f.Types, null, new BodyTypeTypeDeclarationNode()) { BaseType = parent };
        }

        var (chosen, narrow) = Bound(f, "projected", element("First"), element("Second"));

        Assert.NotNull(chosen);
        Assert.NotSame(narrow, chosen);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("projected")]
    [InlineData("generic")]
    [InlineData("tuple")]
    [InlineData("lambda")]
    [InlineData("index")]
    [InlineData("index tuple")]
    [InlineData("local")]
    public void ConstructedElementsChoosingTheOpenOverloadShareOneBody(string form)
    {
        var f = new BindingFragments();
        var list = HandBuiltModel.Class("List<>");
        list.TypeParametersList.Add(new TypeParameter("T", 0, list.Scope, list));
        var first = f.Built.Interner.GetOrCreateConstructedType(list, [f.Built.Type("String")]);
        var second = f.Built.Interner.GetOrCreateConstructedType(list, [f.Built.Type("Int32")]);

        var (chosen, narrow) = Bound(f, form, first, second);

        Assert.NotNull(chosen);
        Assert.NotSame(narrow, chosen);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void SharingRequiresTheWholeCombinationOfPositionsToHaveBeenTried()
    {
        var f = new BindingFragments();
        var (_, pack) = Owner(f);
        var shape = Shape(f, pack);
        var first = new TuplePositionType(shape, 0);
        var second = new TuplePositionType(shape, 1);
        var number = f.Built.Type("Int32");
        var text = f.Built.Type("String");
        TypeSubstitution closing(IMistType left, IMistType right)
        {
            return TypeSubstitution.ForParameters([pack], [new LiftedType(f.Built.Type("Type"), new TypePackValue([left, right]))]);
        }

        var a = closing(number, text);
        var b = closing(text, number);
        var reads = new TupleReadBinding([a]) { Alternatives = [a, b] };

        Assert.True(reads.CanShare(read => !ReferenceEquals(read(first), read(second))));
        Assert.True(reads.StillShared([a, b]));
        Assert.False(reads.StillShared([a, b, closing(number, number)]));
    }

    [Fact]
    public void AnIntrinsicCallRetainsTheCharacterArrayForClrOverloadSelection()
    {
        var f = new BindingFragments();
        var number = f.Built.Type("Int32");
        var chars = f.Built.Interner.GetOrCreateConstructedType(f.Built.Type("Array<,>"),
            [f.Built.Type("Char"), f.Built.Interner.GetOrCreateUnknownValue(number)]);
        var (owner, pack) = Owner(f, chars);
        _ = f.Local("a", Shape(f, pack));
        var intrinsic = new Method("Write", number, [new Parameter("x", UnknownType.Instance)],
            DeclarationFragments.Public with { IsIntrinsic = true });
        var reading = new PropertyAccessor { ExpressionBody = new UnresolvedExpression(Item()) };
        Assert.True(f.Builder.TupleReads.TryDefer(reading, reading, owner, block: null, chars, () =>
        {
            var binding = new BindingContext(new BodyScope(f.Scope), null);
            var item = ExpressionBinder.BindExpression(Item(), binding, f.Builder);
            reading.ExpressionBody = PositionArguments.Choose(item, binding, f.Builder, _ => intrinsic);
        }));
        f.Builder.TupleReads.Settle(f.Builder);

        Assert.Same(chars, reading.ExpressionBody!.Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    private static (object? Chosen, object Narrow) Bound(BindingFragments f, string form, params IMistType[] elements)
    {
        var (owner, pack) = Owner(f, elements);
        var number = f.Built.Type("Int32");
        IMistType narrow = form switch
        {
            "tuple" or "local" or "index tuple" => f.Built.Interner.GetOrCreateTupleType([number, number]),
            "lambda" => f.Built.Interner.GetOrCreateFunctionType([number], number),
            _ => number,
        };
        IMistType wide = form == "lambda" ? f.Built.Interner.GetOrCreateFunctionType([number], UnknownType.Instance) : UnknownType.Instance;
        var target = HandBuiltModel.Class("Target");
        foreach(var type in new[] { wide, narrow })
        {
            target.MethodsList.Add(new Method("Take", number, [new Parameter("x", type)],
                DeclarationFragments.Public with { IsClrProjected = form == "projected" })
            { DeclaringType = target, Scope = target.Scope });
            target.IndexersList.Add(new Indexer(number, [new Parameter("x", type)], DeclarationFragments.Public)
            {
                DeclaringType = target,
                Getter = new PropertyAccessor(),
            });
        }

        if(form == "generic")
        {
            var method = target.MethodsList[0];
            var parameter = new TypeParameter("T", 0, target.Scope, null) { DeclaringMethod = method };
            method.TypeParametersList.Add(parameter);
            method.ParametersList[0] = new Parameter("x", parameter);
        }

        _ = f.Local("target", target);
        _ = f.Local("a", Shape(f, pack));
        var argument = form switch
        {
            "tuple" or "index tuple" => Pair(Item()),
            "local" => BindingFragments.Expression(BindingFragments.Identifier("held")),
            "lambda" => new LambdaFormExpressionNode { Lambda = BindingFragments.Lambda(Item()) },
            _ => Item(),
        };
        var indexes = form.StartsWith("index", StringComparison.Ordinal);
        PostfixSuffixNode suffix = indexes
            ? new IndexSuffixPostfixSuffixNode { Index = argument }
            : new MethodCallSuffixPostfixSuffixNode { Name = BindingFragments.Token("Take"), Arguments = BindingFragments.Arguments(argument) };
        var reading = new PropertyAccessor { ExpressionBody = new UnresolvedExpression(Item()) };
        Assert.True(f.Builder.TupleReads.TryDefer(reading, reading, owner, block: null, number, () =>
        {
            var binding = new BindingContext(new BodyScope(f.Scope), null);
            if(form == "local")
            {
                var held = ExpressionBinder.BindExpression(Pair(Item()), binding, f.Builder);
                binding.Scope.DeclareLocal(new LocalVariable("held", held.Type), HandBuiltModel.Node(30), f.Builder.Diagnostics);
            }

            reading.ExpressionBody = ExpressionBinder.BindExpression(
                BindingFragments.Expression(BindingFragments.Identifier("target"), suffix), binding, f.Builder);
        }));
        f.Builder.TupleReads.Settle(f.Builder);

        Assert.NotNull(reading.ExpressionBody);
        var bound = BodyWalker.DescendantsAndSelf(reading.ExpressionBody).ToList();
        return indexes
            ? (bound.OfType<IndexExpression>().FirstOrDefault()?.Indexer, target.IndexersList[1])
            : (bound.OfType<InvocationExpression>().FirstOrDefault()?.Method, target.MethodsList[1]);
    }

    private static (ClassType Owner, TypeParameter Pack) Owner(BindingFragments f, params IMistType[] elements)
    {
        var owner = HandBuiltModel.Class("Owner<>");
        var pack = new TypeParameter("Us", 0, owner.Scope, owner) { PackKind = TypePackKind.Unbracketed };
        owner.TypeParametersList.Add(pack);
        foreach(var element in elements)
        {
            _ = f.Built.Interner.GetOrCreateConstructedType(owner, [new LiftedType(f.Built.Type("Type"), new TypePackValue([element]))]);
        }

        return (owner, pack);
    }

    private static TupleType Shape(BindingFragments f, TypeParameter pack)
    {
        return new TupleType([new SpreadType(pack), f.Built.Type("Boolean")]);
    }

    private static ExpressionNode Item()
    {
        return BindingFragments.Expression(BindingFragments.Identifier("a"),
            new MemberAccessSuffixPostfixSuffixNode { Name = BindingFragments.Token("Item1") });
    }

    private static ExpressionNode Pair(ExpressionNode first)
    {
        return BindingFragments.Expression(new TupleLiteralExpressionPrimaryNode
        {
            First = new UnnamedTupleLiteralElementTupleLiteralElementNode { Value = first },
            Rest = new UnnamedTupleLiteralElementTupleLiteralElementNode
            {
                Value = BindingFragments.Expression(new IntegerLiteralExpressionPrimaryNode { IntegerLiteral = BindingFragments.Token("1") }),
            },
            TupleLiteralElements = [],
        });
    }
}