using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

using static Mist.Tests.Helpers.HandBuiltRefinements;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class RefinementMemberAdmissionTests
{
    private readonly HandBuiltRefinements h = new();
    private readonly ConcreteType holder = HandBuiltModel.Class("Holder");

    [Theory]
    [InlineData("literal")]
    [InlineData("refined parameter")]
    [InlineData("branch returns")]
    [InlineData("forwarding")]
    [InlineData("nested lambda")]
    [InlineData("getter")]
    [InlineData("indexer")]
    [InlineData("copied getter")]
    [InlineData("widened byte")]
    [InlineData("widened field")]
    public void AUseCanReadTheRangeLiftedFromTheSelectedMember(string producer)
    {
        var receiver = Local(holder);
        var adult = h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 18L);
        var digit = h.Between(h.Int, 0L, 9L);
        var percent = h.Between(h.Int, 0L, 100L);
        var body = HandBuiltModel.Block(Return(h.Literal(20L)));
        var temporary = Local(h.Int, "copy");
        Statement[] proof;
        switch(producer)
        {
            case "getter":
            case "copied getter":
                var getter = Getter("Age", h.Literal(40L));
                var read = Member(receiver, getter);
                proof = producer == "getter" ? [Need(read, adult)] : [Give(temporary, read), Need(temporary, adult)];
                break;
            case "indexer":
                var indexer = new Indexer(h.Int, [new Parameter("i", h.Int)], new MemberModifiers())
                {
                    DeclaringType = holder,
                    Getter = new PropertyAccessor { Body = HandBuiltModel.Block(Return(h.Literal(25L))) },
                };
                proof = [Need(new IndexExpression(HandBuiltModel.Node(), receiver, h.Literal(0L), h.Int)
                    { Indexer = indexer, ParameterType = h.Int }, adult)];
                break;
            case "refined parameter":
                var parameter = new Parameter("p", percent);
                var pick = new Method("Pick", h.Int, [parameter], new MemberModifiers())
                {
                    Body = HandBuiltModel.Block(Return(Read(new LocalVariable(parameter.Name, percent) { Parameter = parameter }))),
                };
                proof = [Need(Invoke(pick, h.Literal(50L)), percent)];
                break;
            case "widened field":
                var field = new Field("adult", adult, default, new MemberModifiers()) { DeclaringType = holder };
                var member = new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type,
                    member: new FieldResult(field, holder, []));
                proof = [Give(temporary, new ImplicitConversionExpression(HandBuiltModel.Node(), member, h.Int, [])), Need(temporary, adult)];
                break;
            case "widened byte":
                var octet = h.Built.Type("Byte");
                var tiny = new Method("Tiny", octet, [], new MemberModifiers())
                {
                    Body = HandBuiltModel.Block(new ReturnStatement(h.Literal(5L, octet), octet)),
                };
                proof = [Give(temporary, new ImplicitConversionExpression(HandBuiltModel.Node(), Invoke(tiny), h.Int, [])), Need(temporary, digit)];
                break;
            default:
                var memberBody = producer switch
                {
                    "branch returns" => HandBuiltModel.Block(If(Local(h.Bool), Return(h.Literal(18L))), Return(h.Literal(30L))),
                    "forwarding" => HandBuiltModel.Block(Return(Invoke(new Method("Inner", h.Int, [], new MemberModifiers()) { Body = body }))),
                    "nested lambda" => HandBuiltModel.Block(
                        Evaluate(new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(Return(h.Literal(5L))), false,
                            h.Built.Interner.GetOrCreateFunctionType([], h.Int))), Return(h.Literal(21L))),
                    _ => body,
                };
                proof = [Need(Invoke(new Method("Produce", h.Int, [], new MemberModifiers()) { Body = memberBody }), adult)];
                break;
        }

        AssertAdmitted(proof);
    }

    [Fact]
    public void AGetterReturningASizedFieldsLengthSuppliesAnIndexFact()
    {
        var receiver = Local(holder);
        var cells = new Field("cells", h.Sequence(length: 3L), default, new MemberModifiers()) { DeclaringType = holder };
        var count = Getter("Three", h.Length(new FieldReferenceExpression(HandBuiltModel.Node(), cells)));

        AssertAdmitted(Evaluate(h.At(h.Array(4L), Member(receiver, count))));
    }

    [Theory]
    [InlineData(3L, 1L, false)]
    [InlineData(3L, 3L, true)]
    [InlineData(3L, 1L, true)]
    [InlineData(9L, 1L, true)]
    public void FromEndUsesTheSelectedCountAndTheSelectedIndexersRequirement(long length, long position, bool fromEnd)
    {
        var backing = new Field("cells", h.Sequence(length: length), default, new MemberModifiers()) { DeclaringType = holder };
        var count = Getter("Count", h.Length(new FieldReferenceExpression(HandBuiltModel.Node(), backing)));
        var receiver = Local(holder);
        var bound = new PropertyReferenceExpression(HandBuiltModel.Node(), count);
        var target = IndexRange(bound);
        var indexer = new Indexer(h.Int, [new Parameter("slot", target)], new MemberModifiers()) { DeclaringType = holder };
        var offset = h.Literal(position);
        var read = new IndexExpression(HandBuiltModel.Node(), receiver, fromEnd ? h.Back(offset) : offset, h.Int)
        {
            Indexer = indexer,
            ParameterType = target,
            FromEnd = fromEnd ? new CountedIndexer(indexer, target, count) : null,
        };
        AssertAdmitted(Evaluate(read));
    }

    [Fact]
    public void AFromEndReadUsesTheCountMemberRecordedForThatIndexer()
    {
        var count = Getter("Count", h.Literal(9L));
        holder.PropertiesList.Add(count);
        holder.PropertiesList.Add(Getter("Length", h.Literal(5L)));
        var target = h.Refine(h.Int, ComparisonKind.Equal, 8L, null);
        var indexer = new Indexer(h.Int, [new Parameter("slot", target)], new MemberModifiers()) { DeclaringType = holder };
        var read = new IndexExpression(HandBuiltModel.Node(), Local(holder), h.Back(h.Literal(1L)), h.Int)
        {
            Indexer = indexer,
            ParameterType = target,
            FromEnd = new CountedIndexer(indexer, target, count),
        };

        AssertAdmitted(Evaluate(read));
    }

    [Theory]
    [InlineData(3L, 3, false, false)]
    [InlineData(3L, 1, true, false)]
    [InlineData(9L, 3, false, false)]
    [InlineData(9L, 9, false, true)]
    [InlineData(9L, 1, false, false)]
    public void OnlyTheListPositionsThatCanBeReadOweTheIndexersRequirement(long length, int elements, bool tail, bool discard)
    {
        var count = Getter("Count", h.Literal(length));
        var target = IndexRange(h.Literal(3L));
        var indexer = new Indexer(h.Int, [new Parameter("slot", target)], new MemberModifiers()) { DeclaringType = holder };
        var list = new List<ListPatternElement>();
        if(tail)
        {
            list.Add(new ListPatternElement(null, true, null));
        }

        for(var i = 0; i < elements; i++)
        {
            list.Add(new ListPatternElement(new CatchAllPattern(HandBuiltModel.Node(), h.Int, discard ? null : Local(h.Int, $"p{i}").Local), false, h.Int));
        }

        if(!tail && elements == 1)
        {
            list.Add(new ListPatternElement(null, true, null));
        }

        var pattern = new ListPattern(HandBuiltModel.Node(), list, holder) { Reads = new CountedIndexer(indexer, target, count) };
        AssertAdmitted(Evaluate(new IsPatternExpression(HandBuiltModel.Node(), Local(holder), pattern, h.Bool)));
    }

    [Fact]
    public void TheIndexerAndMethodCanBothReadTheLowerBoundOfAGetterResult()
    {
        var receiver = Local(holder);
        var count = new Property("Count", h.Int, new MemberModifiers())
        {
            DeclaringType = holder,
            Getter = new PropertyAccessor
            {
                Body = HandBuiltModel.Block(If(Local(h.Bool), Return(h.Literal(3L))), Return(h.Literal(5L))),
            },
        };
        var target = IndexRange(new PropertyReferenceExpression(HandBuiltModel.Node(), count));
        var indexer = new Indexer(h.Int, [new Parameter("slot", target)], new MemberModifiers()) { DeclaringType = holder };
        var method = new Method("Take", h.Int, [new Parameter("n", target)], new MemberModifiers()) { DeclaringType = holder };
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, h.Int);
        var call = new InvocationExpression(HandBuiltModel.Node(), callee, [h.Literal(2L)], h.Int, method, [target]);
        var access = new IndexExpression(HandBuiltModel.Node(), receiver, h.Literal(2L), h.Int) { Indexer = indexer, ParameterType = target };

        AssertAdmitted(Evaluate(call), Evaluate(access));
    }

    [Fact]
    public void AUserIndexerReadAndWriteUseItsRecordedParameterPredicate()
    {
        var target = IndexRange(h.Literal(5L));
        var indexer = new Indexer(h.Int, [new Parameter("slot", target)], new MemberModifiers())
        {
            DeclaringType = holder,
            Getter = new PropertyAccessor(),
            Setter = new PropertyAccessor(),
        };
        var receiver = Local(holder, "buffer");
        var i = Local(h.Int, "i");
        IndexExpression at(Expression index)
        {
            return new(HandBuiltModel.Node(), receiver, index, h.Int) { Indexer = indexer, ParameterType = target };
        }

        var guard = h.And(h.Binary(i, BinaryOperatorKind.GreaterThanOrEqual, h.Literal(0L)),
            h.Binary(i, BinaryOperatorKind.LessThan, h.Literal(5L)));
        AssertAdmitted(Evaluate(at(h.Literal(4L))), Evaluate(Assign(at(h.Literal(0L)), h.Literal(1L))),
            If(guard, Evaluate(at(i))), Evaluate(Assign(at(h.Literal(4L)), h.Literal(1L))));
    }

    [Fact]
    public void AnIndexOwesOnlyTheSelectedOverloadsContract()
    {
        var ignored = IndexRange(h.Literal(3L));
        var chosen = new Indexer(h.String, [new Parameter("i", h.Int)], new MemberModifiers()) { DeclaringType = holder };
        holder.IndexersList.Add(new Indexer(h.String, [new Parameter("i", ignored)], new MemberModifiers()) { DeclaringType = holder });
        holder.IndexersList.Add(chosen);
        var access = new IndexExpression(HandBuiltModel.Node(), Local(holder), h.Literal(-1L), h.String)
        {
            Indexer = chosen,
            ParameterType = h.Int,
        };

        AssertAdmitted(Evaluate(access));
    }

    private RefinedType IndexRange(Expression bound)
    {
        return RefinePattern(h.Int,
        new ConjunctionPattern(HandBuiltModel.Node(), h.Int,
            [h.Compare(h.Int, ComparisonKind.GreaterThanOrEqual, 0L), h.Compare(h.Int, ComparisonKind.LessThan, bound)]), null);
    }

    private static InvocationExpression Invoke(Method method, params Expression[] arguments)
    {
        return new(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType,
            method, [.. method.ParametersList.Select(p => p.Type)]);
    }

    private static MemberAccessExpression Member(Expression receiver, Property property)
    {
        return new(HandBuiltModel.Node(), receiver, property.Name, property.Type, member: new PropertyResult(property, receiver.Type, []));
    }

    private Property Getter(string name, Expression value)
    {
        return new(name, h.Int, new MemberModifiers())
        {
            DeclaringType = holder,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(Return(value)) },
        };
    }

    private ReturnStatement Return(Expression value)
    {
        return new(value, h.Int);
    }

    private void AssertAdmitted(params Statement[] statements)
    {
        Assert.Empty(h.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(statements)));
    }
}