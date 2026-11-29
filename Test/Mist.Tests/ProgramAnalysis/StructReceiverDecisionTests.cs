using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// In a member of an owned struct <c>this</c> is the receiver's storage location (ownership-v3 Requirement 7.2): assigning it
/// as a whole outside construction is refused, a <c>linear</c> struct's pattern variable is a copy no change may be made
/// through, a readonly struct's or readonly member's <c>this</c> lends no writable reference, an owned field of an owned struct
/// belongs to the struct's own state, and a value made to be a receiver is held by its caller for the call.
/// </summary>
[Trait("Tier", "1")]
public sealed class StructReceiverDecisionTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("owned struct, method", true)]
    [InlineData("owned struct, constructor", false)]
    [InlineData("copyable owned struct, method", false)]
    [InlineData("owned class, method", false)]
    public void AssigningThisAsAWholeIsAReplacedReceiverOnlyInAMemberOfANonCopyableOwnedStruct(string shape, bool replaces)
    {
        var (type, member) = shape switch
        {
            "owned struct, method" => ((ConcreteType)f.Margin, (object)new Method("Reset", f.Void, [], DeclarationFragments.Public) { DeclaringType = f.Margin }),
            "owned struct, constructor" => (f.Margin, new Constructor("Margin", f.Margin, [], DeclarationFragments.Public) { DeclaringType = f.Margin }),
            "copyable owned struct, method" => (f.Vec2, new Method("Reset", f.Void, [], DeclarationFragments.Public) { DeclaringType = f.Vec2 }),
            _ => (f.Engine, new Method("Reset", f.Void, [], DeclarationFragments.Public) { DeclaringType = f.Engine }),
        };

        Assert.Equal(replaces, ReceiverSites.Replaces(This(type), member));
    }

    [Theory]
    [InlineData("pattern variable", true)]
    [InlineData("field of a pattern variable", true)]
    [InlineData("pattern variable over a fresh value", false)]
    [InlineData("moving pattern variable", false)]
    [InlineData("pattern variable of a plain owned struct", false)]
    [InlineData("local", false)]
    public void AChangeThroughALinearStructPatternVariableReachesACopy(string shape, bool refused)
    {
        var linear = LendingConventionTests.Type(shape == "pattern variable of a plain owned struct" ? "owned struct" : "linear struct");
        var n = Hold((ConcreteType)linear, "N", f.Int32);
        var bound = Local("t", linear, shape == "moving pattern variable" ? OwnershipKind.Owned : OwnershipKind.Unrestricted);
        var holder = Local("u", linear);
        var narrowed = new Dictionary<LocalVariable, Expression>(ReferenceEqualityComparer.Instance);
        if(shape != "local")
        {
            narrowed[bound] = shape == "pattern variable over a fresh value" ? New(linear) : Ref(holder);
        }

        Expression location = shape == "field of a pattern variable" ? Access(Ref(bound), n) : Ref(bound);
        var reason = ReceiverSites.Copied(location, narrowed);

        Assert.Equal(refused, reason is not null);
        Assert.True(reason is null || reason.Contains("'t' holds a copy", StringComparison.Ordinal));
    }

    [Fact]
    public void AReadonlyRefReceiverIsReadonlyStorageAChangingCallCannotWrite()
    {
        var c = new LocalVariable("c", f.Vec2) { IsRef = true, IsReadonly = true };

        var hit = ReceiverSites.Readonly(Ref(c), new Method("Poke", f.Void, [], DeclarationFragments.Public));

        Assert.Equal(("MIST0208", "c"), (hit?.Descriptor.Number.Value, hit?.Name));
    }

    [Theory]
    [InlineData("readonly struct, method", "MIST0208")]
    [InlineData("readonly method", "MIST0208")]
    [InlineData("readonly method, implicit field", "MIST0208")]
    [InlineData("readonly property", "MIST0208")]
    [InlineData("readonly indexer", "MIST0208")]
    [InlineData("readonly struct, property", "MIST0208")]
    [InlineData("readonly struct, constructor", null)]
    [InlineData("method", null)]
    public void ARefToAFieldOfReadonlyThisIsAReadonlyReference(string shape, string? expected)
    {
        var meter = new StructType("Meter", "Probe", new Scope(null), null, null)
        {
            Modifiers = DeclarationFragments.Public with { IsOwned = true, IsReadonly = shape.StartsWith("readonly struct", StringComparison.Ordinal) },
        };
        var engine = Hold(meter, "E", f.Engine);
        var declared = DeclarationFragments.Public with { IsReadonly = shape.StartsWith("readonly method", StringComparison.Ordinal) || shape is "readonly property" or "readonly indexer" };
        object member = shape switch
        {
            _ when shape.EndsWith("constructor", StringComparison.Ordinal) => new Constructor("Meter", meter, [], DeclarationFragments.Public) { DeclaringType = meter },
            _ when shape.EndsWith("property", StringComparison.Ordinal) => new Property("Spin", f.Int32, declared) { DeclaringType = meter },
            "readonly indexer" => new Indexer(f.Int32, [], declared) { DeclaringType = meter },
            _ => new Method("Spin", f.Void, [], declared) { DeclaringType = meter },
        };
        Expression location = shape.EndsWith("implicit field", StringComparison.Ordinal) ? new FieldReferenceExpression(HandBuiltModel.Node(37), engine) : Access(This(meter), engine, 37);

        var hit = ReadonlyStorage.Of(location, member);

        Assert.Equal(expected, hit?.Descriptor.Number.Value);
        Assert.True(hit is null or { Name: "this", At.Node: not null });
    }

    [Theory]
    [InlineData("owned struct", true)]
    [InlineData("ordinary struct", false)]
    public void AnOwnedFieldOfAnOwnedStructHasItsHoldersOrigin(string holder, bool held)
    {
        var cell = holder == "owned struct" ? f.Margin : new StructType("Cell", "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
        var inner = holder == "owned struct" ? f.Margin.FieldsList.Single(field => field.Name == "Edge") : Hold(cell, "Inner", f.Engine);

        Assert.Equal(held ? Origin.Own : Origin.External, Origins.Through(Origin.Own, inner, cell));
    }

    [Theory]
    [InlineData("borrowed member of a fresh value", true)]
    [InlineData("borrowed member of a fresh linear class", true)]
    [InlineData("owned member of a fresh value", false)]
    [InlineData("Drop of a fresh value", false)]
    [InlineData("borrowed member of a local", false)]
    public void AValueMadeToBeAReceiverIsLentForACallThatDoesNotConsumeIt(string shape, bool lent)
    {
        var ticket = shape.EndsWith("linear class", StringComparison.Ordinal) ? f.Ticket : LendingConventionTests.Type("linear struct");
        var tier = shape.StartsWith("owned", StringComparison.Ordinal) ? ThisTier.Owned : ThisTier.Borrowed;
        var member = new Method(shape.StartsWith("Drop", StringComparison.Ordinal) ? "Drop" : "Punch", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringType = (ConcreteType)ticket,
            DeclaredThisTier = tier,
        };
        Expression receiver = shape.EndsWith("local", StringComparison.Ordinal) ? Ref(Local("t", ticket)) : New(ticket);

        Assert.Equal(lent ? receiver : null, LentValues.Receiver(CallOn(receiver, member)));
    }
}