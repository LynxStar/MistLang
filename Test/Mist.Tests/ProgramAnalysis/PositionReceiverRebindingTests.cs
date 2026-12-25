using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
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
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PositionReceiverRebindingTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly StructType token;
    private readonly Field id;

    public PositionReceiverRebindingTests()
    {
        token = HandBuiltModel.OwnedStruct("Token");
        token.Modifiers = DeclarationFragments.Public with { Discipline = SubstructuralDiscipline.Linear };
        id = Hold(token, "Id", f.Int32);
    }

    [Theory]
    [InlineData("an owned class", ThisTier.Owned)]
    [InlineData("an owned class", null)]
    [InlineData("a linear struct", ThisTier.Owned)]
    [InlineData("a linear struct", ThisTier.Borrowed)]
    public void AnOwnedValuesReceiverIsNotReassigned(string receiver, ThisTier? tier)
    {
        var type = receiver == "an owned class" ? (IMistType)f.Ticket : token;

        var refused = Assert.Single(Positions(type, tier, self => Run(Assign(Ref(self), New(type)))));

        Assert.Equal("MIST0207", refused.Number.Value);
        Assert.Contains("Readonly receiver 'self' cannot be reassigned", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("reassigned")]
    [InlineData("bound to ref local 's'")]
    public void AnOwnedValuesReceiverIsReadonlyInAnExtensionPropertyToo(string action)
    {
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = token, Receiver = new LocalVariable("self", token) { IsReceiver = true } };
        Statement statement = action == "reassigned"
            ? Run(Assign(Ref(block.Receiver!), New(token)))
            : Declare(new LocalVariable("s", token) { IsRef = true }, Ref(block.Receiver!));
        var body = HandBuiltModel.Block(statement);
        var property = new Property("Re", f.Int32, DeclarationFragments.Public) { DeclaringBlock = block, Setter = new PropertyAccessor { Body = body } };
        block.PropertiesList.Add(property);

        var refused = Assert.Single(f.Model.Analyze(new PositionAnalyzer(), body, member: property));

        Assert.Equal("MIST0207", refused.Number.Value);
        Assert.Contains($"Readonly receiver 'self' cannot be {action}", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("an ordinary class")]
    [InlineData("a copyable owned struct")]
    public void AReceiverThatHoldsNoOwnedValueIsAssignedLikeAnyLocal(string receiver)
    {
        var copyable = HandBuiltModel.OwnedStruct("Vec2");
        _ = Hold(copyable, "X", f.Int32);
        var type = receiver == "an ordinary class" ? (IMistType)f.Counter : copyable;

        Assert.Empty(Positions(type, null, self => Run(Assign(Ref(self), New(type)))));
    }

    [Theory]
    [InlineData("replaced")]
    [InlineData("bound to ref local 's'")]
    [InlineData("passed as a ref argument")]
    public void AnOwnedValuesReceiverIsNotReplacedOrLentByLocation(string action)
    {
        var reset = Static("Reset", f.Void, new Parameter("r", f.Ticket, new ParameterModifier(false, true, OwnershipKind.Borrowed, ByRefDirection.Ref)));

        var refused = Assert.Single(Positions(f.Ticket, ThisTier.Frozen, self => action switch
        {
            "replaced" => Run(new ReplaceExpression(HandBuiltModel.Node(), Ref(self), New(f.Ticket), f.Ticket)),
            "bound to ref local 's'" => Declare(new LocalVariable("s", f.Ticket) { IsRef = true }, Ref(self)),
            _ => Run(Call(reset, Ref(self))),
        }));

        Assert.Equal("MIST0207", refused.Number.Value);
        Assert.Contains($"Readonly receiver 'self' cannot be {action}", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AReadonlyRefLocalMayStillNameTheReceiver()
    {
        Assert.Empty(Positions(f.Ticket, ThisTier.Frozen, self => Declare(new LocalVariable("s", f.Ticket) { IsRef = true, IsReadonly = true }, Ref(self))));
    }

    [Theory]
    [InlineData("bound to ref local 's'")]
    [InlineData("passed as a ref argument")]
    public void AClassesThisIsNotLentByLocation(string action)
    {
        var reset = Static("Reset", f.Void, new Parameter("r", f.Ticket, new ParameterModifier(false, true, OwnershipKind.Borrowed, ByRefDirection.Ref)));
        Statement statement = action == "passed as a ref argument"
            ? Run(Call(reset, This(f.Ticket)))
            : Declare(new LocalVariable("s", f.Ticket) { IsRef = true }, This(f.Ticket));
        var member = new Method("M", f.Void, [], DeclarationFragments.Public) { Body = HandBuiltModel.Block(statement), DeclaringType = f.Ticket };

        var refused = Assert.Single(f.Model.Analyze(new PositionAnalyzer(), member.Body, member: member));

        Assert.Equal("MIST0207", refused.Number.Value);
        Assert.Contains($"Readonly receiver 'this' cannot be {action}", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnObjectBorrowByLocationRequiresWritableStorage(bool isReadonly)
    {
        var borrow = Static("Borrow", f.Void, new Parameter("r", token, new ParameterModifier(false, false, OwnershipKind.Borrowed)));
        var local = new LocalVariable("slot", token) { IsReadonly = isReadonly };

        var findings = f.Model.Analyze(new PositionAnalyzer(), Call(borrow, Ref(local)));

        if(isReadonly)
        {
            var refused = Assert.Single(findings);
            Assert.Equal("MIST0207", refused.Number.Value);
            Assert.Contains("cannot be lent by location", refused.Message, StringComparison.Ordinal);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Fact]
    public void AReadonlySpansElementIsLentAsACopy()
    {
        var borrow = Static("Borrow", f.Void, new Parameter("r", token, new ParameterModifier(false, false, OwnershipKind.Borrowed)));
        var definition = new StructType("ReadOnlySpan<,>", "Standard", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsRef = true } };
        var span = Ref(new LocalVariable("s", new ConstructedType(definition, [token])));
        var element = new IndexExpression(HandBuiltModel.Node(), span, HandBuiltModel.Literal(f.Int32, 0L), token);

        Assert.Empty(f.Model.Analyze(new PositionAnalyzer(), Call(borrow, element)));
    }

    [Theory]
    [InlineData("owned struct", null)]
    [InlineData("linear struct", "MIST0207")]
    [InlineData("affine struct", "MIST0207")]
    public void AGenericBorrowCanReadReadonlyStorageOnlyWhenACopyIsAllowed(string shape, string? refusal)
    {
        var parameter = LendingConventionTests.Declared(LendingConventionTests.Type("owned type parameter"), "borrowed");
        var local = new LocalVariable("item", LendingConventionTests.Type(shape)) { IsReadonly = true };

        var findings = f.Model.Analyze(new PositionAnalyzer(), Call(Static("Touch", f.Void, parameter), Ref(local)));

        if(refusal is null)
        {
            Assert.Empty(findings);
        }
        else
        {
            Assert.Equal(refusal, Assert.Single(findings).Number.Value);
        }
    }

    [Theory]
    [InlineData("borrowed ref", "passed as a ref argument")]
    [InlineData("borrowed", "lent by location")]
    public void AWritableBorrowThroughAReadonlyRefIsRefused(string borrow, string action)
    {
        var byRef = borrow == "borrowed ref";
        var type = byRef ? (IMistType)f.Engine : token;
        var parameter = new Parameter("r", type, new ParameterModifier(false, byRef, OwnershipKind.Borrowed, byRef ? ByRefDirection.Ref : ByRefDirection.None));
        var local = new LocalVariable("view", type) { IsRef = true, IsReadonly = true };

        var refused = Assert.Single(f.Model.Analyze(new PositionAnalyzer(), Call(Static("Reset", f.Void, parameter), Ref(local))));

        Assert.Equal("MIST0208", refused.Number.Value);
        Assert.Contains($"cannot be {action}", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReadonlyTupleElementCanOnlyBeAliasedReadonly(bool readonlyRef)
    {
        var tuple = Tuple(f.Int32, f.Int32);
        var pair = new LocalVariable("pair", tuple) { IsReadonly = true };
        var view = new LocalVariable("view", f.Int32) { IsRef = true, IsReadonly = readonlyRef };

        var findings = f.Model.Analyze(new PositionAnalyzer(), Declare(view, Access(Ref(pair), tuple.PositionalFields[0])));

        if(readonlyRef)
        {
            Assert.Empty(findings);
        }
        else
        {
            Assert.Equal("MIST0207", Assert.Single(findings).Number.Value);
        }
    }

    [Fact]
    public void AnOwnedStructExtensionCanLendItsOwnReceiverByLocation()
    {
        var borrow = Static("Borrow", f.Void, new Parameter("r", token, new ParameterModifier(false, false, OwnershipKind.Borrowed)));

        Assert.Empty(Positions(token, null, self => Run(Call(borrow, Ref(self)))));
    }

    [Fact]
    public void APatternLeaseInAnOwnedStructExtensionCanLendItsReceiver()
    {
        var borrow = Static("Borrow", f.Void, new Parameter("r", token, new ParameterModifier(false, false, OwnershipKind.Borrowed)));
        var lease = Local("e", token);

        Assert.Empty(Positions(token, ThisTier.Borrowed, self => Match(Ref(self), lease, Run(Call(borrow, Ref(lease))))));
    }

    [Theory]
    [InlineData("ref local")]
    [InlineData("ref return")]
    [InlineData("ref argument")]
    [InlineData("constructor argument")]
    public void AStructFieldCannotEscapeByWritableReferenceThroughReadonlyStorage(string position)
    {
        var owner = HandBuiltModel.Class("Holder");
        var field = new Field("Fixed", token, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = true })
        {
            DeclaringType = owner,
        };
        owner.FieldsList.Add(field);
        var storage = Access(Access(This(owner), field), Assert.Single(token.FieldsList));
        var parameter = new Parameter("r", f.Int32, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref));
        var accept = Static("Accept", f.Void, parameter);
        var create = new Constructor("Holder", owner, [parameter], DeclarationFragments.Public) { DeclaringType = owner };
        Statement statement = position switch
        {
            "ref local" => Declare(new LocalVariable("r", f.Int32) { IsRef = true }, storage),
            "ref return" => new ReturnStatement(storage, f.Int32, isRef: true),
            "ref argument" => Run(Call(accept, storage)),
            _ => Run(new NewExpression(HandBuiltModel.Node(), owner, [storage], create, [], [])),
        };

        var refused = Assert.Single(f.Model.Analyze(new PositionAnalyzer(), statement));

        Assert.Equal("MIST0262", refused.Number.Value);
        Assert.Contains("'Fixed'", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ThisTier.Borrowed)]
    [InlineData(ThisTier.Frozen)]
    public void AnOwnedStructReceiversFieldIsWrittenOnlyAtTheBorrowedLevel(ThisTier tier)
    {
        var findings = Positions(token, tier, self => Run(Assign(Access(Ref(self), id), HandBuiltModel.Literal(f.Int32, 1))));

        if(tier == ThisTier.Borrowed)
        {
            Assert.Empty(findings);
        }
        else
        {
            var refused = Assert.Single(findings);
            Assert.Equal("MIST0207", refused.Number.Value);
            Assert.Contains("Readonly receiver 'self' cannot be assigned to", refused.Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("a readonly field", "MIST0262")]
    [InlineData("a readonly ref parameter", "MIST0208")]
    [InlineData("a writable local", null)]
    public void ABorrowedLeaseOfALocatedStructRequiresWritableStorage(string source, string? refused)
    {
        var (owner, field) = ReadonlyHolder();
        Expression lent = source switch
        {
            "a readonly field" => Access(Ref(new LocalVariable("h", owner)), field),
            "a readonly ref parameter" => Ref(new LocalVariable("c", token) { IsRef = true, IsReadonly = true }),
            _ => Ref(new LocalVariable("slot", token)),
        };

        var findings = f.Model.Analyze(new PositionAnalyzer(), Declare(Local("r", token, OwnershipKind.Borrowed), lent));

        if(refused is null)
        {
            Assert.Empty(findings);
        }
        else
        {
            Assert.Equal(refused, Assert.Single(findings).Number.Value);
        }
    }

    [Theory]
    [InlineData("a readonly field", "MIST0262")]
    [InlineData("a readonly local", "MIST0207")]
    [InlineData("a writable local", null)]
    public void ABorrowedExtensionMemberRequiresAWritableReceiver(string source, string? refused)
    {
        var (owner, field) = ReadonlyHolder();
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = token, Receiver = new LocalVariable("self", token) { IsReceiver = true } };
        var extension = new Method("Ext", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringBlock = block,
            DeclaredThisTier = ThisTier.Borrowed,
            Body = HandBuiltModel.Block(),
            DeclarationNode = HandBuiltModel.Node(),
        };
        block.MethodsList.Add(extension);
        Expression receiver = source switch
        {
            "a readonly field" => Access(Ref(new LocalVariable("h", owner)), field),
            "a readonly local" => Ref(new LocalVariable("slot", token) { IsReadonly = true }),
            _ => Ref(new LocalVariable("slot", token)),
        };
        var caller = HandBuiltModel.Block(Run(Invoke(extension, receiver)));

        var findings = f.Model.Analyze(new PositionAnalyzer(), [Root(caller, null), Root(extension.Body, extension)]);

        if(refused is null)
        {
            Assert.Empty(findings);
        }
        else
        {
            var refusal = Assert.Single(findings);
            Assert.Equal(refused, refusal.Number.Value);
        }
    }

    [Theory]
    [InlineData(ThisTier.Borrowed, false, "MIST0262")]
    [InlineData(ThisTier.Borrowed, true, null)]
    [InlineData(ThisTier.ReadonlyRef, false, null)]
    public void AMemberThatChangesAStructInAReadonlyFieldRunsOnlyWhileItIsConstructed(ThisTier tier, bool constructing, string? refused)
    {
        var (owner, field) = ReadonlyHolder();
        var change = new Method("Inc", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringType = token,
            DeclaredThisTier = tier,
            Body = HandBuiltModel.Block(),
            DeclarationNode = HandBuiltModel.Node(),
        };
        token.MethodsList.Add(change);
        var create = new Constructor("Holder", owner, [], DeclarationFragments.Public) { DeclaringType = owner };
        var receiver = constructing ? Access(This(owner), field) : Access(Ref(new LocalVariable("h", owner)), field);
        var caller = HandBuiltModel.Block(Run(Invoke(change, receiver)));

        var findings = f.Model.Analyze(new PositionAnalyzer(), [Root(caller, constructing ? create : null), Root(change.Body, change)]);

        if(refused is null)
        {
            Assert.Empty(findings);
        }
        else
        {
            var refusal = Assert.Single(findings);
            Assert.Equal(refused, refusal.Number.Value);
            Assert.Contains("'Fixed'", refusal.Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("borrowed declaration", true)]
    [InlineData("mutating call", true)]
    [InlineData("nested pattern", true)]
    [InlineData("field write", true)]
    [InlineData("field read", false)]
    [InlineData("property write", true)]
    [InlineData("property read", false)]
    [InlineData("readonly call", false)]
    [InlineData("declaring constructor", false)]
    [InlineData("another instance in the constructor", true)]
    [InlineData("mutable field", false)]
    public void APatternLeaseKeepsItsLendersReadonlyFieldRestriction(string use, bool refused)
    {
        var owner = HandBuiltModel.OwnedClass("Holder");
        var field = new Field("G", token, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = use != "mutable field" }) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        var call = new Method("Bump", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringType = token,
            DeclaredThisTier = use == "readonly call" ? ThisTier.ReadonlyRef : ThisTier.Borrowed,
            Body = HandBuiltModel.Block(),
            DeclarationNode = HandBuiltModel.Node(),
        };
        token.MethodsList.Add(call);
        var speed = new Property("Speed", f.Int32, DeclarationFragments.Public)
        {
            DeclaringType = token,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        token.PropertiesList.Add(speed);
        var lender = Access(use == "another instance in the constructor" ? Ref(new LocalVariable("other", owner)) : This(owner), field);
        var lease = Local("e", token);
        var reference = new LocalReferenceExpression(HandBuiltModel.Node(20), lease);
        var property = new MemberAccessExpression(HandBuiltModel.Node(), reference, speed.Name, speed.Type, member: new PropertyResult(speed, token, []));
        var ten = HandBuiltModel.Literal(f.Int32, 10);
        Statement readOrWrite = use switch
        {
            "field read" => Run(Access(reference, id)),
            "field write" => Run(Assign(Access(reference, id), ten)),
            "property read" => Run(property),
            "property write" => Run(Assign(property, ten)),
            _ => Run(Invoke(call, reference)),
        };
        if(use == "nested pattern")
        {
            var inner = Local("inner", token);
            reference = new LocalReferenceExpression(HandBuiltModel.Node(30), inner);
            readOrWrite = Match(Ref(lease), inner, Run(Invoke(call, reference)));
        }

        var body = use == "borrowed declaration"
            ? HandBuiltModel.Block(Declare(Local("borrow", token, OwnershipKind.Borrowed), lender))
            : HandBuiltModel.Block(Match(lender, lease, readOrWrite));
        object member = use is "declaring constructor" or "another instance in the constructor"
            ? new Constructor("Holder", owner, [], DeclarationFragments.Public) { DeclaringType = owner, Body = body }
            : new Method("Poke", f.Void, [], DeclarationFragments.Public) { DeclaringType = owner, Body = body };

        var findings = f.Model.Analyze(new PositionAnalyzer(), [Root(body, member), Root(call.Body, call)], types: [token]);

        if(refused)
        {
            var diagnostic = Assert.Single(findings);
            Assert.Equal("MIST0262", diagnostic.Number.Value);
            Assert.Contains("'G'", diagnostic.Message, StringComparison.Ordinal);
            Assert.Equal(DiagnosticHelper.ResolveLocation(use == "borrowed declaration" ? lender.Node : reference.Node).Location, diagnostic.Location);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Fact]
    public void AClrExtensionMayWriteWhatAPatternBoundFromAReadonlyField()
    {
        var count = HandBuiltModel.OwnedStruct("Count");
        var owner = HandBuiltModel.OwnedClass("Holder");
        var field = new Field("G", count, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = true }) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        var bound = Local("e", count);
        var call = FrameFragments.Call(new FrameFragments().ClrExtension(ByRefDirection.Ref), Ref(bound), 0);
        var body = HandBuiltModel.Block(Match(Access(Ref(new LocalVariable("holder", owner)), field), bound, Run(call)));
        var member = new Method("Poke", f.Void, [], DeclarationFragments.Public) { DeclaringType = owner, Body = body };

        Assert.Empty(f.Model.Analyze(new PositionAnalyzer(), [Root(body, member)], types: [count]));
    }

    [Theory]
    [InlineData("mutating getter", true)]
    [InlineData("readonly getter", false)]
    [InlineData("discarded property", false)]
    [InlineData("declaring constructor", false)]
    [InlineData("nested field", true)]
    public void APropertySubpatternChecksTheStorageItsGetterBorrows(string use, bool refused)
    {
        var ten = HandBuiltModel.Literal(f.Int32, 10);
        var result = new ReturnStatement(Access(This(token), id), f.Int32);
        var getter = use == "readonly getter" ? HandBuiltModel.Block(result) : HandBuiltModel.Block(Run(Assign(Access(This(token), id), ten)), result);
        var next = new Property("Next", f.Int32, DeclarationFragments.Public)
        {
            DeclaringType = token,
            Getter = new PropertyAccessor { Body = getter },
        };
        token.PropertiesList.Add(next);
        Pattern value = use == "discarded property"
            ? new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null)
            : new ComparisonPattern(HandBuiltModel.Node(), f.Int32, ComparisonKind.GreaterThan, HandBuiltModel.Literal(f.Int32, 0));
        var access = new PropertySubpattern(HandBuiltModel.Node(30), next.Name, value, next.Type, new PropertyResult(next, token, []));
        var pattern = new PropertyPattern(HandBuiltModel.Node(), token, [access]);
        var receiverType = token;
        if(use == "nested field")
        {
            receiverType = HandBuiltModel.OwnedStruct("Meter");
            receiverType.Modifiers = token.Modifiers;
            var dial = Hold(receiverType, "Dial", token);
            var inner = new PropertySubpattern(HandBuiltModel.Node(), dial.Name, pattern, dial.Type, new FieldResult(dial, receiverType, []));
            pattern = new PropertyPattern(HandBuiltModel.Node(), receiverType, [inner]);
        }

        var owner = HandBuiltModel.OwnedClass("Holder");
        var field = new Field("G", receiverType, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = true }) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        var lease = Local("e", receiverType);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Ref(lease), pattern, f.Model.Type("Boolean"));
        var body = HandBuiltModel.Block(Match(Access(This(owner), field), lease, Run(test)));
        object member = use == "declaring constructor"
            ? new Constructor("Holder", owner, [], DeclarationFragments.Public) { DeclaringType = owner, Body = body }
            : new Method("Poke", f.Void, [], DeclarationFragments.Public) { DeclaringType = owner, Body = body };

        var findings = f.Model.Analyze(new PositionAnalyzer(), [Root(body, member), Root(getter, next)], types: [token]);

        if(refused)
        {
            var diagnostic = Assert.Single(findings);
            Assert.Equal("MIST0262", diagnostic.Number.Value);
            Assert.Contains("'G'", diagnostic.Message, StringComparison.Ordinal);
            Assert.Equal(DiagnosticHelper.ResolveLocation(access.Node).Location, diagnostic.Location);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Theory]
    [InlineData("count", true)]
    [InlineData("indexer", true)]
    [InlineData("readonly", false)]
    [InlineData("discarded item", false)]
    [InlineData("bare slice", false)]
    [InlineData("constructor", false)]
    public void AListPatternChecksTheStorageItsAccessorsBorrow(string use, bool refused)
    {
        var one = HandBuiltModel.Literal(f.Int32, 1);
        var result = new ReturnStatement(one, f.Int32);
        var update = Run(Assign(Access(This(token), id), one));
        var countBody = use is "count" or "bare slice" ? HandBuiltModel.Block(update, result) : HandBuiltModel.Block(result);
        var itemResult = new ReturnStatement(Access(This(token), id), f.Int32);
        var itemBody = use is "readonly" or "count" ? HandBuiltModel.Block(itemResult)
            : HandBuiltModel.Block(Run(Assign(Access(This(token), id), one)), itemResult);

        var count = new Property("Length", f.Int32, DeclarationFragments.Public)
        {
            DeclaringType = token,
            Getter = new PropertyAccessor { Body = countBody },
        };
        token.PropertiesList.Add(count);
        var indexer = new Indexer(f.Int32, [new Parameter("i", f.Int32)], DeclarationFragments.Public)
        {
            DeclaringType = token,
            Getter = new PropertyAccessor { Body = itemBody },
        };
        token.IndexersList.Add(indexer);
        Pattern item = use == "discarded item" ? new CatchAllPattern(HandBuiltModel.Node(40), f.Int32, null)
            : new ComparisonPattern(HandBuiltModel.Node(40), f.Int32, ComparisonKind.Equal, one);
        var element = use == "bare slice" ? new ListPatternElement(null, true, null) : new ListPatternElement(item, false, f.Int32);
        var pattern = new ListPattern(HandBuiltModel.Node(30), [element], token)
        {
            Reads = new CountedIndexer(indexer, f.Int32, count),
        };
        var owner = HandBuiltModel.OwnedClass("Holder");
        var field = new Field("G", token, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = true }) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        var lease = Local("e", token);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Ref(lease), pattern, f.Model.Type("Boolean"));
        var body = HandBuiltModel.Block(Match(Access(This(owner), field), lease, Run(test)));
        object member = use == "constructor"
            ? new Constructor("Holder", owner, [], DeclarationFragments.Public) { DeclaringType = owner, Body = body }
            : new Method("Poke", f.Void, [], DeclarationFragments.Public) { DeclaringType = owner, Body = body };

        var findings = f.Model.Analyze(new PositionAnalyzer(), [Root(body, member), Root(countBody, count), Root(itemBody, indexer)], types: [token]);

        if(refused)
        {
            var diagnostic = Assert.Single(findings);
            Assert.Equal("MIST0262", diagnostic.Number.Value);
            Assert.Contains("'G'", diagnostic.Message, StringComparison.Ordinal);
            Assert.Equal(DiagnosticHelper.ResolveLocation(use == "count" ? pattern.Node : item.Node).Location, diagnostic.Location);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    private IfStatement Match(Expression lender, LocalVariable lease, Statement use)
    {
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), lease.Type, lease);
        var test = new IsPatternExpression(HandBuiltModel.Node(), lender, pattern, f.Model.Type("Boolean"));
        return new IfStatement(test, HandBuiltModel.Block(use), null);
    }

    private (ClassType Owner, Field Fixed) ReadonlyHolder()
    {
        var owner = HandBuiltModel.Class("Holder");
        var field = new Field("Fixed", token, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = true })
        {
            DeclaringType = owner,
        };
        owner.FieldsList.Add(field);
        return (owner, field);
    }

    private static SourceRoot Root(object root, object? member)
    {
        return new SourceRoot(root, null, MistAssembly.Synthetic, member);
    }

    private static InvocationExpression Invoke(Method method, Expression receiver)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, method.ReturnType), [], method.ReturnType, method, []);
    }

    private IReadOnlyList<Diagnostic> Positions(IMistType type, ThisTier? tier, Func<LocalVariable, Statement> statement)
    {
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = type, Receiver = new LocalVariable("self", type) { IsReceiver = true } };
        var member = new Method("Re", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringBlock = block,
            DeclaredThisTier = tier,
            Body = HandBuiltModel.Block(statement(block.Receiver!)),
            DeclarationNode = HandBuiltModel.Node(),
        };
        block.MethodsList.Add(member);

        return f.Model.Analyze(new PositionAnalyzer(), member.Body, member: member);
    }

    private static ThisExpression This(IMistType type)
    {
        return new ThisExpression(HandBuiltModel.Node(), type);
    }

    private static NewExpression New(IMistType type)
    {
        return new NewExpression(HandBuiltModel.Node(), type, [], null, [], []);
    }
}