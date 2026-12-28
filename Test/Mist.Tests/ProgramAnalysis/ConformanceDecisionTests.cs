using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationFragments;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ConformanceDecisionTests
{
    private readonly DeclarationFragments fragment = new();
    private IMistType Text => fragment.Built.Type("String");
    private IMistType Int => fragment.Built.Type("Int32");

    [Fact]
    public void MultipleContractsAllowBothDefaultAndExplicitGreetings()
    {
        var described = Describable();
        var greeting = fragment.Abstract("IGreeting");
        var name = Method(greeting, "Name", Text);
        _ = Implement(greeting, "Greet", Text, Returning(new InvocationExpression(Node(), new ThisExpression(Node(), greeting), [], Text, name, [])));
        var labeled = fragment.Abstract("ILabeled");
        _ = ReadWrite(labeled, "Label", Text);
        var fine = fragment.Class("Fine");
        fine.BaseAbstractTypes.AddRange([described, greeting, labeled]);
        _ = Method(fine, "Describe", Text);
        _ = Method(fine, "Name", Text);
        _ = ReadWrite(fine, "Label", Text);
        var own = fragment.Class("OwnGreet");
        own.BaseAbstractTypes.Add(greeting);
        _ = Method(own, "Name", Text);
        _ = Method(own, "Greet", Text);

        Assert.Empty(fragment.Run(new ConformanceAnalyzer()));
    }

    [Fact]
    public void ClosedBoxAnswersBothInputAndResultSlots()
    {
        var box = fragment.Abstract("IBox<>");
        var t = Parameter(box, box.Scope, "T");
        _ = Method(box, "Get", t);
        _ = Method(box, "Put", fragment.Built.Type("Void"), t);
        var concrete = fragment.Class("IntBox");
        concrete.BaseAbstractTypes.Add(new ConstructedType(box, [Int]));
        _ = Method(concrete, "Get", Int);
        _ = Method(concrete, "Put", fragment.Built.Type("Void"), Int);

        Assert.Empty(fragment.Run(new ConformanceAnalyzer()));
    }

    [Fact]
    public void InheritedAnswerFillsTheParentContract()
    {
        var described = Describable();
        var full = fragment.Abstract("IFull");
        full.BaseAbstractTypes.Add(described);
        _ = Method(full, "Detail", Text);
        var parent = fragment.Class("Base");
        parent.BaseAbstractTypes.Add(described);
        _ = Method(parent, "Describe", Text);
        var child = fragment.Class("Inherits");
        child.BaseType = parent;
        child.BaseAbstractTypes.Add(full);
        _ = Method(child, "Detail", Text);

        Assert.Empty(fragment.Run(new ConformanceAnalyzer()));
    }

    [Fact]
    public void OneAnswerFillsBothSidesOfADiamond()
    {
        var described = Describable();
        var both = fragment.Class("Both");
        foreach(var name in new[] { "ILeft", "IRight" })
        {
            var side = fragment.Abstract(name);
            side.BaseAbstractTypes.Add(described);
            both.BaseAbstractTypes.Add(side);
        }

        _ = Method(both, "Describe", Text);
        Assert.Empty(fragment.Run(new ConformanceAnalyzer()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MappingMayStandAloneOrCompleteAnImplicitAnswer(bool inheritedSlot)
    {
        var described = Describable();
        var contract = described;
        var slot = Assert.Single(described.MethodsList);
        var concrete = fragment.Class(inheritedSlot ? "HasIt" : "Plain");
        if(inheritedSlot)
        {
            contract = fragment.Abstract("IFull");
            contract.BaseAbstractTypes.Add(described);
            slot = Method(contract, "Detail", Text);
            _ = Method(concrete, "Describe", Text);
        }

        var answer = Method(concrete, "Text", Text);
        concrete.ConformancesList.Add(new ConformanceDeclaration(concrete, contract, "Refusal",
            [new MethodMapping(answer, slot, contract)], [], Node(40)));

        Assert.Empty(fragment.Run(new ConformanceAnalyzer()));
    }

    [Fact]
    public void NestedTypeFillsTheConstrainedKindAndMakeResult()
    {
        var described = Describable();
        var contract = fragment.Abstract("IHasKind");
        var slot = new TypeSlot("Kind", 0, contract.Scope, contract);
        slot.ConstraintsList.Add(new TypeConstraint(described));
        contract.TypeSlotsList.Add(slot);
        _ = Method(contract, "Make", slot);
        var concrete = fragment.Class("Kinded");
        concrete.BaseAbstractTypes.Add(contract);
        var kind = fragment.Class("Kind", concrete);
        kind.BaseAbstractTypes.Add(described);
        _ = Method(kind, "Describe", Text);
        _ = Method(concrete, "Make", kind);

        Assert.Empty(fragment.Run(new ConformanceAnalyzer()));
    }

    [Fact]
    public void ReadonlyMethodAndGetterMayReadFieldsWrittenByAnotherMethod()
    {
        var (contract, page) = Page(readonlyContract: true);
        contract.MethodsList.Add(new Method("Read", Text, [], contract.Modifiers) { DeclaringType = contract });
        var text = Storage(page, "Text", Text);
        var held = Storage(page, "Held", Int);
        _ = Implement(page, "Read", Text, Returning(Read(text)), isReadonly: true);
        AnswerGetter(contract, page, "Count", Returning(Read(held)));
        _ = Implement(page, "Clear", fragment.Built.Type("Void"), Block(
            new ExpressionStatement(new AssignmentExpression(Node(), Read(text), Literal(Text, ""), Text)),
            new ExpressionStatement(new AssignmentExpression(Node(), Read(held), Literal(Int, 0), Int))));

        Assert.Empty(fragment.Run(new ConformanceAnalyzer()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IndirectOrInheritedReadMeetsReadonlyPromise(bool inherited)
    {
        var (contract, page) = Page(readonlyContract: true);
        contract.MethodsList.Add(new Method("Peek", Int, [], contract.Modifiers) { DeclaringType = contract });
        var owner = inherited ? fragment.Class("Shelf") : page;
        if(inherited)
        {
            page.BaseType = owner;
        }

        var n = Storage(owner, "n", Int);
        _ = Implement(owner, "Bump", fragment.Built.Type("Void"), Block(Increment(n)));
        var reader = Implement(owner, inherited ? "Peek" : "Look", Int, Returning(Read(n)));
        if(!inherited)
        {
            var call = new InvocationExpression(Node(), new ThisExpression(Node(), page), [], Int, reader, []);
            _ = Implement(page, "Peek", Int, Returning(call));
        }

        Assert.Empty(fragment.Run(new ConformanceAnalyzer()));
    }

    [Fact]
    public void WritableContractAllowsBothMethodAndGetterToModifyStorage()
    {
        var (contract, page) = Page(readonlyContract: false);
        _ = Method(contract, "Poke", Int);
        var n = Storage(page, "n", Int);
        _ = Implement(page, "Poke", Int, Block(Increment(n), new ReturnStatement(Read(n), Int)));
        AnswerGetter(contract, page, "Size", Block(Increment(n), new ReturnStatement(Read(n), Int)));

        Assert.Empty(fragment.Run(new ConformanceAnalyzer()));
    }

    [Theory]
    [InlineData("method")]
    [InlineData("property")]
    public void MappingOneConstruction_LeavesTheOtherConstructionUnanswered(string kind)
    {
        var generic = fragment.Abstract("IGeneric<>");
        var t = Parameter(generic, generic.Scope, "T");
        var numbers = new ConstructedType(generic, [Int]);
        var both = fragment.Abstract("IBoth");
        both.BaseAbstractTypes.AddRange([numbers, new ConstructedType(generic, [Text])]);
        var partial = fragment.Class("Partial");
        MemberMapping mapping = kind == "method"
            ? new MethodMapping(Method(partial, "Number", Int), Method(generic, "Read", t), numbers)
            : new PropertyMapping(ReadWrite(partial, "Number", Int), ReadWrite(generic, "Value", t), numbers);
        partial.ConformancesList.Add(new ConformanceDeclaration(partial, both, "Refusal", [mapping], [], Node(40)));

        var finding = Assert.Single(fragment.Run(new ConformanceAnalyzer()));
        Assert.Equal("MIST0189", finding.Number.Value);
        Assert.Contains("string", finding.Message, StringComparison.Ordinal);
        Assert.Equal(41, finding.Position().Start.Column);
    }

    private (AbstractType Contract, ClassType Page) Page(bool readonlyContract)
    {
        var contract = fragment.Abstract(readonlyContract ? "IRead" : "IWrite");
        contract.Modifiers = Public with { IsReadonly = readonlyContract };
        var page = fragment.Class("Page");
        page.BaseAbstractTypes.Add(contract);
        return (contract, page);
    }

    private void AnswerGetter(AbstractType contract, ClassType page, string name, Block body)
    {
        contract.PropertiesList.Add(new Property(name, Int, contract.Modifiers) { DeclaringType = contract, Getter = new PropertyAccessor() });
        page.PropertiesList.Add(new Property(name, Int, Public) { DeclaringType = page, Getter = new PropertyAccessor { Body = body } });
    }

    private static Field Storage(ClassType owner, string name, IMistType type)
    {
        var field = new Field(name, type, OwnershipKind.Unrestricted, Public) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        return field;
    }

    private static FieldReferenceExpression Read(Field field)
    {
        return new FieldReferenceExpression(Node(), field);
    }

    private ExpressionStatement Increment(Field field)
    {
        var sum = new BinaryExpression(Node(), Read(field), BinaryOperatorKind.Add, Literal(Int, 1), Int);
        return new ExpressionStatement(new AssignmentExpression(Node(), Read(field), sum, Int));
    }

    private static Method Implement(MemberType owner, string name, IMistType result, Block body, bool isReadonly = false)
    {
        var method = new Method(name, result, [], Public with { IsReadonly = isReadonly }) { DeclaringType = owner, DeclarationNode = Node(20), Body = body };
        owner.MethodsList.Add(method);
        return method;
    }

    private AbstractType Describable()
    {
        var contract = fragment.Abstract("IDescribable");
        _ = Method(contract, "Describe", Text);
        return contract;
    }

    private static Property ReadWrite(MemberType owner, string name, IMistType type)
    {
        var property = new Property(name, type, Public) { DeclaringType = owner, Getter = new PropertyAccessor(), Setter = new PropertyAccessor() };
        owner.PropertiesList.Add(property);
        return property;
    }
}