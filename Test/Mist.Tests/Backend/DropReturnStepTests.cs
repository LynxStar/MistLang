using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// An automatic cleanup accounts for its receiver and its immediate return (exceptions 6.9 to 6.11): each type whose
/// <c>Drop</c> hands something back ends it in a step of its own, so no release depends on how long the chain behind it is.
/// </summary>
public sealed class DropReturnStepTests
{
    private readonly LifetimeFragments f = new();

    public DropReturnStepTests()
    {
        BodyEmitter.ResetTemporaries();
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(3)]
    [InlineData(11)]
    public void EveryLinkOfAChainEndsTheOneItReturns(int length)
    {
        var links = Enumerable.Range(0, length).Select(index => Linear($"Link{index}")).ToList();
        for(var index = 0; index < length; index++)
        {
            _ = Dropping(links[index], index + 1 < length ? links[index + 1] : f.Void);
        }

        Assert.Equal("(first.Drop()).ǀdropReturned()", DropInsertion.DropChain("first", links[0]));
        Assert.All(links.SkipLast(2), link => Assert.Equal("internal void ǀdropReturned() { (this.Drop()).ǀdropReturned(); }", Step(link)));
        Assert.Equal("internal void ǀdropReturned() { (this.Drop()).Drop(); }", Step(links[^2]));
        Assert.False(DropInsertion.EmitsReturnStep(links[^1]));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ATypeItsOwnDropReturnsEndsThroughItsStep()
    {
        var count = Linear("Count");
        _ = Dropping(count, f.Optional(count));
        var node = Linear("Node");
        _ = Dropping(node, ArrayOf(node));

        Assert.Equal("(c.Drop())?.ǀdropReturned()", DropInsertion.DropChain("c", count));
        Assert.Equal("internal void ǀdropReturned() { (this.Drop())?.ǀdropReturned(); }", Step(count));
        Assert.Equal("MistOwnership.EndedEach((n.Drop()), __e1 => { __e1.ǀdropReturned(); })", DropInsertion.DropChain("n", node));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(TypeParameterConstraintKind.Linear, "MistOwnership.Released((this.Drop()))")]
    [InlineData(TypeParameterConstraintKind.Owned, "MistOwnership.Released((this.Drop()))")]
    [InlineData(null, "this.Drop()")]
    public void AnOpenReturnIsEndedAsItsConstraintsAllow(TypeParameterConstraintKind? constraint, string step)
    {
        var (box, item) = Generic("Box");
        if(constraint is { } kind)
        {
            item.ConstraintsList.Add(new KeywordConstraint(kind));
        }

        _ = Dropping(box, item);

        Assert.Equal($"internal void ǀdropReturned() {{ {step}; }}", Step(box));
        Assert.Equal("(b.Drop()).Drop()", DropInsertion.DropChain("b", new ConstructedType(box, [f.Token])));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AReturnedGenericIsClosedOverItsReceiversArguments()
    {
        var (box, item) = Generic("Box");
        _ = Dropping(box, item);
        var (crate, held) = Generic("Crate");
        _ = Dropping(crate, new ConstructedType(box, [held]));

        Assert.Equal("((c.Drop()).Drop()).Drop()", DropInsertion.DropChain("c", new ConstructedType(crate, [f.Token])));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, "(await s.Drop()).ǀdropReturned().GetAwaiter().GetResult();")]
    [InlineData(false, "(s.Drop().GetAwaiter().GetResult()).ǀdropReturned().GetAwaiter().GetResult();")]
    public void TheStepOfAnAsyncDropAwaitsItAndIsCompletedByItsCaller(bool awaits, string expected)
    {
        var inner = Dropping(Linear("Inner"), f.TaskOf(f.Shared));
        var outer = Dropping(Linear("Outer"), f.TaskOf(inner));

        Assert.Equal(expected, DropInsertion.EndChain("s", outer, blocking: false, awaitsDrop: awaits));
        Assert.Equal("internal async System.Threading.Tasks.Task ǀdropReturned() { (await this.Drop()).Drop(); }", Step(inner));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AClrTypeHasNoStepAndEndsWhereItsTypesRepeat()
    {
        var first = Linear("First");
        var second = Linear("Second");
        _ = Dropping(first, second, isClr: true);
        _ = Dropping(second, first, isClr: true);

        Assert.False(DropInsertion.EmitsReturnStep(first));
        Assert.Equal("((x.Drop()).Drop()).Drop()", DropInsertion.DropChain("x", first));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("class", true, false)]
    [InlineData("struct", true, true)]
    public void AClassInheritsTheStepAStructRepeats(string kind, bool onTheBase, bool onTheDerived)
    {
        ConcreteType parent = kind == "struct" ? HandBuiltModel.Struct("Parent") : HandBuiltModel.Class("Parent");
        ConcreteType child = kind == "struct" ? HandBuiltModel.Struct("Child") : HandBuiltModel.Class("Child");
        parent.Modifiers = child.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        child.BaseType = parent;
        _ = Dropping(parent, f.Token);

        Assert.Equal([onTheBase, onTheDerived], new[] { parent, child }.Select(type => Body(type).Contains("void ǀdropReturned()", StringComparison.Ordinal)));
        Assert.True(DropInsertion.HasReturnStep(child));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AReleaseChosenAtRunTimePrefersTheStep()
    {
        var writer = new CSharpWriter();
        LifetimeLowering.Emit(writer);

        Assert.Contains("(type?.GetMethod(\"ǀdropReturned\", flags, System.Type.EmptyTypes) ?? type?.GetMethod(\"Drop\", flags, System.Type.EmptyTypes))",
            writer.ToString(), StringComparison.Ordinal);
    }

    private string Body(MemberType type)
    {
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        using(CloneDemand.Enter(f.Model.Model))
        {
            TypeEmitter.EmitTypeBody(type, ConstraintClosureMap.Build(f.Model.Model, diagnostics), f.Model.Model.VariadicUses, writer, diagnostics);
        }

        return writer.ToString();
    }

    private static string Step(MemberType type)
    {
        Assert.True(DropInsertion.EmitsReturnStep(type));
        var writer = new CSharpWriter();
        DropEmitter.EmitReturnStep(type, writer);
        return string.Join(' ', writer.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private ConstructedType ArrayOf(IMistType element)
    {
        return new ConstructedType(f.Model.Type("Array<,>"), [element, new LiftedType(f.Int32, 2L)]);
    }

    private static ClassType Linear(string name)
    {
        var type = HandBuiltModel.Class(name);
        type.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        return type;
    }

    private static (ClassType Type, TypeParameter Item) Generic(string name)
    {
        var type = Linear(name);
        var item = new TypeParameter("T", 0, new Scope(null), type);
        type.TypeParametersList.Add(item);
        return (type, item);
    }

    private static T Dropping<T>(T type, IMistType returned, bool isClr = false)
        where T : ConcreteType
    {
        type.MethodsList.Add(new Method("Drop", returned, [], new MemberModifiers { IsClrProjected = isClr }) { DeclaringType = type });
        return type;
    }
}