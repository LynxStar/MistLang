using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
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
public sealed class StructFieldFactTests
{
    [Theory]
    [InlineData("local", true)]
    [InlineData("field", false)]
    [InlineData("replacement", false)]
    [InlineData("method", false)]
    [InlineData("ref field", false)]
    [InlineData("ref receiver", false)]
    [InlineData("loop", false)]
    [InlineData("class", false)]
    public void AGuardProvesOnlyTheCurrentFieldOfAValueLocal(string scenario, bool allowed)
    {
        var h = new HandBuiltRefinements();
        ConcreteType type = scenario == "class" ? HandBuiltModel.Class("Point") : HandBuiltModel.Struct("Point");
        var field = new Field("X", h.Between(h.Int, 0L, 7L), default, default) { DeclaringType = type };
        type.FieldsList.Add(field);
        var p = Local(type, "p");
        MemberAccessExpression x()
        {
            return new(HandBuiltModel.Node(), Read(p.Local), field.Name, field.Type, member: new FieldResult(field, type, []));
        }

        var inside = new List<Statement>();
        switch(scenario)
        {
            case "field":
                inside.Add(Evaluate(Assign(x(), h.Literal(7L))));
                break;
            case "replacement":
                inside.Add(Evaluate(Assign(Read(p.Local), Local(type, "other"))));
                break;
            case "method":
                var method = new Method("Reset", h.Int, [], default) { DeclaringType = type };
                var callee = new MemberAccessExpression(HandBuiltModel.Node(), Read(p.Local), method.Name, h.Int);
                inside.Add(Evaluate(new InvocationExpression(HandBuiltModel.Node(), callee, [], h.Int, method, [])));
                break;
            case "ref field":
            case "ref receiver":
                Expression target = scenario == "ref field" ? x() : Read(p.Local);
                var parameter = new Parameter("target", target.Type, new ParameterModifier(false, true, default, ByRefDirection.Ref));
                var reset = new Method("Reset", h.Int, [parameter], default);
                inside.Add(Evaluate(new InvocationExpression(HandBuiltModel.Node(), h.Literal(0L), [target], h.Int, reset, [target.Type])));
                break;
        }

        var increment = Evaluate(new CompoundAssignmentExpression(HandBuiltModel.Node(), x(), BinaryOperatorKind.Add, h.Literal(1L), field.Type, null, IncrementForm.Postfix)
        { ResultType = h.Int });
        inside.Add(scenario == "loop" ? new WhileStatement(Local(h.Bool), HandBuiltModel.Block(increment)) : increment);
        var body = HandBuiltModel.Block(Give(p, Local(type, "input")), If(h.Binary(x(), BinaryOperatorKind.LessThan, h.Literal(5L)), [.. inside]));
        var findings = h.Built.Analyze(new RefinementAnalyzer(), body);

        if(allowed)
        {
            Assert.Empty(findings);
        }
        else
        {
            Assert.Equal(scenario == "field" ? "MIST0271" : "MIST0272", Assert.Single(findings).Number.Value);
        }
    }
    [Theory]
    [InlineData("property pattern")]
    [InlineData("negated pattern")]
    [InlineData("tuple pattern")]
    [InlineData("list pattern count")]
    [InlineData("list pattern element")]
    [InlineData("switch pattern")]
    [InlineData("foreach")]
    [InlineData("from-end read")]
    [InlineData("from-end store")]
    [InlineData("from-end stored value")]
    [InlineData("compound property target")]
    [InlineData("compound indexer target")]
    public void AnImplicitCallOnAValueLocalKeepsAGuardOnlyWhenItWritesNothing(string scenario)
    {
        Assert.Empty(AfterImplicitCall(scenario, writes: false));
        Assert.Equal("MIST0272", Assert.Single(AfterImplicitCall(scenario, writes: true)).Number.Value);
    }

    [Fact]
    public void AGetterReadOnANestedValueKeepsAGuardOnTheOuterOne()
    {
        Assert.Empty(AfterImplicitCall("nested pattern", writes: true));
    }

    private static IReadOnlyList<Diagnostic> AfterImplicitCall(string scenario, bool writes)
    {
        var h = new HandBuiltRefinements();
        var type = HandBuiltModel.Struct("Point");
        var field = new Field("X", h.Between(h.Int, 0L, 7L), default, default) { DeclaringType = type };
        type.FieldsList.Add(field);
        var p = Local(type, "p");
        MemberAccessExpression x()
        {
            return new(HandBuiltModel.Node(), Read(p.Local), field.Name, field.Type, member: new FieldResult(field, type, []));
        }

        Block body(bool writing)
        {
            var returned = new ReturnStatement(h.Literal(2L), h.Int);
            return writing ? HandBuiltModel.Block(Evaluate(Assign(new FieldReferenceExpression(HandBuiltModel.Node(), field), h.Literal(7L))), returned) : HandBuiltModel.Block(returned);
        }

        Property getter(string name, bool writing)
        {
            return new Property(name, h.Int, default) { Getter = new PropertyAccessor { Body = body(writing) }, DeclaringType = type };
        }

        var one = new ComparisonPattern(HandBuiltModel.Node(), h.Int, ComparisonKind.Equal, h.Literal(1L));
        var writesElement = scenario is "list pattern element" or "compound indexer target";
        var count = getter("Count", writes && !writesElement);
        var element = new Indexer(h.Int, [new Parameter("at", h.Int)], default)
        {
            Getter = new PropertyAccessor { Body = body(writes && writesElement) },
            Setter = new PropertyAccessor { IsAuto = true },
            DeclaringType = type,
        };
        PropertyPattern reads(Property property, Pattern pattern)
        {
            return new(HandBuiltModel.Node(), type, [new PropertySubpattern(HandBuiltModel.Node(), property.Name, pattern, property.Type, new PropertyResult(property, type, []))]);
        }

        IsPatternExpression test(Pattern pattern, Expression? scrutinee = null)
        {
            return new(HandBuiltModel.Node(), scrutinee ?? Read(p.Local), pattern, h.Bool);
        }

        IndexExpression last()
        {
            return new(HandBuiltModel.Node(), Read(p.Local), h.Back(h.Literal(1L)), h.Int) { Indexer = element, FromEnd = new CountedIndexer(element, h.Int, count) };
        }

        var pair = h.Built.Interner.GetOrCreateTupleType([type, h.Int]);
        var inner = new Property("Inner", type, default) { Getter = new PropertyAccessor { IsAuto = true }, DeclaringType = type };
        var increment = new CompoundAssignmentExpression(HandBuiltModel.Node(), x(), BinaryOperatorKind.Add, h.Literal(1L), field.Type, null, IncrementForm.Postfix) { ResultType = h.Int };
        CompoundAssignmentExpression added(Expression target)
        {
            return new(HandBuiltModel.Node(), target, BinaryOperatorKind.Add, increment, h.Int, null, IncrementForm.None) { ResultType = h.Int };
        }

        Statement called = scenario switch
        {
            "property pattern" => Evaluate(test(reads(count, one))),
            "nested pattern" => Evaluate(test(reads(inner, reads(count, one)))),
            "negated pattern" => Evaluate(test(new NegatedPattern(HandBuiltModel.Node(), type, reads(count, one)))),
            "tuple pattern" => Evaluate(test(new TuplePattern(HandBuiltModel.Node(), [reads(count, one), one], pair, null, null),
                new TupleLiteralExpression(HandBuiltModel.Node(), [Read(p.Local), h.Literal(1L)], [null, null], pair))),
            "list pattern count" or "list pattern element" => Evaluate(test(new ListPattern(HandBuiltModel.Node(), [new ListPatternElement(one, false, h.Int)], type)
            { Reads = new CountedIndexer(element, h.Int, count) })),
            "switch pattern" => Evaluate(new SwitchExpression(HandBuiltModel.Node(), Read(p.Local),
                [new SwitchArm(HandBuiltModel.Node(), reads(count, one), null, h.Literal(1L)), new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), type, null), null, h.Literal(2L))], h.Int)),
            "foreach" => new ForEachStatement(new LocalVariable("item", h.Int), Read(p.Local), HandBuiltModel.Block())
            { GetEnumerator = new Method("GetEnumerator", h.Int, [], default) { Body = body(writes), DeclaringType = type } },
            "from-end read" => Evaluate(last()),
            "from-end store" => Evaluate(Assign(last(), h.Literal(3L))),
            "compound property target" => Evaluate(added(new MemberAccessExpression(HandBuiltModel.Node(), Read(p.Local), count.Name, h.Int, member: new PropertyResult(count, type, [])))),
            "compound indexer target" => Evaluate(added(new IndexExpression(HandBuiltModel.Node(), Read(p.Local), h.Literal(1L), h.Int) { Indexer = element })),
            _ => Evaluate(Assign(last(), increment)),
        };
        Statement[] guarded = scenario is "from-end stored value" or "compound property target" or "compound indexer target" ? [called] : [called, Evaluate(increment)];
        return h.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(Give(p, Local(type, "input")), If(h.Binary(x(), BinaryOperatorKind.LessThan, h.Literal(5L)), guarded)));
    }
}