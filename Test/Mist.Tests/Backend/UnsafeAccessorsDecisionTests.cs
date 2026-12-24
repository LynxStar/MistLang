using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UnsafeAccessorsDecisionTests
{
    private const string Accessor = "[System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind";

    private readonly HandBuiltModel model = new();
    private readonly ClassType strip = HandBuiltModel.Class("Strip");
    private readonly DiagnosticBag diagnostics = new();
    private readonly UnsafeAccessors accessors;

    public UnsafeAccessorsDecisionTests()
    {
        accessors = new UnsafeAccessors(HandBuiltModel.Class("Copy"), "Out", diagnostics);
    }

    private ClassType Integer => model.Type("Int32");

    private ClassType Text => model.Type("String");

    [Theory]
    [InlineData(false, false, "Field, Name = \"count\")]", "(Strip __target);")]
    [InlineData(false, true, "StaticField, Name = \"count\")]", "(Strip? __target);")]
    [InlineData(true, false, "Field, Name = \"<count>k__BackingField\")]", "(Strip __target);")]
    [InlineData(true, true, "StaticField, Name = \"<count>k__BackingField\")]", "(Strip? __target);")]
    public void StorageIsReachedByReferenceUnderItsMetadataNameAndKind(bool isProperty, bool isStatic, string attribute, string target)
    {
        var name = isProperty
            ? accessors.BackingField(Property(strip, "count", isStatic), strip)
            : accessors.Field(Field(strip, "count", Integer, isStatic), strip);

        Assert.Equal("__Out_Probe_Strip_count", name);
        Assert.Equal([$"{Accessor}.{attribute}", $"private static extern ref int {name}{target}"], Assert.Single(accessors.Declarations));
        Assert.Empty(accessors.Holders);
    }

    [Theory]
    [InlineData(false, false, "Method, Name = \"get_Note\")]", "int", "get_Note(Strip __target);")]
    [InlineData(false, true, "StaticMethod, Name = \"get_Note\")]", "int", "get_Note(Strip? __target);")]
    [InlineData(true, false, "Method, Name = \"set_Note\")]", "void", "set_Note(Strip __target, int value);")]
    [InlineData(true, true, "StaticMethod, Name = \"set_Note\")]", "void", "set_Note(Strip? __target, int value);")]
    public void APropertyIsReachedThroughTheAccessorMethodAskedFor(
        bool isSetter, bool isStatic, string attribute, string returns, string signature)
    {
        _ = accessors.Property(Property(strip, "Note", isStatic), strip, isSetter);

        Assert.Equal(
            [$"{Accessor}.{attribute}", $"private static extern {returns} __Out_Probe_Strip_{signature}"],
            Assert.Single(accessors.Declarations));
    }

    [Fact]
    public void ASetterAskedForAValueTarget_TakesItByReference()
    {
        var gauge = HandBuiltModel.Struct("Gauge");

        _ = accessors.Property(Property(gauge, "Level"), gauge, isSetter: true);

        Assert.Equal("private static extern void __Out_Probe_Gauge_set_Level(in Gauge __target, int value);", Assert.Single(accessors.Declarations)[1]);
    }

    [Theory]
    [InlineData("field")]
    [InlineData("backing field")]
    [InlineData("getter")]
    [InlineData("setter")]
    [InlineData("indexer getter")]
    [InlineData("indexer setter")]
    [InlineData("method")]
    public void AMemberReachedAgain_KeepsItsNameAndItsOneDeclaration(string kind)
    {
        var field = Field(strip, "count", Integer);
        var property = Property(strip, "Note");
        var indexer = new Indexer(Integer, [new Parameter("index", Text)], default) { DeclaringType = strip };
        var method = Take(strip, Integer);

        string reach()
        {
            return kind switch
            {
                "field" => accessors.Field(field, strip),
                "backing field" => accessors.BackingField(property, strip),
                "getter" => accessors.Property(property, strip, isSetter: false),
                "setter" => accessors.Property(property, strip, isSetter: true),
                "indexer getter" => accessors.Indexer(indexer, strip, isSetter: false),
                "indexer setter" => accessors.Indexer(indexer, strip, isSetter: true),
                _ => accessors.Method(method, strip),
            };
        }

        Assert.Equal(reach(), reach());
        _ = Assert.Single(accessors.Declarations);
    }

    [Theory]
    [InlineData(false, "__Out_Probe_Strip_Take")]
    [InlineData(true, "__Out_Probe_Strip_Access<int>.__Take")]
    public void OverloadsAreDeclaredApartButEachTargetsTheSharedMetadataName(bool isGeneric, string first)
    {
        var owner = isGeneric ? new ConstructedType(strip, [Integer]) : (IMistType)strip;
        if(isGeneric)
        {
            _ = DeclarationFragments.Parameter(strip, strip.Scope, "T");
        }

        var names = new[] { Integer, Text, HandBuiltModel.Class("Other") }.Select(type => accessors.Method(Take(strip, type), owner)).ToList();
        var lines = isGeneric ? Assert.Single(accessors.Holders).Members : accessors.Declarations.SelectMany(declaration => declaration);

        Assert.Equal([first, $"{first}_2", $"{first}_3"], names);
        Assert.Equal(3, lines.Count(line => line == $"{Accessor}.Method, Name = \"Take\")]"));
    }

    [Fact]
    public void AMethodEmittedUnderAnOverloadName_IsTargetedByThatName()
    {
        var take = Take(strip, Integer);
        take.ConstraintOverloadName = "Take_struct";

        Assert.Equal("__Out_Probe_Strip_Take", accessors.Method(take, strip));
        Assert.Equal($"{Accessor}.Method, Name = \"Take_struct\")]", Assert.Single(accessors.Declarations)[0]);
    }

    [Fact]
    public void AMemberOfAGenericType_IsDeclaredOnceOverItsParametersAndCalledAtEachConstruction()
    {
        var cell = HandBuiltModel.Class("Cell<>");
        var parameter = DeclarationFragments.Parameter(cell, cell.Scope, "T");
        var content = Field(cell, "content", parameter);

        Assert.Equal("__Out_Probe_Cell_Access<int>.__content", accessors.Field(content, new ConstructedType(cell, [Integer])));
        Assert.Equal("__Out_Probe_Cell_Access<string>.__content", accessors.Field(content, new ConstructedType(cell, [Text])));
        Assert.Equal("__Out_Probe_Cell_Access<T>.__content", accessors.Field(content, cell));

        var holder = Assert.Single(accessors.Holders);
        Assert.Equal("__Out_Probe_Cell_Access", holder.Name);
        Assert.Equal([parameter], holder.Parameters);
        Assert.Equal([$"{Accessor}.Field, Name = \"content\")]", "public static extern ref T __content(Probe.Cell<T> __target);"], holder.Members);
        Assert.Empty(accessors.Declarations);
    }

    [Fact]
    public void AMemberOfATypeNestedInAGeneric_IsHeldPerDeclaringTypeOverTheEnclosingParametersFirst()
    {
        var outer = HandBuiltModel.Class("Outer<>");
        var a = DeclarationFragments.Parameter(outer, outer.Scope, "A");
        var inner = new ClassType("Inner<>", "Probe", new Scope(null), outer, null);
        var b = DeclarationFragments.Parameter(inner, inner.Scope, "B");
        var own = new ClassType("Own", "Probe", new Scope(null), outer, null);
        var enclosing = new ConstructedType(outer, [Integer]);

        Assert.Equal(
            "__Out_Probe_Outer_Inner_Access<int, string>.__held",
            accessors.Field(Field(inner, "held", b), new ConstructedType(inner, [Text], enclosing)));
        Assert.Equal(
            "__Out_Probe_Outer_Own_Access<int>.__held",
            accessors.Field(Field(own, "held", a), new ConstructedType(own, [], enclosing)));

        Assert.Collection(
            accessors.Holders,
            holder =>
            {
                Assert.Equal([a, b], holder.Parameters);
                Assert.Equal("public static extern ref B __held(Probe.Outer<A>.Inner<B> __target);", holder.Members[1]);
            },
            holder =>
            {
                Assert.Equal([a], holder.Parameters);
                Assert.Equal("public static extern ref A __held(Probe.Outer<A>.Own __target);", holder.Members[1]);
            });
    }

    [Fact]
    public void AMemberOfATypeNestedInAVariadicType_IsHeldOncePerWidthOverTheElements()
    {
        var outer = HandBuiltModel.Class("Outer<>");
        var pack = new TypeParameter("Ts", 0, outer.Scope, outer) { PackKind = TypePackKind.Unbracketed };
        outer.TypeParametersList.Add(pack);
        var own = new ClassType("Own", "Probe", new Scope(null), outer, null);
        var held = Field(own, "held", Integer);

        string reach(params IMistType[] elements)
        {
            var around = new ConstructedType(outer, [model.Interner.LiftPack(model.Type("Type"), new TypePackValue(elements))]);
            return accessors.Field(held, new ConstructedType(own, [], around));
        }

        Assert.Equal("__Out_Probe_Outer_Own_Access_1<int>.__held", reach(Integer));
        Assert.Equal("__Out_Probe_Outer_Own_Access_2<string, int>.__held", reach(Text, Integer));
        Assert.Equal("__Out_Probe_Outer_Own_Access_2<int, int>.__held", reach(Integer, Integer));

        Assert.Equal(
            [
                ("__Out_Probe_Outer_Own_Access_1", "T1", "public static extern ref int __held(Probe.Outer_1<T1>.Own __target);"),
                ("__Out_Probe_Outer_Own_Access_2", "T1, T2", "public static extern ref int __held(Probe.Outer_2<T1, T2>.Own __target);"),
            ],
            accessors.Holders.Select(holder => (holder.Name, string.Join(", ", holder.Parameters.Select(parameter => parameter.Name)), holder.Members[1])));
        Assert.Empty(accessors.Declarations);
    }

    [Fact]
    public void AVariadicMethod_IsHeldOncePerWidthUnderTheNameOfThatWidth()
    {
        var bag = HandBuiltModel.Class("Bag<>");
        _ = DeclarationFragments.Parameter(bag, bag.Scope, "T1");
        var many = Take(bag, Integer);
        many.TypeParametersList.Add(new TypeParameter("Us", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed });

        string reach(params IMistType[] elements)
        {
            return accessors.Method(many, new ConstructedType(bag, [Text]), typeArguments: [model.Interner.LiftPack(model.Type("Type"), new TypePackValue(elements))]);
        }

        Assert.Equal("__Out_Probe_Bag_Access<string>.__Take<int, string>", reach(Integer, Text));
        Assert.Equal("__Out_Probe_Bag_Access<string>.__Take<string, int>", reach(Text, Integer));
        Assert.Equal("__Out_Probe_Bag_Access<string>.__Take_2", reach());

        Assert.Equal(
            [
                $"{Accessor}.Method, Name = \"Take_2\")]",
                "public static extern int __Take<T2, T3>(Probe.Bag<T1> __target, int value);",
                $"{Accessor}.Method, Name = \"Take_0\")]",
                "public static extern int __Take_2(Probe.Bag<T1> __target, int value);",
            ],
            Assert.Single(accessors.Holders).Members);
    }

    [Fact]
    public void AccessorsWithNoHomeType_AreVisibleToTheWholeAssembly()
    {
        var shared = new UnsafeAccessors(home: null, "Initialize", diagnostics);

        Assert.Equal("__Initialize_Probe_Strip_set_Note", shared.Property(Property(strip, "Note"), strip, isSetter: true));
        Assert.StartsWith("internal static extern void ", Assert.Single(shared.Declarations)[1], StringComparison.Ordinal);
    }

    private static Field Field(MemberType declaring, string name, IMistType type, bool isStatic = false)
    {
        return new Field(name, type, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = isStatic }) { DeclaringType = declaring };
    }

    private Property Property(MemberType declaring, string name, bool isStatic = false)
    {
        return new Property(name, Integer, new MemberModifiers { IsStatic = isStatic }) { DeclaringType = declaring };
    }

    private Method Take(MemberType declaring, IMistType parameter)
    {
        return new Method("Take", Integer, [new Parameter("value", parameter)], default) { DeclaringType = declaring };
    }
}