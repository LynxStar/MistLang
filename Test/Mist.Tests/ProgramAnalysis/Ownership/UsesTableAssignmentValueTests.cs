using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;
using static Mist.Tests.Helpers.PatternFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "1")]
public sealed class UsesTableAssignmentValueTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("plain", "initializer")]
    [InlineData("plain", "argument")]
    [InlineData("plain", "scrutinee")]
    [InlineData("plain", "return")]
    [InlineData("compound", "initializer")]
    [InlineData("compound", "argument")]
    [InlineData("compound", "scrutinee")]
    [InlineData("compound", "return")]
    [InlineData("deconstructing", "initializer")]
    [InlineData("deconstructing", "argument")]
    [InlineData("deconstructing", "scrutinee")]
    [InlineData("deconstructing", "return")]
    public void AUsedOwnedResultIsRefusedAtItsAssignment(string kind, string use)
    {
        var assignment = Assignment(kind, f.Engine);
        var one = HandBuiltModel.Literal(f.Int32, 1L);
        object taker = use switch
        {
            "initializer" => Declare(Local("result", assignment.Type), assignment),
            "argument" => Call(Static("Read", f.Int32, Parameter("value", assignment.Type, OwnershipKind.Frozen)), assignment),
            "scrutinee" => Switch(assignment, f.Int32, Arm(Any(assignment.Type), one)),
            "return" => new ReturnStatement(assignment, assignment.Type),
            _ => throw new ArgumentOutOfRangeException(nameof(use)),
        };

        var refusal = Assert.Single(Refusals(assignment, View(assignment, taker)));

        Assert.Equal(RowReason.AssignmentValueUsed, refusal.Reason);
        Assert.Same(assignment, refusal.At);
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("compound")]
    [InlineData("deconstructing")]
    public void ADiscardedOwnedResultDoesNotRefuseTheStore(string kind)
    {
        var assignment = Assignment(kind, f.Engine);

        Assert.Empty(Refusals(assignment, View(assignment, Run(assignment))));
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("compound")]
    [InlineData("deconstructing")]
    public void AUsedOrdinaryResultIsAdmitted(string kind)
    {
        var assignment = Assignment(kind, f.Int32);
        var taker = Declare(Local("result", assignment.Type), assignment);

        Assert.Empty(Refusals(assignment, View(assignment, taker)));
    }

    [Theory]
    [InlineData(SubstructuralDiscipline.Linear)]
    [InlineData(SubstructuralDiscipline.Affine)]
    [InlineData(SubstructuralDiscipline.Relevant)]
    public void AUsedResultContainingADisciplinedElementIsRefused(SubstructuralDiscipline discipline)
    {
        var element = Class("Token", new MemberModifiers { Discipline = discipline });
        var assignment = Assignment("deconstructing", new UnionType([element, f.Void]));

        var refusal = Assert.Single(Refusals(assignment, View(assignment, new ReturnStatement(assignment, assignment.Type))));

        Assert.Equal(RowReason.AssignmentValueUsed, refusal.Reason);
        Assert.Same(assignment, refusal.At);
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("deconstructing")]
    public void AUsedResultContainingAnArrayOfRelevantElementsIsRefused(string kind)
    {
        var shapes = new OwnedTypeArgumentShapes();
        var assignment = Assignment(kind, shapes.ArrayOf(shapes.Of("relevant-class")));

        var refusal = Assert.Single(Refusals(assignment, View(assignment, new ReturnStatement(assignment, assignment.Type))));

        Assert.Equal(RowReason.AssignmentValueUsed, refusal.Reason);
        Assert.Same(assignment, refusal.At);
    }

    [Fact]
    public void AUsedResultContainingAnArrayOfOrdinaryElementsIsAdmitted()
    {
        var shapes = new OwnedTypeArgumentShapes();
        var assignment = Assignment("deconstructing", shapes.ArrayOf(shapes.Int32));

        Assert.Empty(Refusals(assignment, View(assignment, new ReturnStatement(assignment, assignment.Type))));
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("compound")]
    [InlineData("deconstructing")]
    public void AUsedResultContainingARelevantArrayInAGenericFieldIsRefused(string kind)
    {
        var shapes = new OwnedTypeArgumentShapes();
        var (packet, data) = GenericStruct("Packet<>");
        _ = Hold(packet, "Data", data);
        var assignment = Assignment(kind, new ConstructedType(packet, [shapes.ArrayOf(shapes.Of("relevant-class"))]));

        var refusal = Assert.Single(Refusals(assignment, View(assignment, new ReturnStatement(assignment, assignment.Type))));

        Assert.Equal(RowReason.AssignmentValueUsed, refusal.Reason);
        Assert.Same(assignment, refusal.At);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARecursiveGenericFieldIsFollowedUntilItsStoredValuesAreKnown(bool grows)
    {
        var shapes = new OwnedTypeArgumentShapes();
        var (packet, data) = GenericStruct("Packet<>");
        var nested = new ConstructedType(packet, [grows ? shapes.ArrayOf(data) : data]);
        _ = Hold(packet, "Next", shapes.ArrayOf(nested));
        _ = Hold(packet, "Data", data);
        var assignment = Assignment("plain", new ConstructedType(packet, [shapes.ArrayOf(shapes.Int32)]));

        Assert.Empty(Refusals(assignment, View(assignment, new ReturnStatement(assignment, assignment.Type))));
    }

    [Fact]
    public void ANestedClosingOfTheSameGenericTypeCanStoreARelevantValue()
    {
        var shapes = new OwnedTypeArgumentShapes();
        var (packet, data) = GenericStruct("Packet<>");
        _ = Hold(packet, "Data", data);
        var inner = new ConstructedType(packet, [shapes.ArrayOf(shapes.Of("relevant-class"))]);
        var assignment = Assignment("plain", new ConstructedType(packet, [inner]));

        var refusal = Assert.Single(Refusals(assignment, View(assignment, new ReturnStatement(assignment, assignment.Type))));

        Assert.Equal(RowReason.AssignmentValueUsed, refusal.Reason);
        Assert.Same(assignment, refusal.At);
    }

    [Theory]
    [InlineData("anonymous", true)]
    [InlineData("anonymous", false)]
    [InlineData("standard-list", true)]
    [InlineData("standard-list", false)]
    [InlineData("clr-list", true)]
    [InlineData("clr-list", false)]
    public void AUsedResultIsJudgedByItsAnonymousFieldsOrListElements(string shape, bool restricted)
    {
        var shapes = new OwnedTypeArgumentShapes();
        var element = restricted ? shapes.Of("relevant-class") : shapes.Int32;
        var type = shape switch
        {
            "anonymous" => new AnonymousType(["Data"], [shapes.ArrayOf(element)]),
            "standard-list" => new ConstructedType(new ClassType("List<>", "Standard", new Scope(null), null, null), [element]),
            "clr-list" => shapes.ListOf(element),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
        var assignment = Assignment("plain", type);

        var refusals = Refusals(assignment, View(assignment, new ReturnStatement(assignment, assignment.Type)));

        if(restricted)
        {
            var refusal = Assert.Single(refusals);
            Assert.Equal(RowReason.AssignmentValueUsed, refusal.Reason);
            Assert.Same(assignment, refusal.At);
        }
        else
        {
            Assert.Empty(refusals);
        }
    }

    [Theory]
    [InlineData("dictionary-value", "plain", true)]
    [InlineData("dictionary-key", "plain", true)]
    [InlineData("stack", "plain", true)]
    [InlineData("nested", "compound", true)]
    [InlineData("nested", "deconstructing", true)]
    [InlineData("dictionary-value", "plain", false)]
    [InlineData("stack", "plain", false)]
    public void AUsedResultIsJudgedByTheTypesAnImportedCollectionCanStore(string shape, string kind, bool restricted)
    {
        var shapes = new OwnedTypeArgumentShapes();
        var element = restricted ? shapes.Of("relevant-class") : shapes.Int32;
        var type = shape switch
        {
            "dictionary-value" => ClrCollection("Dictionary<,>", shapes.Int32, element),
            "dictionary-key" => ClrCollection("Dictionary<,>", element, shapes.Int32),
            "stack" => ClrCollection("Stack<>", element),
            "nested" => ClrCollection("Dictionary<,>", shapes.Int32, ClrCollection("Stack<>", element)),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
        var assignment = Assignment(kind, type);

        var refusals = Refusals(assignment, View(assignment, new ReturnStatement(assignment, assignment.Type)));

        if(restricted)
        {
            var refusal = Assert.Single(refusals);
            Assert.Equal(RowReason.AssignmentValueUsed, refusal.Reason);
            Assert.Same(assignment, refusal.At);
        }
        else
        {
            Assert.Empty(refusals);
        }
    }

    [Fact]
    public void ASpanWithRelevantElementsRestrictsTheResult()
    {
        var shapes = new OwnedTypeArgumentShapes();
        var span = new StructType("Span<,>", "Standard", new Scope(null), null, null) { ClrMetadataName = "System.Span`1" };
        var type = new ConstructedType(span, [shapes.Of("relevant-class"), new LiftedType(shapes.Int32, 3L)]);
        var assignment = Assignment("plain", type);

        var refusal = Assert.Single(Refusals(assignment, View(assignment, new ReturnStatement(assignment, assignment.Type))));

        Assert.Equal(RowReason.AssignmentValueUsed, refusal.Reason);
        Assert.Same(assignment, refusal.At);
    }

    [Fact]
    public void AnUnusedGenericParameterOfAMistTypeDoesNotRestrictTheResult()
    {
        var shapes = new OwnedTypeArgumentShapes();
        var (marker, _) = GenericStruct("Marker<>");
        var assignment = Assignment("plain", new ConstructedType(marker, [shapes.Of("relevant-class")]));

        Assert.Empty(Refusals(assignment, View(assignment, new ReturnStatement(assignment, assignment.Type))));
    }

    [Fact]
    public void AForIteratorDiscardsTheResult()
    {
        var assignment = Assignment("plain", f.Engine);
        var iterator = new ForStatement(null, null, assignment, HandBuiltModel.Block());

        Assert.Empty(Refusals(assignment, View(assignment, iterator)));
    }

    [Fact]
    public void AnExpressionBodyUsesTheResultOnlyWhenItReturnsTheValue()
    {
        var assignment = Assignment("plain", f.Engine);
        var body = View(assignment, null) with { Body = assignment };

        Assert.Empty(Refusals(assignment, body));
        Assert.Equal(RowReason.AssignmentValueUsed, Assert.Single(Refusals(assignment, body with { Returns = new BodyResult(assignment.Type, IsRef: false) })).Reason);
    }

    private Expression Assignment(string kind, IMistType type)
    {
        var target = Ref(Local("a", type));
        var value = Ref(Local("b", type));
        var number = Ref(Local("n", f.Int32));
        var one = HandBuiltModel.Literal(f.Int32, 1L);

        return kind switch
        {
            "plain" => Assign(target, value),
            "compound" => StoreFragments.Compound(target, value, ReferenceEquals(type, f.Int32) ? null : Plus(type)),
            "deconstructing" => Assign(Literal(Tuple(type, f.Int32), target, number), Literal(Tuple(type, f.Int32), value, one)),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    private static Operator Plus(IMistType type)
    {
        return new Operator(OperatorKind.Plus, type, [Parameter("left", type, OwnershipKind.Owned), Parameter("right", type, OwnershipKind.Owned)],
            new MemberModifiers { IsStatic = true });
    }

    private static (StructType Struct, TypeParameter Parameter) GenericStruct(string name)
    {
        var type = new StructType(name, "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
        return (type, DeclarationFragments.Parameter(type, type.Scope, "T"));
    }

    private static ConstructedType ClrCollection(string name, params IMistType[] arguments)
    {
        const string collectionNamespace = "System.Collections.Generic";
        var definition = new ClassType(name, collectionNamespace, new Scope(null), null, null)
        {
            ClrMetadataName = $"{collectionNamespace}.{name[..name.IndexOf('<')]}`{arguments.Length}",
        };
        return new ConstructedType(definition, arguments);
    }

    private BodyView View(Expression assignment, object? taker)
    {
        return new BodyView(_ => Holder.Owner, Holder.ReadonlyRef, node => ReferenceEquals(node, assignment) ? taker : null, Signatures.Empty, f.Clones());
    }

    private static RowRefusal[] Refusals(Expression assignment, BodyView view)
    {
        return UsesTable.Of(new FlowStep(FlowStepKind.Evaluate, assignment), view).SelectMany(call => call.Refused).ToArray();
    }
}