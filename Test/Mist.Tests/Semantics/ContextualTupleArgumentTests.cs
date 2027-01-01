using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.BindingFragments;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ContextualTupleArgumentTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABoundTupleOverloadBeatsTheUnknownTupleOverload(bool useBoundLocal)
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Api");
        var integer = f.Built.Type("Int32");
        var text = f.Built.Type("String");
        var bound = new TypeParameter("A", 0, owner.Scope, owner);
        var source = new TypeParameter("T", 1, owner.Scope, owner);
        source.ConstraintsList.Add(new TypeConstraint(bound));
        _ = f.Local("api", owner);
        _ = f.Local("value", useBoundLocal ? bound : source);
        _ = f.Local("number", integer);
        var target = new TupleType([bound, integer]);
        _ = Member(owner, "Pick", text, new TupleType([UnknownType.Instance, integer]));
        var method = Member(owner, "Pick", integer, target);
        const string argument = "(value, number)";

        var call = Assert.IsType<InvocationExpression>(f.BindPostfix($"api.Pick({argument})", f.Binding));

        Assert.Same(method, call.Method);
        Assert.Same(bound, Assert.IsType<TupleLiteralExpression>(Assert.Single(call.Arguments)).ContextualSlots?[0]);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    public void ABoundTupleResultWinsAnOverloadThroughSwitchArms(bool useBoundLocal, bool nested, bool incompatibleAlternative)
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Api");
        var integer = f.Built.Type("Int32");
        var bound = new TypeParameter("A", 0, owner.Scope, owner);
        var source = new TypeParameter("T", 1, owner.Scope, owner);
        source.ConstraintsList.Add(new TypeConstraint(bound));
        _ = f.Local("api", owner);
        _ = f.Local("value", useBoundLocal ? bound : source);
        _ = f.Local("number", integer);
        _ = f.Local("flag", f.Built.Type("Boolean"));
        var interner = f.Built.Interner;
        var target = interner.GetOrCreateTupleType([bound, incompatibleAlternative ? f.Built.Type("Int64") : integer]);
        var other = interner.GetOrCreateTupleType([incompatibleAlternative ? f.Built.Type("String") : UnknownType.Instance, integer]);
        _ = Member(owner, "Pick", integer, interner.GetOrCreateFunctionType([], other));
        var method = Member(owner, "Pick", integer, interner.GetOrCreateFunctionType([], target));
        const string tuple = "(value, number)";
        var first = nested ? $"flag switch {{ true => {tuple}, _ => {tuple} }}" : tuple;

        var call = Assert.IsType<InvocationExpression>(
            f.BindPostfix($"api.Pick(() => flag switch {{ true => {first}, _ => {tuple} }})", f.Binding));

        Assert.Same(method, call.Method);
        var callback = Assert.IsType<LambdaExpression>(Assert.Single(call.Arguments));
        Assert.Same(target, Assert.IsType<SwitchExpression>(callback.Result).Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnExactTupleElementBeatsAConstantNarrowing(bool useBoundLocal)
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Api");
        var integer = f.Built.Type("Int32");
        var octet = f.Built.Type("Byte");
        var bound = new TypeParameter("A", 0, owner.Scope, owner);
        var source = new TypeParameter("T", 1, owner.Scope, owner);
        source.ConstraintsList.Add(new TypeConstraint(bound));
        _ = f.Local("api", owner);
        _ = f.Local("value", useBoundLocal ? bound : source);
        _ = Member(owner, "Pick", octet, new TupleType([bound, octet]));
        var method = Member(owner, "Pick", integer, new TupleType([bound, integer]));

        var call = Assert.IsType<InvocationExpression>(f.BindPostfix("api.Pick((value, 1))", f.Binding));

        Assert.Same(method, call.Method);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheNearerBoundWinsBetweenTupleOverloads(bool useBoundLocal)
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Api");
        var integer = f.Built.Type("Int32");
        var upper = new TypeParameter("A", 0, owner.Scope, owner);
        var bound = new TypeParameter("B", 1, owner.Scope, owner);
        var source = new TypeParameter("T", 2, owner.Scope, owner);
        bound.ConstraintsList.Add(new TypeConstraint(upper));
        source.ConstraintsList.Add(new TypeConstraint(bound));
        _ = f.Local("api", owner);
        _ = f.Local("value", useBoundLocal ? bound : source);
        _ = f.Local("number", integer);
        _ = Member(owner, "Pick", integer, new TupleType([upper, integer]));
        var method = Member(owner, "Pick", integer, new TupleType([bound, integer]));
        const string argument = "(value, number)";

        var call = Assert.IsType<InvocationExpression>(f.BindPostfix($"api.Pick({argument})", f.Binding));

        Assert.Same(method, call.Method);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConstructionTrialUsesTheConversionsOfItsTupleArgument(bool useBoundLocal)
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Api");
        var box = HandBuiltModel.Class("Box");
        var other = HandBuiltModel.Class("Other");
        var integer = f.Built.Type("Int32");
        var text = f.Built.Type("String");
        var bound = new TypeParameter("A", 0, owner.Scope, owner);
        var source = new TypeParameter("T", 1, owner.Scope, owner);
        source.ConstraintsList.Add(new TypeConstraint(bound));
        _ = f.Local("api", owner);
        _ = f.Local("value", useBoundLocal ? bound : source);
        _ = f.Local("number", integer);
        var constructor = new Constructor("Box", box, [new Parameter("pair", new TupleType([bound, integer]))], DeclarationFragments.Public)
        {
            DeclaringType = box,
        };
        box.ConstructorsList.Add(constructor);
        var otherConstructor = new Constructor("Other", other, [new Parameter("pair", new TupleType([bound, text]))], DeclarationFragments.Public)
        {
            DeclaringType = other,
        };
        other.ConstructorsList.Add(otherConstructor);
        var method = Member(owner, "Pick", integer, box);
        _ = Member(owner, "Pick", integer, other);

        var call = Assert.IsType<InvocationExpression>(f.BindPostfix("api.Pick(new((value, number)))", f.Binding));

        Assert.Same(method, call.Method);
        Assert.Same(constructor, Assert.IsType<NewExpression>(Assert.Single(call.Arguments)).Constructor);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInlineLambdaUsesTheSelectedTupleSlot(bool nested)
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Api");
        var integer = f.Built.Type("Int32");
        var text = f.Built.Type("String");
        var bound = HandBuiltModel.Class("Base");
        var source = new TypeParameter("T", 0, owner.Scope, owner);
        source.ConstraintsList.Add(new TypeConstraint(bound));
        _ = f.Local("api", owner);
        _ = f.Local("value", source);

        IMistType slot(IMistType result)
        {
            var function = f.Built.Interner.GetOrCreateFunctionType([integer], result);
            return f.Built.Interner.GetOrCreateTupleType([bound,
                nested ? f.Built.Interner.GetOrCreateTupleType([bound, function]) : function]);
        }

        var method = Member(owner, "Pick", integer, slot(integer));
        _ = Member(owner, "Pick", integer, slot(text));
        var call = Assert.IsType<InvocationExpression>(f.BindPostfix(
            nested ? "api.Pick((value, (value, x => x)))" : "api.Pick((value, x => x))", f.Binding));
        var tuple = Assert.IsType<TupleLiteralExpression>(Assert.Single(call.Arguments));
        var element = nested ? Assert.IsType<TupleLiteralExpression>(tuple.Elements[1]).Elements[1] : tuple.Elements[1];

        Assert.Same(method, call.Method);
        Assert.Same(source, tuple.Elements[0].Type);
        Assert.Same(integer, Assert.Single(Assert.IsType<LambdaExpression>(element).Parameters).Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AUnionTupleConstituentSuppliesTheInlineLambdasResultTarget(bool useBoundLocal, bool asOverloadedArgument)
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Api");
        var integer = f.Built.Type("Int32");
        var text = f.Built.Type("String");
        var bound = new TypeParameter("A", 0, owner.Scope, owner);
        var source = new TypeParameter("T", 1, owner.Scope, owner);
        source.ConstraintsList.Add(new TypeConstraint(bound));
        _ = f.Local("value", source);
        _ = f.Local("returned", useBoundLocal ? bound : source);
        _ = f.Local("number", integer);
        var interner = f.Built.Interner;
        var resultType = interner.GetOrCreateTupleType([bound, integer]);
        var callbackType = interner.GetOrCreateFunctionType([], resultType);
        var constituent = interner.GetOrCreateTupleType([bound, callbackType]);
        var union = interner.GetOrCreateUnionType([constituent, text]);

        const string literal = "(value, () => (returned, number))";
        Expression value;
        if(asOverloadedArgument)
        {
            _ = f.Local("api", owner);
            var method = Member(owner, "Pick", integer, union);
            _ = Member(owner, "Pick", text, text);
            var call = Assert.IsType<InvocationExpression>(f.BindPostfix($"api.Pick({literal})", f.Binding));
            Assert.Same(method, call.Method);
            value = Assert.Single(call.Arguments);
        }
        else
        {
            using(f.Binding.PushTargetType(union))
            {
                value = ExpressionBinder.BindExpression(ParsedSyntax.Expression(literal), f.Binding, f.Builder);
            }
        }

        var tuple = Assert.IsType<TupleLiteralExpression>(value);
        Assert.Same(constituent, tuple.UnionEntry?.Constituent);
        Assert.Same(bound, tuple.ContextualSlots?[0]);
        var callback = Assert.IsType<LambdaExpression>(tuple.Elements[1]);
        Assert.Same(resultType, Assert.IsAssignableFrom<IFunctionType>(callback.Type).ReturnType);
        if(!useBoundLocal)
        {
            Assert.Same(bound, Assert.IsType<TupleLiteralExpression>(callback.Result).ContextualSlots?[0]);
        }

        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public void AStandaloneLambdaCanUseTheTupleSlotsResultType(bool hasParameter, bool nested, bool hasExactOverload)
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Api");
        var integer = f.Built.Type("Int32");
        var wider = f.Built.Type("Int64");
        var text = f.Built.Type("String");
        var bound = HandBuiltModel.Class("Base");
        var source = new TypeParameter("T", 0, owner.Scope, owner);
        source.ConstraintsList.Add(new TypeConstraint(bound));
        _ = f.Local("api", owner);
        _ = f.Local("value", source);
        _ = f.Local("number", integer);
        IReadOnlyList<IMistType> inputs = hasParameter ? [integer] : [];

        IMistType slot(IMistType result)
        {
            var function = f.Built.Interner.GetOrCreateFunctionType(inputs, result);
            return new TupleType([bound, nested ? new TupleType([bound, function]) : function]);
        }

        var method = Member(owner, "Pick", wider, slot(wider));
        _ = Member(owner, "Pick", integer, new TupleType([text, text]));
        if(hasExactOverload)
        {
            method = Member(owner, "Pick", integer, slot(integer));
        }

        var lambda = hasParameter ? "(Int32 x) => x" : "() => number";
        var argument = nested ? $"(value, (value, {lambda}))" : $"(value, {lambda})";

        var call = Assert.IsType<InvocationExpression>(f.BindPostfix($"api.Pick({argument})", f.Binding));
        var tuple = Assert.IsType<TupleLiteralExpression>(Assert.Single(call.Arguments));
        var element = nested ? Assert.IsType<TupleLiteralExpression>(tuple.Elements[1]).Elements[1] : tuple.Elements[1];

        Assert.Same(method, call.Method);
        Assert.Same(source, tuple.Elements[0].Type);
        var result = Assert.IsType<LambdaExpression>(element);
        Assert.Same(hasExactOverload ? integer : wider, Assert.IsAssignableFrom<IFunctionType>(result.Type).ReturnType);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ALambdaBodyConstructionUsesTheTupleSlotsResultType()
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Api");
        var item = HandBuiltModel.Class("Item");
        var integer = f.Built.Type("Int32");
        var text = f.Built.Type("String");
        _ = f.Local("api", owner);
        _ = f.Local("value", integer);
        var function = f.Built.Interner.GetOrCreateFunctionType([integer], item);
        var method = Member(owner, "Pick", integer, new TupleType([integer, function]));
        _ = Member(owner, "Pick", integer, new TupleType([text, text]));
        var call = Assert.IsType<InvocationExpression>(f.BindPostfix("api.Pick((value, (Int32 x) => new()))", f.Binding));
        var tuple = Assert.IsType<TupleLiteralExpression>(Assert.Single(call.Arguments));

        Assert.Same(method, call.Method);
        var result = Assert.IsType<LambdaExpression>(tuple.Elements[1]);
        Assert.Same(item, Assert.IsType<NewExpression>(result.Result).Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ATargetTypedConstructionUsesTheSelectedTupleSlot()
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Api");
        var item = HandBuiltModel.Class("Item");
        var integer = f.Built.Type("Int32");
        _ = f.Local("api", owner);
        _ = f.Local("value", integer);
        var method = Member(owner, "Pick", integer, new TupleType([integer, item]));
        _ = Member(owner, "Pick", integer, new TupleType([f.Built.Type("String"), item]));

        var call = Assert.IsType<InvocationExpression>(f.BindPostfix("api.Pick((value, new()))", f.Binding));
        var tuple = Assert.IsType<TupleLiteralExpression>(Assert.Single(call.Arguments));

        Assert.Same(method, call.Method);
        Assert.Same(item, Assert.IsType<NewExpression>(tuple.Elements[1]).Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AnInlineMethodGroupUsesTheSelectedTupleSlot()
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Api");
        var integer = f.Built.Type("Int32");
        var text = f.Built.Type("String");
        _ = f.Local("api", owner);
        _ = f.Local("value", integer);
        var method = Member(owner, "Pick", integer, new TupleType([integer, f.Built.Interner.GetOrCreateFunctionType([integer], integer)]));
        _ = Member(owner, "Pick", integer, new TupleType([integer, f.Built.Interner.GetOrCreateFunctionType([integer], text)]));
        var callback = Member(owner, "Transform", integer, integer);

        var call = Assert.IsType<InvocationExpression>(f.BindPostfix("api.Pick((value, api.Transform))", f.Binding));
        var tuple = Assert.IsType<TupleLiteralExpression>(Assert.Single(call.Arguments));

        Assert.Same(method, call.Method);
        Assert.Same(callback, Assert.IsType<FunctionReferenceExpression>(tuple.Elements[1]).Method);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void OverloadedMethodAcceptsALambdaReturningABoundTuple()
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Api");
        var integer = f.Built.Type("Int32");
        var text = f.Built.Type("String");
        var bound = HandBuiltModel.Class("Base");
        var source = new TypeParameter("T", 0, owner.Scope, owner);
        source.ConstraintsList.Add(new TypeConstraint(bound));
        _ = f.Local("api", owner);
        _ = f.Local("value", source);
        _ = f.Local("number", integer);
        var target = f.Built.Interner.GetOrCreateTupleType([bound, integer]);
        var wrong = f.Built.Interner.GetOrCreateTupleType([text, integer]);
        var method = Member(owner, "Pick", integer, f.Built.Interner.GetOrCreateFunctionType([], target));
        _ = Member(owner, "Pick", integer, f.Built.Interner.GetOrCreateFunctionType([], wrong));

        var call = Assert.IsType<InvocationExpression>(f.BindPostfix("api.Pick(() => (value, number))", f.Binding));
        var result = Assert.IsType<LambdaExpression>(Assert.Single(call.Arguments));
        var tuple = Assert.IsType<TupleLiteralExpression>(result.Result);

        Assert.Same(method, call.Method);
        Assert.Same(bound, tuple.ContextualSlots?[0]);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AKnownIncompatibleLambdaResultRemainsInapplicableInsideATuple()
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Api");
        var bound = HandBuiltModel.Class("Base");
        var source = new TypeParameter("T", 0, owner.Scope, owner);
        source.ConstraintsList.Add(new TypeConstraint(bound));
        var integer = f.Built.Type("Int32");
        var text = f.Built.Type("String");
        _ = f.Local("api", owner);
        _ = f.Local("value", source);
        _ = f.Local("text", text);
        var callback = f.Built.Interner.GetOrCreateFunctionType([integer], f.Built.Type("Int64"));
        _ = Member(owner, "Pick", integer, new TupleType([bound, callback]));
        _ = Member(owner, "Pick", integer, new TupleType([text, text]));

        _ = Assert.IsType<ErrorExpression>(f.BindPostfix("api.Pick((value, (Int32 x) => text))", f.Binding));

        Assert.Equal("MIST0390", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Theory]
    [InlineData(false, "tuple", false)]
    [InlineData(false, "tuple", true)]
    [InlineData(true, "tuple", false)]
    [InlineData(true, "tuple", true)]
    [InlineData(true, "delegate", false)]
    [InlineData(true, "delegate", true)]
    [InlineData(false, "optional", false)]
    [InlineData(false, "optional", true)]
    [InlineData(false, "void", false)]
    [InlineData(false, "void", true)]
    [InlineData(false, "unknown", false)]
    [InlineData(false, "unknown", true)]
    public void ABoundTupleResultSelectsTheMoreSpecificCallback(bool nested, string competitor, bool useBoundLocal)
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Api");
        var integer = f.Built.Type("Int32");
        var bound = new TypeParameter("A", 0, owner.Scope, owner);
        var source = new TypeParameter("T", 1, owner.Scope, owner);
        source.ConstraintsList.Add(new TypeConstraint(bound));
        _ = f.Local("api", owner);
        _ = f.Local("value", useBoundLocal ? bound : source);
        _ = f.Local("number", integer);

        var interner = f.Built.Interner;
        var target = interner.GetOrCreateFunctionType([], interner.GetOrCreateTupleType([bound, integer]));
        var widerTuple = interner.GetOrCreateTupleType([UnknownType.Instance, integer]);
        IMistType other = competitor switch
        {
            "delegate" => new ClassType("Delegate", "System", null, null, null),
            "optional" => interner.GetOrCreateFunctionType([], interner.GetOrCreateUnionType([widerTuple, f.Built.Type("Void")])),
            "void" => interner.GetOrCreateFunctionType([], f.Built.Type("Void")),
            "unknown" => interner.GetOrCreateFunctionType([], UnknownType.Instance),
            _ => interner.GetOrCreateFunctionType([], widerTuple),
        };
        _ = Member(owner, "Pick", f.Built.Type("String"), nested ? new TupleType([other, integer]) : other);
        var selected = Member(owner, "Pick", integer, nested ? new TupleType([target, integer]) : target);
        const string lambda = "() => (value, number)";
        var argument = nested ? $"({lambda}, number)" : lambda;

        var call = Assert.IsType<InvocationExpression>(f.BindPostfix($"api.Pick({argument})", f.Binding));
        var actual = Assert.Single(call.Arguments);
        var callback = Assert.IsType<LambdaExpression>(nested ? Assert.IsType<TupleLiteralExpression>(actual).Elements[0] : actual);
        var result = Assert.IsType<TupleLiteralExpression>(callback.Result);

        Assert.Same(selected, call.Method);
        Assert.Same(target.ReturnType, Assert.IsAssignableFrom<IFunctionType>(callback.Type).ReturnType);
        Assert.Same(bound, result.ContextualSlots?[0] ?? result.Elements[0].Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnIndexerSettlesTheLambdaInItsTupleArgument(bool overloaded)
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Api");
        var integer = f.Built.Type("Int32");
        var wider = f.Built.Type("Int64");
        var text = f.Built.Type("String");
        var bound = HandBuiltModel.Class("Base");
        var source = new TypeParameter("T", 0, owner.Scope, owner);
        source.ConstraintsList.Add(new TypeConstraint(bound));
        _ = f.Local("api", owner);
        _ = f.Local("value", source);
        var target = f.Built.Interner.GetOrCreateTupleType([bound, f.Built.Interner.GetOrCreateFunctionType([integer], wider)]);
        var selected = new Indexer(integer, [new Parameter("key", target)], new MemberModifiers()) { DeclaringType = owner };
        owner.IndexersList.Add(selected);
        if(overloaded)
        {
            var wrong = f.Built.Interner.GetOrCreateTupleType([text, text]);
            owner.IndexersList.Add(new Indexer(integer, [new Parameter("key", wrong)], new MemberModifiers()) { DeclaringType = owner });
        }

        var index = Assert.IsType<IndexExpression>(f.BindPostfix("api[(value, (Int32 x) => x)]", f.Binding));
        var tuple = Assert.IsType<TupleLiteralExpression>(index.Index);
        var result = Assert.IsType<LambdaExpression>(tuple.Elements[1]);

        Assert.Same(selected, index.Indexer);
        Assert.Same(target, index.ParameterType);
        Assert.Same(wider, Assert.IsAssignableFrom<IFunctionType>(result.Type).ReturnType);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("tuple")]
    [InlineData("union")]
    [InlineData("operator")]
    [InlineData("implicit-operator")]
    public void AConversionSuppliesTheInlineLambdasTupleResultTarget(string destination)
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Api");
        var integer = f.Built.Type("Int32");
        var bound = new TypeParameter("A", 0, owner.Scope, owner);
        var source = new TypeParameter("T", 1, owner.Scope, owner);
        source.ConstraintsList.Add(new TypeConstraint(bound));
        _ = f.Local("value", source);
        _ = f.Local("number", integer);
        var interner = f.Built.Interner;
        var resultType = interner.GetOrCreateTupleType([bound, integer]);
        var callbackType = interner.GetOrCreateFunctionType([], resultType);
        var parameter = interner.GetOrCreateTupleType([bound, callbackType]);
        var target = destination == "union" ? interner.GetOrCreateUnionType([parameter, f.Built.Type("String")]) : parameter;
        CastOperator? selected = null;
        var isImplicit = destination == "implicit-operator";
        if(destination is "operator" or "implicit-operator")
        {
            selected = HandBuiltModel.Conversion(owner, parameter, owner, isImplicit);
            _ = HandBuiltModel.Conversion(owner, interner.GetOrCreateTupleType([f.Built.Type("String"), callbackType]), owner, isImplicit);
            target = owner;
        }

        const string literal = "(value, () => (value, number))";
        Expression operand;
        if(isImplicit)
        {
            using(f.Binding.PushTargetType(target))
            {
                var conversion = Assert.IsType<ImplicitConversionExpression>(ExpressionBinder.BindExpression(ParsedSyntax.Expression(literal), f.Binding, f.Builder));
                Assert.Same(selected, conversion.Operator);
                operand = conversion.Operand;
            }
        }
        else
        {
            f.Register(new TypeAlias("Target", "Probe", f.Types, null, At<TypeAliasDeclarationNode>()) { AliasedType = target });
            var boundCast = Assert.IsType<CastExpression>(
                ExpressionBinder.BindExpression(ParsedSyntax.Expression($"(Target){literal}"), f.Binding, f.Builder));
            Assert.Same(selected, boundCast.Operator);
            operand = boundCast.Operand;
        }

        var tuple = Assert.IsType<TupleLiteralExpression>(operand);
        var callback = Assert.IsType<LambdaExpression>(tuple.Elements[1]);

        Assert.Same(bound, tuple.ContextualSlots?[0]);
        Assert.Same(resultType, Assert.IsAssignableFrom<IFunctionType>(callback.Type).ReturnType);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }
}