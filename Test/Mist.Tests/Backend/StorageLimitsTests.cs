using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.GenericDefaultShapes;

namespace Mist.Tests.Backend;

public sealed class StorageLimitsTests
{
    private readonly GenericDefaultShapes shapes = new();
    private readonly DiagnosticBag diagnostics = new(PipelineStage.Backend);

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("packed", 100)]
    [InlineData("tuple", 200)]
    [InlineData("holder", 104)]
    [InlineData("group", 108)]
    [InlineData("optional", 100)]
    [InlineData("wider union", 0)]
    [InlineData("wider union with void", 0)]
    [InlineData("construction", 100)]
    [InlineData("reference", 0)]
    public void AValueCountsTheBytesItIsSureToTake(string kind, int bytes)
    {
        var packed = Packed(100);
        IMistType type = kind switch
        {
            "tuple" => new TupleType([packed, packed]),
            "holder" => Holder(packed, shapes.Integer),
            "group" => Group(packed),
            "optional" => new UnionType([packed, new ClassType("Void", "Standard", null, null, null)]),
            "wider union" => new UnionType([packed, shapes.Integer]),
            "wider union with void" => new UnionType([packed, shapes.Integer, new ClassType("Void", "Standard", null, null, null)]),
            "construction" => Construct(shapes.Box(isStruct: true), packed),
            "reference" => shapes.Box(),
            _ => packed,
        };

        Assert.Equal(bytes, new StorageLimits(diagnostics).Bytes(type));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(StorageLimits.Element, false)]
    [InlineData(StorageLimits.Element + 1, true)]
    public void AnArrayElementIsRefusedPastItsLimit(int bytes, bool refused)
    {
        new StorageLimits(diagnostics).CheckElement(HandBuiltModel.Node(), Packed(bytes), "an array element");

        Assert.Equal(refused ? [BackendDiagnostics.StorageTooLarge.Number] : [], diagnostics.ToImmutableArray().Select(finding => finding.Number));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("enum", StorageLimits.Element, false)]
    [InlineData("enum", StorageLimits.Element + 1, true)]
    [InlineData("storage", int.MaxValue, false)]
    [InlineData("storage", int.MaxValue + 1L, true)]
    [InlineData("class field", StorageLimits.Fields, false)]
    [InlineData("class field", StorageLimits.Fields + 1, true)]
    [InlineData("struct field", StorageLimits.Fields + 1, false)]
    public void ADeclarationIsRefusedPastItsLimit(string kind, long bytes, bool refused)
    {
        var declared = kind switch
        {
            "enum" => new EnumType("Access", "Probe", null, null, null) { IsFlags = true, Packing = Region(bytes), FlagWidth = bytes * 8 },
            "storage" => Packed(bytes),
            _ => (MistType)Holder(kind == "struct field", Packed(bytes)),
        };

        new StorageLimits(diagnostics).CheckDeclaration(declared);

        Assert.Equal(refused ? [BackendDiagnostics.StorageTooLarge.Number] : [], diagnostics.ToImmutableArray().Select(finding => finding.Number));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, 65535, false)]
    [InlineData(false, 70000, true)]
    [InlineData(true, 65535, false)]
    [InlineData(true, 70000, true)]
    public void AnArrayLocalIsCheckedEvenWhenItOnlyHoldsVoid(bool optional, int bytes, bool refused)
    {
        var array = new ConstructedType(new ClassType("Array<,>", "Standard", null, null, null), [Packed(bytes)]);
        IMistType type = optional ? new UnionType([array, new ClassType("Void", "Standard", null, null, null)]) : array;
        var local = new LocalVariable("buffer", type) { DeclarationNode = HandBuiltModel.Node(17) };

        CheckBody(new LocalDeclarationStatement(local, HandBuiltModel.Literal(new ClassType("Void", "Standard", null, null, null))));

        Assert.Equal(refused ? [BackendDiagnostics.StorageTooLarge.Number] : [], diagnostics.ToImmutableArray().Select(finding => finding.Number));
        if(refused)
        {
            Assert.Equal(17, Assert.IsType<SourceRange>(Assert.Single(diagnostics.ToImmutableArray()).Location).Offset);
        }
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Int32")]
    [InlineData("Int32", "Void")]
    public void AWiderUnionDoesNotLoadTheArrayItCanHold(params string[] others)
    {
        var array = new ConstructedType(new ClassType("Array<,>", "Standard", null, null, null), [Packed(70000)]);
        var type = new UnionType([array, .. others.Select(name => new ClassType(name, "Standard", null, null, null))]);
        var local = new LocalVariable("held", type) { DeclarationNode = HandBuiltModel.Node(17) };

        CheckBody(new LocalDeclarationStatement(local, HandBuiltModel.Literal(type)));

        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(65535, false)]
    [InlineData(70000, true)]
    public void ATypeTestLoadsTheArrayItNames(int bytes, bool refused)
    {
        var built = new HandBuiltModel();
        var array = new ConstructedType(new ClassType("Array<,>", "Standard", null, null, null), [Packed(bytes)]);
        var held = HandBuiltModel.Literal(new UnionType([array, built.Type("Int32")]));
        var test = new IsPatternExpression(HandBuiltModel.Node(), held, new TypeTestPattern(HandBuiltModel.Node(17), array, null), built.Type("Boolean"));

        CheckBody(new ExpressionStatement(test));

        Assert.Equal(refused ? [17] : [], diagnostics.ToImmutableArray().Select(finding => Assert.IsType<SourceRange>(finding.Location).Offset));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Dictionary<,>", 65530, true)]
    [InlineData("Dictionary<,>", 65525, true)]
    [InlineData("Dictionary<,>", 65519, false)]
    [InlineData("HashSet<>", 65530, true)]
    [InlineData("HashSet<>", 65527, false)]
    [InlineData("Queue<>", 65535, false)]
    [InlineData("Queue<>", 65536, true)]
    public void ACollectionCountsItsEntryBookkeeping(string name, int bytes, bool refused)
    {
        IMistType[] arguments = name == "Dictionary<,>" ? [new HandBuiltModel().Type("Int64"), Packed(bytes)] : [Packed(bytes)];
        var type = new ConstructedType(new ClassType(name, "System.Collections.Generic", null, null, null), arguments);
        var creation = new NewExpression(HandBuiltModel.Node(17), type, [], null, [], null);

        CheckBody(new ExpressionStatement(creation));

        Assert.Equal(refused ? [BackendDiagnostics.StorageTooLarge.Number] : [], diagnostics.ToImmutableArray().Select(finding => finding.Number));
        if(refused)
        {
            Assert.Equal(17, Assert.IsType<SourceRange>(Assert.Single(diagnostics.ToImmutableArray()).Location).Offset);
        }
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Int32", 65530, false)]
    [InlineData("Int32", 70000, false)]
    [InlineData("Void", 65000, false)]
    [InlineData("Void", 65530, true)]
    public void AHashEntryCountsAUnionOnlyWhenItIsStoredInline(string other, int bytes, bool refused)
    {
        var built = new HandBuiltModel();
        var held = new UnionType([Packed(bytes), new ClassType(other, "Standard", null, null, null)]);
        var type = new ConstructedType(new ClassType("Dictionary<,>", "System.Collections.Generic", null, null, null), [built.Type("Int32"), held]);

        CheckBody(new ExpressionStatement(new NewExpression(HandBuiltModel.Node(17), type, [], null, [], null)));

        Assert.Equal(refused ? [BackendDiagnostics.StorageTooLarge.Number] : [], diagnostics.ToImmutableArray().Select(finding => finding.Number));
    }

    private void CheckBody(Statement statement)
    {
        var built = new HandBuiltModel();
        var unit = new CompilationUnit
        {
            SourcePath = "hand-built.mist",
            TopLevelMethod = new Method("Main", built.Type("Void"), [], default) { Body = HandBuiltModel.Block(statement) },
        };
        unit.Types.Add(Packed(1));
        built.Model.AddSelfAssembly("Probe").CompilationUnits.Add(unit);
        _ = StorageLimits.Refused(built.Model, diagnostics);
    }

    private ConcreteType Holder(params IMistType[] held)
    {
        return Holder(isStruct: true, held);
    }

    private ConcreteType Holder(bool isStruct, params IMistType[] held)
    {
        var holder = shapes.Type("Holder", isStruct);
        foreach(var (type, index) in held.Select((type, index) => (type, index)))
        {
            _ = Slot(holder, $"Held{index}", type);
        }

        return holder;
    }

    private ConcreteType Group(IMistType beside)
    {
        var holder = Holder(beside);
        var region = new PackedRegion(BindingFragments.At<PackedSpecifierNode>(), false, 8, null);
        region.Entries.Add(new PackedEntry(Slot(holder, "Count", shapes.Integer), 0, HandBuiltModel.Node()));
        holder.PackedRegions.Add(region);
        return holder;
    }

    private static StructType Packed(long bytes)
    {
        var type = HandBuiltModel.Struct("Large");
        type.PackedRegions.Add(Region(bytes));
        return type;
    }

    private static PackedRegion Region(long bytes)
    {
        return new PackedRegion(BindingFragments.At<PackedSpecifierNode>(), true, bytes, null);
    }
}