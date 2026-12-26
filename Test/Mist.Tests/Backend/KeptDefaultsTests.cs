using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A body a derived struct absorbs keeps the default its base ran (specs/struct-inheritance, introduction: struct
/// inheritance has no method overriding), as far as C# can hold that default on the derived struct.
/// </summary>
public sealed class KeptDefaultsTests
{
    private readonly HandBuiltModel model = new();
    private readonly AbstractType hold = new("IHold", "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("plain", false, true)]
    [InlineData("async", false, true)]
    [InlineData("async that writes", false, false)]
    [InlineData("calls an async writer", false, false)]
    [InlineData("hands out this", false, true)]
    [InlineData("hands out this", true, false)]
    [InlineData("calls what hands out this", false, true)]
    [InlineData("calls what hands out this", true, false)]
    [InlineData("calls through this", true, true)]
    [InlineData("names its method", false, true)]
    [InlineData("names its method", true, false)]
    [InlineData("names a local function", true, true)]
    [InlineData("calls an extension", false, true)]
    [InlineData("calls an extension", true, false)]
    [InlineData("hashes itself", true, false)]
    [InlineData("prints itself", true, true)]
    public void ADefaultTheDerivedStructAnswers_IsKeptWhereCSharpCanHoldIt(string body, bool isRef, bool kept)
    {
        var async = DeclarationFragments.Public with { IsAsync = true };
        var self = new ThisExpression(HandBuiltModel.Node(), hold);
        var step = Declare(hold, "Step", Number(), body == "calls an async writer" ? async : null);
        var taking = Declare(hold, "Taking", Number(), null, new Parameter("who", hold));
        var passing = Declare(hold, "Passing", CloneFragments.Call(taking, receiver: null, 40, self));
        var outer = new Method(body switch { "hashes itself" => "GetHashCode", "prints itself" => "ToString", _ => "Extended" }, model.Type("Int32"), [], DeclarationFragments.Public)
        {
            DeclaringType = body.EndsWith("itself", StringComparison.Ordinal) ? model.Type("Object") : null,
        };
        var function = new FunctionType([], model.Type("Int32"));
        var running = Declare(hold, "Running", Number(), null, new Parameter("what", function));
        var label = Declare(hold, "Label", body switch
        {
            "names its method" => CloneFragments.Call(running, receiver: null, 40, new FunctionReferenceExpression(HandBuiltModel.Node(), null, step, function)),
            "names a local function" => CloneFragments.Call(running, receiver: null, 40, new FunctionReferenceExpression(HandBuiltModel.Node(), null, outer, function)),
            "calls an extension" or "hashes itself" or "prints itself" => CloneFragments.Call(outer, self, 40),
            "calls an async writer" => CloneFragments.Call(step, receiver: null, 40),
            "calls through this" => CloneFragments.Call(step, self, 40),
            "hands out this" => CloneFragments.Call(taking, receiver: null, 40, self),
            "calls what hands out this" => CloneFragments.Call(passing, receiver: null, 40),
            _ => Number(),
        }, body.StartsWith("async", StringComparison.Ordinal) ? async : null);
        var root = Struct("Root", null, hold);
        _ = Declare(root, "Go", CloneFragments.Call(label, receiver: null, 50));
        var leaf = Struct("Leaf", root);
        leaf.Modifiers = leaf.Modifiers with { IsRef = isRef };
        _ = Declare(leaf, "Label", Number(), label.Modifiers);
        var answer = Declare(leaf, "Step", Number(), step.Modifiers);
        using var signatures = AsyncReceiverSignatures.Enter(new Dictionary<(object, StructType), bool>
        {
            [(label, leaf)] = body == "async that writes",
            [(answer, leaf)] = body == "calls an async writer",
        });

        var copies = DefaultMemberDuplication.For(leaf, leaf.MethodsList).FindAll(entry => ReferenceEquals(entry.Method, label));

        Assert.Equal(kept ? [root] : [], copies.SelectMany(entry => entry.CalledFrom!));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Add", false, 1, true)]
    [InlineData("Add", true, 1, true)]
    [InlineData("Add", false, 2, false)]
    [InlineData("Sum", false, 1, false)]
    public void ADefaultTheDerivedStructListsAgain_IsKeptBesideItsPublicFormWhereAnOverloadRivalsIt(string name, bool byDefault, int parameters, bool kept)
    {
        var (root, add) = Calling();
        var rivals = new AbstractType("IMore", "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
        var leaf = byDefault ? Struct("Leaf", root, hold, rivals) : Struct("Leaf", root, hold);
        _ = Declare(byDefault ? rivals : leaf, name, Number(), null,
            [.. Enumerable.Range(0, parameters).Select(i => new Parameter($"p{i}", model.Type("Int32")))]);

        var copies = DefaultMemberDuplication.For(leaf, leaf.MethodsList).FindAll(entry => ReferenceEquals(entry.Method, add));

        Assert.Null(copies[0].GeneratedName);
        Assert.Equal(kept ? [root] : [], copies.Skip(1).SelectMany(entry => entry.CalledFrom!));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnOverloadTheBaseWeighedItself_LeavesTheDefaultItsPublicFormAlone()
    {
        var (root, add) = Calling();
        _ = Declare(root, "Add", Number(), null, new Parameter("by", model.Type("Int32")));
        var leaf = Struct("Leaf", root, hold);

        _ = Assert.Single(DefaultMemberDuplication.For(leaf, leaf.MethodsList), entry => ReferenceEquals(entry.Method, add));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnAbsorbedBody_CallsTheKeptDefaultWhereTheDerivedStructsOverloadRivalsItsPublicForm()
    {
        var (root, add) = Calling();
        var leaf = Struct("Leaf", root, hold);
        _ = Declare(leaf, "Add", Number(), null, new Parameter("by", model.Type("Int32")));
        var kept = DefaultMemberDuplication.For(leaf, leaf.MethodsList).Find(entry => ReferenceEquals(entry.Method, add) && entry.CalledFrom is not null)!;

        var text = Emit(leaf);

        Assert.Contains($"return {kept.GeneratedName}(1L);", text, StringComparison.Ordinal);
        Assert.Contains("public int Add(long by)", text, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ADefaultRestatedOnTheDerivedStruct_CallsTheBasesAnswerOfItsSlotBesideANarrowerOverload()
    {
        var slot = new Method("Add", model.Type("Int32"), [new Parameter("by", model.Type("Int64"))], DeclarationFragments.Public) { DeclaringType = hold };
        hold.MethodsList.Add(slot);
        var two = Declare(hold, "Two", CloneFragments.Call(slot, receiver: null, 40, HandBuiltModel.Literal(model.Type("Int32"), 1L)));
        var root = Struct("Root", null, hold);
        _ = Declare(root, "Add", Number(), null, new Parameter("by", model.Type("Int64")));
        _ = Declare(root, "Go", CloneFragments.Call(two, receiver: null, 50));
        var leaf = Struct("Leaf", root);
        _ = Declare(leaf, "Add", Number(), null, new Parameter("by", model.Type("Int32")));

        Assert.Contains("return Add(((long)", Emit(leaf), StringComparison.Ordinal);
        Assert.DoesNotContain("return Add(((long)", Emit(root), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ADefaultRestatedOnTheDerivedStruct_CallsThatStructsOwnMemberAndNotTheDefaultKeptForTheBase(bool listed, bool onThis)
    {
        var step = Declare(hold, "Step", Number());
        var twice = Declare(hold, "Twice", CloneFragments.Call(step, onThis ? new ThisExpression(HandBuiltModel.Node(), hold) : null, 40));
        var root = Struct("Root", null, hold);
        _ = Declare(root, "Go", CloneFragments.Call(step, receiver: null, 50));
        var leaf = Struct("Leaf", root, listed ? [hold] : []);
        _ = Declare(leaf, "Step", Number());
        var copies = DefaultMemberDuplication.For(leaf, leaf.MethodsList);
        var kept = copies.Find(entry => ReferenceEquals(entry.Method, step))!.GeneratedName;
        var restated = copies.Find(entry => ReferenceEquals(entry.Method, twice))!.GeneratedName ?? "Twice";

        var lines = Emit(leaf).Split('\n', StringSplitOptions.TrimEntries).ToList();

        Assert.Equal($"return {(onThis ? "this." : "")}Step();", lines[lines.FindIndex(line => line.EndsWith($"int {restated}()", StringComparison.Ordinal)) + 2]);
        Assert.Equal($"return {kept}();", lines[lines.FindIndex(line => line.EndsWith("int Go()", StringComparison.Ordinal)) + 2]);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AnAbsorbedBody_CallsTheDefaultItsWriterMeantWhereTheDerivedStructDeclaresTheName(bool isRef, bool writerMaps)
    {
        var label = Declare(hold, "Label", Number());
        var root = Struct("Root", null, hold);
        var writer = writerMaps ? Struct("Middle", root) : root;
        if(writerMaps)
        {
            var own = Declare(writer, "Own", Number());
            writer.ConformancesList.Add(new ConformanceDeclaration(writer, hold, "Probe", [new MethodMapping(own, label, hold)], [], HandBuiltModel.Node()));
        }

        _ = Declare(writer, "Go", CloneFragments.Call(label, receiver: null, 50));
        var leaf = Struct("Leaf", writer);
        leaf.Modifiers = leaf.Modifiers with { IsRef = isRef };
        _ = Declare(leaf, "Label", Number());
        var kept = Assert.Single(DefaultMemberDuplication.For(leaf, leaf.MethodsList), entry => ReferenceEquals(entry.Method, label));

        var lines = Emit(leaf).Split('\n', StringSplitOptions.TrimEntries).ToList();

        Assert.Contains(writer, kept.CalledFrom!);
        Assert.Equal($"return {kept.GeneratedName}();", lines[lines.FindIndex(line => line.EndsWith("int Go()", StringComparison.Ordinal)) + 2]);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ADefaultAnotherAbstractsTiesWithOnTheDerivedStruct_IsKeptForTheBaseWithTheTiedOnesItCalls()
    {
        var other = new AbstractType("IOther", "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
        var tail = Declare(hold, "Tail", Number());
        var put = Declare(hold, "Put", CloneFragments.Call(tail, receiver: null, 40));
        var rivals = new[] { Declare(other, "Tail", Number()), Declare(other, "Put", Number()) };
        var root = Struct("Root", null, hold);
        _ = Declare(root, "Go", CloneFragments.Call(put, receiver: null, 50));
        var leaf = Struct("Leaf", root, other);
        leaf.Modifiers = leaf.Modifiers with { IsReadonly = true };
        var copies = DefaultMemberDuplication.For(leaf, leaf.MethodsList);
        var kept = Assert.Single(copies, entry => ReferenceEquals(entry.Method, put));
        var called = Assert.Single(copies, entry => ReferenceEquals(entry.Method, tail));

        var lines = Emit(leaf).Split('\n', StringSplitOptions.TrimEntries).ToList();

        Assert.Equal([root], kept.CalledFrom!);
        Assert.DoesNotContain(copies, entry => rivals.Contains(entry.Method));
        Assert.Equal($"return {kept.GeneratedName}();", lines[lines.FindIndex(line => line.EndsWith("int Go()", StringComparison.Ordinal)) + 2]);
        Assert.Equal($"return {called.GeneratedName}();", lines[lines.FindIndex(line => line.EndsWith($"int {kept.GeneratedName}()", StringComparison.Ordinal)) + 2]);
    }

    private (StructType Root, Method Add) Calling()
    {
        var add = Declare(hold, "Add", Number(), null, new Parameter("by", model.Type("Int64")));
        var root = Struct("Root", null, hold);
        _ = Declare(root, "Go", CloneFragments.Call(add, receiver: null, 50, HandBuiltModel.Literal(model.Type("Int64"), 1L)));
        return (root, add);
    }

    private LiteralExpression Number()
    {
        return HandBuiltModel.Literal(model.Type("Int32"), 4L);
    }

    private static Method Declare(MemberType owner, string name, Expression value, MemberModifiers? modifiers = null, params Parameter[] parameters)
    {
        return CloneFragments.Method(owner, name, value.Type, HandBuiltModel.Block(new ReturnStatement(value, value.Type)), modifiers, parameters);
    }

    private string Emit(StructType type)
    {
        var (writer, diagnostics, anyEmitted) = (new CSharpWriter(), new DiagnosticBag(), false);
        TypeEmitter.Emit(type, ConstraintClosureMap.Build(model.Model, diagnostics), model.Model.VariadicUses, writer, diagnostics, ref anyEmitted);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    private static StructType Struct(string name, StructType? baseType, params AbstractType[] abstracts)
    {
        var type = HandBuiltModel.Struct(name);
        type.BaseType = baseType;
        type.BaseAbstractTypes.AddRange(abstracts);
        return type;
    }
}