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
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class PositionArgumentTests
{
    [Theory]
    [InlineData("element", "Int32", true)]
    [InlineData("element", "String", false)]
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

    private static (object? Chosen, object Narrow) Bound(BindingFragments f, string form, IMistType element)
    {
        var (owner, pack) = Owner(f, element);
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
            _ = BindingFragments.Member(target, "Take", number, type);
            target.IndexersList.Add(new Indexer(number, [new Parameter("x", type)], DeclarationFragments.Public)
            {
                DeclaringType = target,
                Getter = new PropertyAccessor(),
            });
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

        var bound = BodyWalker.DescendantsAndSelf(reading.ExpressionBody!).ToList();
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