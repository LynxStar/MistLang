using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class TypeSlotThroughTypeParameterTests
{
    private const int ReferenceOffset = 44;

    private readonly BindingFragments f = new();
    private readonly MemberScope member;
    private readonly TypeParameter parameter;
    private readonly AbstractType producer = Abstract("IProducer");
    private readonly AbstractType other = Abstract("IOther");
    private readonly TypeSlot output;
    private readonly TypeSlot pair;
    private readonly TypeSlot extra;

    public TypeSlotThroughTypeParameterTests()
    {
        member = new MemberScope(f.Types);
        parameter = new TypeParameter("T", 0, member, null);
        member.DeclareType("T", parameter);

        output = new TypeSlot("Output", 0, producer.Scope, producer);
        pair = new TypeSlot("Pair<>", 1, producer.Scope, producer);
        pair.TypeParametersList.Add(new TypeParameter("V", 0, pair.Scope, pair));
        producer.TypeSlotsList.AddRange([output, pair]);

        extra = new TypeSlot("Extra", 0, other.Scope, other);
        other.TypeSlotsList.Add(extra);
    }

    [Fact]
    public void ASlotNamedThroughATypeParameterKeepsTheReceiverAndDeclaration()
    {
        parameter.ConstraintsList.Add(new TypeConstraint(producer));

        var resolution = Resolve(Reference("T", "Output"));

        Assert.Empty(f.Diagnostics.Admitted);
        Assert.False(resolution.IsFailed);
        _ = AssertProjection(resolution, output, producer);
    }

    [Fact]
    public void ASlotIsReachedThroughAConstraintThatConstructsItsAbstract()
    {
        var bag = Abstract("IBag<>");
        bag.TypeParametersList.Add(new TypeParameter("E", 0, bag.Scope, bag));
        var item = new TypeSlot("Item", 0, bag.Scope, bag);
        bag.TypeSlotsList.Add(item);
        parameter.ConstraintsList.Add(
            new TypeConstraint(f.Built.Interner.GetOrCreateConstructedType(bag, [f.Built.Type("Int32")])));

        var resolution = Resolve(Reference("T", "Item"));

        Assert.Empty(f.Diagnostics.Admitted);
        Assert.False(resolution.IsFailed);
        var projection = Assert.IsType<AssociatedType>(resolution.Type);
        Assert.Same(parameter, projection.Receiver);
        Assert.Same(item, projection.Slot);
        Assert.Same(Assert.IsType<TypeConstraint>(Assert.Single(parameter.ConstraintsList)).ConstraintType, projection.Closing);
    }

    [Theory]
    [InlineData("Output")]
    [InlineData("Extra")]
    public void ASlotIsFoundOnWhicheverConstrainingAbstractDeclaresIt(string slotName)
    {
        parameter.ConstraintsList.AddRange(
        [
            new KeywordConstraint(TypeParameterConstraintKind.Class),
            new TypeConstraint(HandBuiltModel.Class("Plain")),
            new TypeConstraint(other),
            new TypeConstraint(producer),
        ]);

        var resolution = Resolve(Reference("T", slotName));

        Assert.Empty(f.Diagnostics.Admitted);
        Assert.False(resolution.IsFailed);
        _ = AssertProjection(resolution, slotName == "Output" ? output : extra, slotName == "Output" ? producer : other);
    }

    [Theory]
    [InlineData("none", "T.Output", "MIST0298")]
    [InlineData("class", "T.Output", "MIST0676")]
    [InlineData("abstract", "T.Absent", "MIST0676")]
    [InlineData("abstract", "T.Output.Inner", "MIST0298")]
    public void ADottedNameThatIsNoSlotOfAConstrainingAbstractIsRefusedAtTheReference(
        string constraints, string written, string number)
    {
        if(constraints == "class")
        {
            parameter.ConstraintsList.AddRange(
            [
                new KeywordConstraint(TypeParameterConstraintKind.Class),
                new TypeConstraint(HandBuiltModel.Class("Plain")),
            ]);
        }
        else if(constraints == "abstract")
        {
            parameter.ConstraintsList.Add(new TypeConstraint(producer));
        }

        var parts = written.Split('.');
        var resolution = Resolve(Reference(parts));

        AssertRefusedOnce(resolution);
        var finding = Assert.Single(f.Diagnostics.Admitted);
        Assert.Equal(number, finding.Number.Value);
        Assert.Equal(number == "MIST0676" ? [new NameValue(parts[0]), new NameValue(parts[1])] : new SlotValue[] { new NameValue(written) },
            finding.Arguments);
    }

    [Fact]
    public void ANamespaceQualifiedNameBesideAConstrainedTypeParameterStillNamesItsType()
    {
        parameter.ConstraintsList.Add(new TypeConstraint(producer));
        var widget = new ClassType("Widget", "T", new Scope(null), null, null);
        f.Register(widget);

        var resolution = Resolve(Reference("T", "Widget"));

        Assert.Empty(f.Diagnostics.Admitted);
        Assert.False(resolution.IsFailed);
        Assert.Same(widget, resolution.Type);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConstraintArgumentResolvesItsReceiversBoundsInEitherClauseOrder(bool receiverFirst)
    {
        var holder = Abstract("IHolder<>");
        holder.TypeParametersList.Add(new TypeParameter("V", 0, holder.Scope, holder));
        f.Register(holder);
        f.Register(producer);
        var second = new TypeParameter("U", 1, member, null);
        member.DeclareType("U", second);
        var bound = Reference("IHolder");
        bound.TypeArgs = new TypeArgumentListNode
        {
            TypeArgument = new TypeReferenceTypeArgumentTypeArgumentNode { Type = new TypeReferenceNode { First = Reference("T", "Output") } },
        };
        var dependent = Clause("U", new TypeReferenceNode { First = bound });
        var declaring = Clause("T", BindingFragments.TypeName("IProducer"));

        new ConstraintResolver(f.Builder, f.Builder.Resolver)
            .Resolve(receiverFirst ? [declaring, dependent] : [dependent, declaring], [parameter, second], member);

        Assert.Empty(f.Diagnostics.Admitted);
        var closing = Assert.IsType<ConstructedType>(Assert.IsType<TypeConstraint>(Assert.Single(second.ConstraintsList)).ConstraintType);
        var projection = Assert.IsType<AssociatedType>(Assert.Single(closing.TypeArguments));
        Assert.Same(holder, closing.Definition);
        Assert.Same(parameter, projection.Receiver);
        Assert.Same(output, projection.Slot);
    }

    [Fact]
    public void ReentrantLookupKeepsValidationWithinEachWrittenClause()
    {
        var holder = Abstract("IHolder<>");
        holder.TypeParametersList.Add(new TypeParameter("V", 0, holder.Scope, holder));
        f.Register(holder);
        f.Register(producer);
        var bound = Reference("IHolder");
        bound.TypeArgs = new TypeArgumentListNode
        {
            TypeArgument = new TypeReferenceTypeArgumentTypeArgumentNode { Type = new TypeReferenceNode { First = Reference("T", "Output") } },
        };
        var first = Clause("T", new TypeReferenceNode { First = bound }, 12);
        first.Constraints.Constraints = [new ClassConstraintConstraintNode(), new ClassConstraintConstraintNode()];
        var repeated = Clause("T", BindingFragments.TypeName("IProducer"), 40);
        repeated.Constraints.Constraints = [new ClassConstraintConstraintNode()];

        new ConstraintResolver(f.Builder, f.Builder.Resolver).Resolve([first, repeated], [parameter], member);

        Assert.Collection(f.Diagnostics.Admitted,
            finding =>
            {
                Assert.Equal("MIST0340", finding.Number.Value);
                Assert.Equal(DiagnosticHelper.ResolveLocation(first).Location, finding.Location);
            },
            finding =>
            {
                Assert.Equal("MIST0673", finding.Number.Value);
                Assert.Equal(DiagnosticHelper.ResolveLocation(repeated).Location, finding.Location);
            });
        Assert.True(parameter.HasInvalidConstraints);
        Assert.Collection(parameter.ConstraintsList,
            constraint =>
            {
                var closing = Assert.IsType<ConstructedType>(Assert.IsType<TypeConstraint>(constraint).ConstraintType);
                var projection = Assert.IsType<AssociatedType>(Assert.Single(closing.TypeArguments));
                Assert.Same(output, projection.Slot);
                Assert.Same(parameter, projection.Receiver);
            },
            constraint => Assert.Equal(TypeParameterConstraintKind.Class, constraint.Kind),
            constraint => Assert.Same(producer, Assert.IsType<TypeConstraint>(constraint).ConstraintType),
            constraint => Assert.Equal(TypeParameterConstraintKind.Class, constraint.Kind));
    }

    [Fact]
    public void ASlotIsNotATypeParameterToNameItsBoundsSlotThrough()
    {
        output.ConstraintsList.Add(new TypeConstraint(other));
        member.DeclareType("Output", output);

        var resolution = Resolve(Reference("Output", "Extra"));

        AssertRefusedOnce(resolution);
        var finding = Assert.Single(f.Diagnostics.Admitted);
        Assert.Equal("MIST0298", finding.Number.Value);
        Assert.Equal(new SlotValue[] { new NameValue("Output.Extra") }, finding.Arguments);
    }

    [Theory]
    [InlineData("Output", 1)]
    [InlineData("Pair", 0)]
    public void ASlotNamedWithTypeArgumentsItDoesNotDeclareIsRefusedAndNeverThatSlot(string slotName, int typeArguments)
    {
        parameter.ConstraintsList.Add(new TypeConstraint(producer));
        var reference = Reference("T", slotName);
        reference.TypeArgs = typeArguments == 0 ? null : BindingFragments.TypeArguments("Int32");

        var resolution = Resolve(reference);

        AssertRefusedOnce(resolution);
    }

    [Fact]
    public void AnInheritedParameterizedSlotRetainsItsDeclarationAndArguments()
    {
        var named = Abstract("INamedProducer");
        named.BaseAbstractTypes.Add(producer);
        parameter.ConstraintsList.Add(new TypeConstraint(named));
        var reference = Reference("T", "Pair");
        reference.TypeArgs = BindingFragments.TypeArguments("Int32");

        var resolution = Resolve(reference);

        var projection = AssertProjection(resolution, pair, producer);
        Assert.Same(f.Built.Type("Int32"), Assert.Single(projection.Arguments));
    }

    [Fact]
    public void AMethodResolvesItsConstraintBeforeItsParameterAndReturnTypes()
    {
        f.Register(producer);
        var host = new AbstractType("IHelpers", "Probe", f.Types, null, null);
        var type = new TypeReferenceNode { First = Reference("T", "Output") };
        var method = BindingFragments.At<MethodDeclarationNode>();
        method.Name = BindingFragments.Token("Echo");
        method.TypeParams = new TypeParameterListNode
        {
            TypeParameter = new RegularTypeParameterTypeParameterNode { Name = BindingFragments.Token("T") },
        };
        method.Parameters = new ParameterListNode
        {
            Parameter = new ParameterNode { Name = BindingFragments.Token("value"), Type = type },
        };
        method.ReturnType = type;
        method.Constraints =
        [
            new GenericConstraintClauseWhereClauseNode
            {
                Name = BindingFragments.Token("T"),
                Constraints = new ConstraintListNode
                {
                    Constraint = new TypeConstraintConstraintNode { Type = BindingFragments.TypeName("IProducer") },
                },
            },
        ];

        var resolver = f.Builder.Resolver;
        var builder = new MethodBuilder(f.Builder, resolver,
            new DelegateResolver(f.Builder, new ParameterBuilder(resolver, f.Builder.Attributes, f.Diagnostics), resolver),
            new ConstraintResolver(f.Builder, resolver));

        builder.Resolve(method, host);

        Assert.Empty(f.Diagnostics.Admitted);
        var declared = Assert.Single(host.MethodsList);
        var projection = Assert.IsType<AssociatedType>(declared.ReturnType);
        Assert.Same(Assert.Single(declared.TypeParametersList), projection.Receiver);
        Assert.Same(output, projection.Slot);
        Assert.Same(projection, Assert.Single(declared.ParametersList).Type);
    }

    [Fact]
    public void CallsThroughTwoReceiversReturnTheSlotOfTheReceiverUsed()
    {
        parameter.ConstraintsList.Add(new TypeConstraint(producer));
        var second = new TypeParameter("U", 1, member, null);
        second.ConstraintsList.Add(new TypeConstraint(producer));
        _ = f.Local("first", parameter);
        _ = f.Local("second", second);
        _ = BindingFragments.Member(producer, "Create", output);

        var firstCall = Call("first");
        var secondCall = Call("second");

        Assert.Empty(f.Diagnostics.Admitted);
        Assert.Same(parameter, Assert.IsType<AssociatedType>(firstCall.Type).Receiver);
        Assert.Same(second, Assert.IsType<AssociatedType>(secondCall.Type).Receiver);
        Assert.Same(output, Assert.IsType<AssociatedType>(secondCall.Type).Slot);
    }

    private InvocationExpression Call(string receiver)
    {
        return Assert.IsType<InvocationExpression>(f.Bind(BindingFragments.Identifier(receiver),
            new MethodCallSuffixPostfixSuffixNode { Name = BindingFragments.Token("Create") }));
    }

    private AssociatedType AssertProjection(TypeResolution resolution, TypeSlot slot, AbstractType closing)
    {
        Assert.Empty(f.Diagnostics.Admitted);
        Assert.False(resolution.IsFailed);
        var projection = Assert.IsType<AssociatedType>(resolution.Type);
        Assert.Same(parameter, projection.Receiver);
        Assert.Same(slot, projection.Slot);
        Assert.Same(closing, projection.Closing);
        return projection;
    }

    private void AssertRefusedOnce(TypeResolution resolution)
    {
        var finding = Assert.Single(f.Diagnostics.Admitted);
        Assert.Equal(DiagnosticSeverity.Error, finding.Severity);
        Assert.Equal(ReferenceOffset, Assert.IsType<SourceRange>(finding.Location).Offset);
        Assert.True(resolution.IsFailed);
        Assert.Same(ErrorType.Instance, resolution.Type);
    }

    private TypeResolution Resolve(NamedSingleTypeRefSingleTypeRefNode reference)
    {
        return f.Builder.Resolver.ResolveWithFailure(reference, new BodyScope(member));
    }

    private static NamedSingleTypeRefSingleTypeRefNode Reference(params string[] parts)
    {
        var reference = BindingFragments.At<NamedSingleTypeRefSingleTypeRefNode>(ReferenceOffset);
        reference.Name = new QualifiedIdentifierNode
        {
            IDENTIFIER = BindingFragments.Token(parts[0]),
            IDENTIFIERs = [.. parts.Skip(1).Select(BindingFragments.Token)],
        };
        return reference;
    }

    private static GenericConstraintClauseWhereClauseNode Clause(string name, TypeReferenceNode type, int offset = 0)
    {
        var clause = BindingFragments.At<GenericConstraintClauseWhereClauseNode>(offset);
        clause.Name = BindingFragments.Token(name);
        clause.Constraints = new ConstraintListNode { Constraint = new TypeConstraintConstraintNode { Type = type } };
        return clause;
    }

    private static AbstractType Abstract(string name)
    {
        return new AbstractType(name, "Probe", new Scope(null), null, null);
    }
}