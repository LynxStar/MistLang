using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationFragments;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class DeclarationMemberDecisionTests
{
    private readonly DeclarationFragments fragment = new();
    private ClassType Int => fragment.Built.Type("Int32");

    [Theory]
    [InlineData("Pair")]
    [InlineData("WithBlock")]
    [InlineData("int")]
    [InlineData("optional")]
    public void ADefaultOfATypeThatHasOne_IsAdmitted(string shape)
    {
        Int.Modifiers = Public with { IsIntrinsic = true, IsReadonly = true };
        IMistType type = Int;
        if(shape == "Pair")
        {
            var pair = fragment.Struct("Pair");
            _ = GenericDefaultShapes.Slot(pair, "a", Int, Literal(Int, 1));
            _ = GenericDefaultShapes.Slot(pair, "b", Int, Literal(Int, 2));
            type = pair;
        }
        else if(shape == "WithBlock")
        {
            var owner = fragment.Class("WithBlock");
            _ = GenericDefaultShapes.Slot(owner, "a", Int);
            _ = GenericDefaultShapes.Slot(owner, "b", Int);
            GenericDefaultShapes.Block(owner, new DefaultValueEntry("a", Literal(Int, 1)), new DefaultValueEntry("b", Literal(Int, 2)));
            type = owner;
        }
        else if(shape == "optional")
        {
            type = new UnionType([Int, fragment.Built.Type("Void")]);
        }

        var written = shape == "optional" ? "int?" : shape;
        var syntax = ParsedSyntax.Parse($"default({written})", MistParser.WithPositions.ParsePrimary);
        fragment.Root = Returning(new DefaultExpression(syntax, type));
        Assert.Empty(fragment.Run(new DefaultabilityAnalyzer()));
        Assert.Empty(fragment.Run(new DeclarationShapeAnalyzer()));
    }

    [Fact]
    public void ACompleteOperatorSetOnItsOwnType_IsAdmitted()
    {
        var ordered = fragment.Struct("Ordered");
        void declare(OperatorKind kind, IMistType result, params IMistType[] types)
        {
            ordered.OperatorsList.Add(new Operator(kind, result,
                [.. types.Select((t, i) => new Parameter($"p{i}", t))], Public with { IsStatic = true })
            {
                DeclaringType = ordered,
                DeclarationNode = Node(20 + ordered.OperatorsList.Count),
            });
        }

        OperatorKind[] comparisons = [OperatorKind.EqualEqual, OperatorKind.NotEqual, OperatorKind.LessThan,
            OperatorKind.GreaterThan, OperatorKind.LessThanOrEqual, OperatorKind.GreaterThanOrEqual];
        foreach(var kind in comparisons)
        {
            declare(kind, fragment.Built.Type("Boolean"), ordered, ordered);
        }

        declare(OperatorKind.Star, ordered, Int, ordered);
        declare(OperatorKind.Minus, ordered, ordered);
        Assert.Empty(fragment.Run(new DeclarationShapeAnalyzer()));
    }

    [Theory]
    [MemberData(nameof(OverloadDeclarations.Shapes), MemberType = typeof(OverloadDeclarations))]
    public void DistinctOrUnresolvedOverloadsAreAdmitted(string shape)
    {
        _ = new OverloadDeclarations(fragment).Pair(shape);

        Assert.Empty(fragment.Run(new DeclarationShapeAnalyzer()));
    }

    [Fact]
    public void SameSignatureUnderDifferentNamesIsAdmitted()
    {
        var sink = fragment.Class("Sink");
        _ = Method(sink, "Take", Int, Int);
        _ = Method(sink, "Give", Int, Int);

        Assert.Empty(fragment.Run(new DeclarationShapeAnalyzer()));
    }

    [Theory]
    [InlineData("argument")]
    [InlineData("closed-contract")]
    [InlineData("property-contract")]
    [InlineData("indexer")]
    [InlineData("name")]
    public void AMemberThatDoesNotRepeatAnInheritedSignature_IsNotARedeclaration(string shape)
    {
        var leaf = fragment.Class("Leaf");
        var text = fragment.Built.Type("String");
        if(shape == "closed-contract")
        {
            var box = fragment.Abstract("IBox<>");
            var t = Parameter(box, box.Scope, "T");
            _ = Method(box, "Wrap", t, t);
            leaf.BaseAbstractTypes.Add(new ConstructedType(box, [Int]));
            _ = Method(leaf, "Wrap", Int, Int);
        }
        else if(shape == "property-contract")
        {
            var sized = fragment.Abstract("ISized");
            leaf.BaseAbstractTypes.Add(sized);
            sized.PropertiesList.Add(new Property("Size", Int, Public) { DeclaringType = sized, DeclarationNode = Node(20), Getter = new PropertyAccessor() });
            leaf.PropertiesList.Add(new Property("Size", Int, Public)
            {
                DeclaringType = leaf,
                DeclarationNode = Node(30),
                Getter = new PropertyAccessor { Body = Returning(Literal(Int, 3)) },
            });
        }
        else
        {
            var root = fragment.Class("Root");
            leaf.BaseType = root;
            if(shape == "indexer")
            {
                root.IndexersList.Add(new Indexer(Int, [new Parameter("i", Int)], Public) { DeclaringType = root, DeclarationNode = Node(20) });
                leaf.IndexersList.Add(new Indexer(Int, [new Parameter("s", text)], Public) { DeclaringType = leaf, DeclarationNode = Node(30) });
            }
            else
            {
                _ = Method(root, shape == "name" ? "Give" : "Take", Int, Int);
                _ = Method(leaf, "Take", Int, shape == "name" ? Int : text);
            }
        }

        Assert.Empty(fragment.Run(new DeclarationShapeAnalyzer()));
    }
}