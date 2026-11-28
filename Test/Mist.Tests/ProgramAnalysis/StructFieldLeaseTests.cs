using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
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

/// <summary>
/// A struct field is part of its holder's storage, so a member that can change its struct receiver changes the holder: called
/// on a struct field at any depth of struct fields and tuple elements reached through a frozen or readonly ref lease of an owned
/// type, a changing method, setter, indexer setter or getter is refused once at the use, a .NET method too unless it or its
/// struct is declared readonly, and a copy or a pattern variable of the lease that such a use would change is refused once by
/// inference. A reading member, a borrowed lease and a member of a class-typed field are admitted.
/// </summary>
[Trait("Tier", "2")]
public sealed class StructFieldLeaseTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly ClassType car;
    private readonly Field q;
    private readonly Field l;
    private readonly Field outerP;
    private readonly Field t;
    private readonly Field w;
    private readonly Field p;
    private readonly Method bump;
    private readonly Method look;
    private readonly Method plainBump;
    private readonly Method offset;
    private readonly Method isEmpty;
    private readonly Property level;
    private readonly Property grows;
    private readonly Property px;
    private readonly Indexer slot;

    public StructFieldLeaseTests()
    {
        var point = new StructType("Point", "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
        var x = Hold(point, "X", f.Int32);
        Block writes()
        {
            return HandBuiltModel.Block(Run(Assign(Access(This(point), x), HandBuiltModel.Literal(f.Int32, 1L))));
        }

        Block reads()
        {
            return HandBuiltModel.Block(new ReturnStatement(Access(This(point), x), f.Int32));
        }

        bump = new Method("Bump", f.Void, [], DeclarationFragments.Public) { DeclaringType = point, Body = writes() };
        look = new Method("Look", f.Int32, [], DeclarationFragments.Public) { DeclaringType = point, Body = reads() };
        point.MethodsList.AddRange([bump, look]);
        level = new Property("Level", f.Int32, DeclarationFragments.Public)
        {
            DeclaringType = point,
            Getter = new PropertyAccessor { Body = reads() },
            Setter = new PropertyAccessor { Body = writes() },
        };
        grows = new Property("Grows", f.Int32, DeclarationFragments.Public)
        {
            DeclaringType = point,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(Run(Assign(Access(This(point), x), HandBuiltModel.Literal(f.Int32, 1L))), new ReturnStatement(Access(This(point), x), f.Int32)) },
        };
        point.PropertiesList.AddRange([level, grows]);
        slot = new Indexer(f.Int32, [new Parameter("i", f.Int32)], DeclarationFragments.Public)
        {
            DeclaringType = point,
            Getter = new PropertyAccessor { Body = reads() },
            Setter = new PropertyAccessor { Body = writes() },
        };
        point.IndexersList.Add(slot);

        var outer = new StructType("Outer", "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
        outerP = Hold(outer, "P", point);

        var plain = Class("Plain", default);
        var count = Hold(plain, "Count", f.Int32);
        plainBump = new Method("Bump", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringType = plain,
            Body = HandBuiltModel.Block(Run(Assign(Access(This(plain), count), HandBuiltModel.Literal(f.Int32, 1L)))),
        };
        plain.MethodsList.Add(plainBump);

        var clr = new StructType("ClrPoint", "System.Drawing", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public with { IsClrProjected = true } };
        offset = new Method("Offset", f.Void, [], DeclarationFragments.Public with { IsClrProjected = true }) { DeclaringType = clr };
        isEmpty = new Method("IsEmpty", f.Int32, [], DeclarationFragments.Public with { IsClrProjected = true, IsReadonly = true }) { DeclaringType = clr };
        clr.MethodsList.AddRange([offset, isEmpty]);
        px = new Property("X", f.Int32, DeclarationFragments.Public with { IsClrProjected = true }) { DeclaringType = clr, Getter = new PropertyAccessor(), Setter = new PropertyAccessor() };
        clr.PropertiesList.Add(px);

        car = Class("Car", new MemberModifiers { IsOwned = true });
        q = Hold(car, "Q", point);
        l = Hold(car, "L", outer);
        t = Hold(car, "T", Tuple(point, f.Int32));
        w = Hold(car, "W", plain);
        p = Hold(car, "P", clr);
    }

    [Theory]
    [InlineData("call", OwnershipKind.Frozen, "MIST0231")]
    [InlineData("call", OwnershipKind.Unrestricted, "MIST0231")]
    [InlineData("call", OwnershipKind.Borrowed, null)]
    [InlineData("call of a struct field's struct field", OwnershipKind.Frozen, "MIST0231")]
    [InlineData("call of a struct field's struct field", OwnershipKind.Borrowed, null)]
    [InlineData("call of a tuple element", OwnershipKind.Frozen, "MIST0231")]
    [InlineData("call of a tuple element", OwnershipKind.Unrestricted, "MIST0231")]
    [InlineData("call of a tuple element", OwnershipKind.Borrowed, null)]
    [InlineData("setter", OwnershipKind.Frozen, "MIST0231")]
    [InlineData("setter", OwnershipKind.Unrestricted, "MIST0231")]
    [InlineData("setter", OwnershipKind.Borrowed, null)]
    [InlineData("indexer setter", OwnershipKind.Frozen, "MIST0231")]
    [InlineData("indexer setter", OwnershipKind.Borrowed, null)]
    [InlineData("changing getter", OwnershipKind.Frozen, "MIST0231")]
    [InlineData("changing getter", OwnershipKind.Unrestricted, "MIST0231")]
    [InlineData("changing getter", OwnershipKind.Borrowed, null)]
    [InlineData(".NET call", OwnershipKind.Frozen, "MIST0231")]
    [InlineData(".NET call", OwnershipKind.Borrowed, null)]
    [InlineData(".NET setter", OwnershipKind.Frozen, "MIST0231")]
    [InlineData(".NET setter", OwnershipKind.Borrowed, null)]
    [InlineData("reading call", OwnershipKind.Frozen, null)]
    [InlineData("reading call", OwnershipKind.Unrestricted, null)]
    [InlineData("reading getter", OwnershipKind.Frozen, null)]
    [InlineData(".NET readonly call", OwnershipKind.Frozen, null)]
    [InlineData("call of a class field", OwnershipKind.Frozen, null)]
    public void AChangeOfAStructFieldThroughAReadingLeaseIsRefusedOnceAtTheUse(string shape, OwnershipKind lease, string? expected)
    {
        var body = HandBuiltModel.Block(Use(shape, Ref(Lease(lease))));

        var found = f.Model.Analyze(new TierAnalyzer(), body);

        Assert.Equal(expected, found.SingleOrDefault()?.Number.Value);
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [InlineData("call", "copy", OwnershipKind.Frozen, "MIST0569")]
    [InlineData("call", "copy", OwnershipKind.Borrowed, null)]
    [InlineData("call of a tuple element", "copy", OwnershipKind.Frozen, "MIST0569")]
    [InlineData("setter", "copy", OwnershipKind.Frozen, "MIST0569")]
    [InlineData("setter", "copy", OwnershipKind.Borrowed, null)]
    [InlineData("changing getter", "copy", OwnershipKind.Frozen, "MIST0569")]
    [InlineData("reading call", "copy", OwnershipKind.Frozen, null)]
    [InlineData("reading getter", "copy", OwnershipKind.Frozen, null)]
    [InlineData("call", "pattern variable", OwnershipKind.Frozen, "MIST0569")]
    [InlineData("call", "pattern variable", OwnershipKind.Borrowed, null)]
    [InlineData("reading call", "pattern variable", OwnershipKind.Frozen, null)]
    public void ACopyOfAReadingLeaseThatAStructFieldChangeWouldChangeIsRefusedOnceByInference(string shape, string binding, OwnershipKind lease, string? expected)
    {
        var c = Lease(lease);
        var d = Local("d", car, infers: true);
        Statement[] statements = binding == "copy"
            ? [Declare(d, Ref(c)), Use(shape, Ref(d))]
            : [new IfStatement(new IsPatternExpression(HandBuiltModel.Node(), Ref(c), new TypeTestPattern(HandBuiltModel.Node(), car, d), f.Int32), HandBuiltModel.Block(Use(shape, Ref(d))), null)];

        var found = f.Model.Analyze(new TierInferenceAnalyzer(), HandBuiltModel.Block(statements));

        Assert.Equal(expected, found.SingleOrDefault()?.Number.Value);
    }

    private LocalVariable Lease(OwnershipKind lease)
    {
        var readonlyRef = lease == OwnershipKind.Unrestricted;
        var parameter = new Parameter("c", car, new ParameterModifier(IsReadonly: readonlyRef, IsRef: readonlyRef, lease)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(1) };
        return new LocalVariable("c", car) { Ownership = lease, Parameter = parameter, IsRef = readonlyRef };
    }

    private Statement Use(string shape, Expression lease)
    {
        var two = HandBuiltModel.Literal(f.Int32, 2L);
        return shape switch
        {
            "call of a struct field's struct field" => Run(CallOn(Access(Access(lease, l), outerP), bump, 37)),
            "call of a tuple element" => Run(CallOn(Access(Access(lease, t), ((TupleType)t.Type).PositionalFields[0]), bump, 37)),
            "setter" => Run(Assign(Read(Access(lease, q), level), two)),
            "indexer setter" => Run(Assign(new IndexExpression(HandBuiltModel.Node(37), Access(lease, q), two, f.Int32) { Indexer = slot }, two)),
            "changing getter" => Declare(Local("n", f.Int32), Read(Access(lease, q), grows)),
            ".NET call" => Run(CallOn(Access(lease, p), offset, 37)),
            ".NET setter" => Run(Assign(Read(Access(lease, p), px), two)),
            ".NET readonly call" => Run(CallOn(Access(lease, p), isEmpty, 37)),
            "reading call" => Run(CallOn(Access(lease, q), look, 37)),
            "reading getter" => Declare(Local("n", f.Int32), Read(Access(lease, q), level)),
            "call of a class field" => Run(CallOn(Access(lease, w), plainBump, 37)),
            _ => Run(CallOn(Access(lease, q), bump, 37)),
        };
    }

    private static MemberAccessExpression Read(Expression receiver, Property property)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(37), receiver, property.Name, property.Type, member: new PropertyResult(property, receiver.Type, []));
    }
}