using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class InitializerFactFlowTests
{
    private readonly HandBuiltRefinements h = new();

    [Theory]
    [InlineData("setter", true)]
    [InlineData("auto setter", false)]
    [InlineData("Add", true)]
    [InlineData("readonly Add", false)]
    [InlineData("readonly Add by ref", true)]
    [InlineData("abstract auto setter", true)]
    public void AnInitializerEntryForgetsOnlyFieldsItsCallMayWrite(string entryKind, bool writes)
    {
        var owner = HandBuiltModel.Class("Owner");
        var count = new Field("Count", h.Int, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = owner };
        owner.FieldsList.Add(count);
        var restore = HandBuiltRefinements.Assign(new FieldReferenceExpression(HandBuiltModel.Node(20), count), h.Literal(10L));
        var overwrite = HandBuiltModel.Block(HandBuiltRefinements.Evaluate(
            HandBuiltRefinements.Assign(new FieldReferenceExpression(HandBuiltModel.Node(70), count), h.Literal(0L))));
        var box = HandBuiltModel.Class("Box");
        var constructor = new Constructor(box.Name, box, [], DeclarationFragments.Public);
        box.ConstructorsList.Add(constructor);
        var entries = entryKind switch
        {
            "setter" => NamedEntries(box, restore, new PropertyAccessor { Body = overwrite }),
            "auto setter" => NamedEntries(box, restore, new PropertyAccessor { IsAuto = true }),
            "abstract auto setter" => NamedEntries(box, restore, new PropertyAccessor { IsAuto = true }, new AbstractType("IBox", "Probe", new Scope(null), null, null)),
            "Add" => [AddEntry(box, restore, overwrite, DeclarationFragments.Public)],
            "readonly Add" => [AddEntry(box, restore, null, DeclarationFragments.Public with { IsReadonly = true })],
            "readonly Add by ref" => [AddEntry(box, restore, null, DeclarationFragments.Public with { IsReadonly = true }, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref))],
            _ => throw new InvalidOperationException(entryKind),
        };

        var creation = new NewExpression(HandBuiltModel.Node(), box, [], constructor, entries, []);
        var result = HandBuiltRefinements.Local(box, "box");
        var ten = h.Refine(h.Int, ComparisonKind.Equal, 10L, "Ten");
        var after = HandBuiltRefinements.Need(new FieldReferenceExpression(HandBuiltModel.Node(40), count), ten);
        var body = HandBuiltModel.Block(HandBuiltRefinements.Give(result, creation), after);

        var findings = h.Built.Analyze(new RefinementAnalyzer(), body, [owner, box], owner);

        Assert.Equal(writes ? [("MIST0272", 41)] : [],
            findings.Select(finding => (finding.Number.Value, finding.Position().Start.Column)));
    }

    [Fact]
    public void ACollectionInitializerLendEndsFactsAboutTheLentLocation()
    {
        var ticket = (ConcreteType)LendingConventionTests.Type("linear struct");
        var count = new Field("Count", h.Int, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = true }) { DeclaringType = ticket };
        ticket.FieldsList.Add(count);
        var location = HandBuiltRefinements.Local(ticket, "ticket");
        var small = h.Refine(h.Int, ComparisonKind.LessThan, 5L, "Small");
        var box = HandBuiltModel.Class("Box");
        var constructor = new Constructor(box.Name, box, [], DeclarationFragments.Public);
        var add = new Method("Add", h.Built.Type("Void"), [LendingConventionTests.Declared(ticket, "borrowed")], DeclarationFragments.Public)
        {
            DeclaringType = box,
        };
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(20), null, location, null, add) { AddParameterTypes = [ticket] };
        var creation = new NewExpression(HandBuiltModel.Node(), box, [], constructor, [entry], []);
        var before = new MemberAccessExpression(HandBuiltModel.Node(), location, count.Name, count.Type, member: new FieldResult(count, ticket, []));
        var after = new MemberAccessExpression(HandBuiltModel.Node(40), location, count.Name, count.Type, member: new FieldResult(count, ticket, []));
        var branch = HandBuiltRefinements.If(h.Binary(before, BinaryOperatorKind.LessThan, h.Literal(5L)),
            HandBuiltRefinements.Evaluate(creation), HandBuiltRefinements.Need(after, small));

        var findings = h.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(branch));

        var finding = Assert.Single(findings);
        Assert.Equal("MIST0272", finding.Number.Value);
        Assert.Equal(41, finding.Position().Start.Column);
    }

    private IReadOnlyList<ObjectInitializerAssignment> NamedEntries(ClassType box, Expression value, PropertyAccessor accessor, MemberType? declaring = null)
    {
        var field = new Field("Item", h.Int, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = box };
        box.FieldsList.Add(field);
        var property = new Property("ChangesCount", h.Int, DeclarationFragments.Public) { DeclaringType = declaring ?? box, Setter = accessor };
        box.PropertiesList.Add(property);

        return
        [
            new ObjectInitializerAssignment(HandBuiltModel.Node(21), field.Name, value, h.Int, member: new FieldResult(field, box, [])),
            new ObjectInitializerAssignment(HandBuiltModel.Node(30), property.Name, h.Literal(1L), h.Int, member: new PropertyResult(property, box, [])),
        ];
    }

    private ObjectInitializerAssignment AddEntry(ClassType box, Expression value, Block? body, MemberModifiers modifiers, ParameterModifier passing = default)
    {
        var add = new Method("Add", h.Built.Type("Void"), [new Parameter("item", h.Int, passing)], modifiers)
        {
            DeclaringType = box,
            Body = body,
        };
        box.MethodsList.Add(add);

        return new ObjectInitializerAssignment(HandBuiltModel.Node(21), null, value, null, add) { AddParameterTypes = [h.Int] };
    }
}