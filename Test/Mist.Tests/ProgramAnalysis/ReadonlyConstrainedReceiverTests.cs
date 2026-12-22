using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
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

namespace Mist.Tests.ProgramAnalysis;

public sealed class ReadonlyConstrainedReceiverTests
{
    private const string Value = "a value of readonly type parameter 'T'";

    private readonly HandBuiltModel model = new();
    private readonly ClassType bound = HandBuiltModel.Class("Bound");
    private readonly StructType point = HandBuiltModel.Struct("Pt");
    private readonly ClassType integer;
    private readonly Field count;
    private readonly Field inner;
    private readonly Field spot;
    private readonly Field x;
    private readonly Property level;
    private readonly Property loud;
    private readonly Method bump;
    private readonly Method peek;

    public ReadonlyConstrainedReceiverTests()
    {
        integer = model.Type("Int32");
        count = new Field("Count", integer, default, default) { DeclaringType = bound };
        inner = new Field("Inner", bound, default, default) { DeclaringType = bound };
        spot = new Field("Spot", point, default, default) { DeclaringType = bound };
        x = new Field("X", integer, default, default) { DeclaringType = point };
        var writes = HandBuiltModel.Block(new ExpressionStatement(Assign(new FieldReferenceExpression(HandBuiltModel.Node(), count))));
        level = new Property("Level", integer, default) { Getter = new PropertyAccessor { IsAuto = true }, Setter = new PropertyAccessor { IsAuto = true }, DeclaringType = bound };
        loud = new Property("Loud", integer, default) { Getter = new PropertyAccessor { Body = writes }, DeclaringType = bound };
        bump = new Method("Bump", integer, [], default) { Body = writes, DeclaringType = bound };
        peek = new Method("Peek", integer, [], new MemberModifiers { IsReadonly = true }) { DeclaringType = bound };
        bound.FieldsList.AddRange([count, inner, spot]);
        bound.PropertiesList.AddRange([level, loud]);
        bound.MethodsList.AddRange([bump, peek]);
        point.FieldsList.Add(x);
    }

    [Theory]
    [InlineData("call", "MIST0253", "Cannot call 'Bump' on " + Value + ": it is not readonly.")]
    [InlineData("call on an optional", "MIST0253", "Cannot call 'Bump' on " + Value + ": it is not readonly.")]
    [InlineData("call through the bound", "MIST0253", "Cannot call 'Bump' on " + Value + ": it is not readonly.")]
    [InlineData("method group", "MIST0253", "Cannot call 'Bump' on " + Value + ": it is not readonly.")]
    [InlineData("getter", "MIST0253", "Cannot call 'Loud' on " + Value + ": it is not readonly.")]
    [InlineData("property pattern", "MIST0253", "Cannot call 'Loud' on " + Value + ": it is not readonly.")]
    [InlineData("setter", "MIST0254", "Cannot set 'Level' on " + Value + ": a readonly parameter admits no setter.")]
    [InlineData("field", "MIST0252", "Cannot assign to field 'Count' of " + Value + ".")]
    [InlineData("field of a stored struct", "MIST0252", "Cannot assign to field 'X' of " + Value + ".")]
    [InlineData("exchange", "MIST0252", "Cannot assign to field 'Count' of " + Value + ".")]
    [Trait("Tier", "2")]
    public void ANonReadonlyMemberOfAReadonlyConstrainedValueIsRefusedOnce(string form, string number, string message)
    {
        var finding = Assert.Single(Analyze(form, TypeParameterConstraintKind.Readonly));

        Assert.Equal(number, finding.Number.Value);
        Assert.Equal(message, finding.Message);
    }

    [Theory]
    [InlineData("readonly call")]
    [InlineData("field read")]
    [InlineData("auto getter")]
    [InlineData("call on what a field refers to")]
    [InlineData("nested pattern on what a field refers to")]
    [Trait("Tier", "2")]
    public void AReadOfAReadonlyConstrainedValueAndAUseOfWhatItRefersToAreAdmitted(string form)
    {
        Assert.Empty(Analyze(form, TypeParameterConstraintKind.Readonly));
    }

    [Theory]
    [InlineData("call", TypeParameterConstraintKind.Mutable)]
    [InlineData("getter", TypeParameterConstraintKind.Mutable)]
    [InlineData("property pattern", TypeParameterConstraintKind.Mutable)]
    [InlineData("setter", TypeParameterConstraintKind.Mutable)]
    [InlineData("field", TypeParameterConstraintKind.Mutable)]
    [InlineData("call", TypeParameterConstraintKind.Class)]
    [InlineData("setter", TypeParameterConstraintKind.Class)]
    [InlineData("field", TypeParameterConstraintKind.Class)]
    [Trait("Tier", "2")]
    public void AParameterWithoutTheReadonlyConstraintIsMutatedFreely(string form, TypeParameterConstraintKind constraint)
    {
        Assert.Empty(Analyze(form, constraint));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AReadonlyParameterOfAReadonlyConstrainedTypeIsOneComplaintNamingTheParameter()
    {
        foreach(var form in new[] { "call", "property pattern", "field" })
        {
            var finding = Assert.Single(Analyze(form, TypeParameterConstraintKind.Readonly, readonlyParameter: true));

            Assert.Contains("readonly parameter 't'", finding.Message);
        }
    }

    [Theory]
    [InlineData(TypeParameterConstraintKind.Readonly, "MIST0252")]
    [InlineData(TypeParameterConstraintKind.Mutable, null)]
    [Trait("Tier", "1")]
    public void AWritableReferenceToAFieldOfTheValueIsAWriteOfIt(TypeParameterConstraintKind constraint, string? expected)
    {
        var target = Read(Local(constraint, readonlyParameter: false), count);

        Assert.Equal(expected, ReadonlyParameterReceivers.WriteThrough(target, new CloneDerivation([]), writableReference: true)?.Diagnostic.Number.Value);
    }

    private IReadOnlyList<Diagnostic> Analyze(string form, TypeParameterConstraintKind constraint, bool readonlyParameter = false)
    {
        var t = Local(constraint, readonlyParameter);
        var node = HandBuiltModel.Node();
        Expression site = form switch
        {
            "call" => Call(t, bump),
            "call on an optional" => Call(new LocalReferenceExpression(node, new LocalVariable("o", new UnionType([t.Type, model.Type("Void")]))), bump),
            "call through the bound" => Call(new CastExpression(node, t, bound, [], bound), bump),
            "method group" => new FunctionReferenceExpression(node, t, bump, new FunctionType([], integer)),
            "getter" => Get(t, loud),
            "property pattern" => Test(t, new PropertyPattern(node, t.Type, [Subpattern(loud)])),
            "setter" => Assign(Get(t, level)),
            "field" => Assign(Read(t, count)),
            "field of a stored struct" => Assign(Read(Read(t, spot), x)),
            "exchange" => new SwapExpression(node, Read(t, count), new LocalReferenceExpression(node, new LocalVariable("other", integer)), model.Type("Void")),
            "readonly call" => Call(t, peek),
            "field read" => Read(t, count),
            "auto getter" => Get(t, level),
            "call on what a field refers to" => Call(Read(t, inner), bump),
            "nested pattern on what a field refers to" => Test(t, new PropertyPattern(node, t.Type,
                [new PropertySubpattern(node, inner.Name, new PropertyPattern(node, bound, [Subpattern(loud)]), bound, new FieldResult(inner, bound, []))])),
            _ => throw new ArgumentOutOfRangeException(nameof(form)),
        };

        return model.Analyze(new ReadonlyAnalyzer(), HandBuiltModel.Block(new ExpressionStatement(site)));
    }

    private LocalReferenceExpression Local(TypeParameterConstraintKind constraint, bool readonlyParameter)
    {
        var type = new TypeParameter("T", 0, new Scope(null), null);
        type.ConstraintsList.AddRange([new TypeConstraint(bound), new KeywordConstraint(constraint)]);
        var modifier = new ParameterModifier(readonlyParameter, false, OwnershipKind.Unrestricted, ByRefDirection.None);
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("t", type) { Parameter = new Parameter("t", type, modifier) });
    }

    private IsPatternExpression Test(Expression scrutinee, Pattern pattern)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), scrutinee, pattern, model.Type("Boolean"));
    }

    private PropertySubpattern Subpattern(Property property)
    {
        var binding = new CatchAllPattern(HandBuiltModel.Node(), integer, new LocalVariable("read", integer));
        return new PropertySubpattern(HandBuiltModel.Node(), property.Name, binding, integer, new PropertyResult(property, bound, []));
    }

    private AssignmentExpression Assign(Expression target)
    {
        return new AssignmentExpression(HandBuiltModel.Node(), target, HandBuiltModel.Literal(integer, 1L), integer);
    }

    private static MemberAccessExpression Read(Expression receiver, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type, member: new FieldResult(field, field.DeclaringType!, []));
    }

    private static MemberAccessExpression Get(Expression receiver, Property property)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, property.Name, property.Type, member: new PropertyResult(property, property.DeclaringType!, []));
    }

    private static InvocationExpression Call(Expression receiver, Method method)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, method.ReturnType), [], method.ReturnType, method, []);
    }
}