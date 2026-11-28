using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// The C# that carries out the lifetime plan's hand-offs and endings: a member that hands <c>this</c> on releases it only
/// where it still holds it, a whole-<c>this</c> store ends what its slots held, a conversion releases what it takes owned,
/// a constructor's first store of a task field ends nothing, a value with no statement of its own releases the linear value
/// it reads, and a with over a relevant value of a type parameter releases it at the with's end and again at the holder's.
/// </summary>
[Trait("Tier", "2")]
public sealed class HeldValueEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(ThisTier.Owned, false, 0, 0)]
    [InlineData(ThisTier.Owned, true, 1, 1)]
    [InlineData(ThisTier.Borrowed, false, 0, 1)]
    public void ABareCallOfASiblingThatTakesThisOwnedHandsThisOnInTheEmittedBody(ThisTier sibling, bool branch, int handed, int drops)
    {
        var spend = new Method("Spend", f.Void, [], default) { DeclaringType = f.Token, DeclaredThisTier = sibling, Body = HandBuiltModel.Block(), DeclarationNode = HandBuiltModel.Node() };
        f.Token.MethodsList.Add(spend);
        Statement called = Run(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), spend), [], f.Void, spend, []));

        var emitted = EmittedMethod(Member(branch ? f.If(HandBuiltModel.Block(called)) : called), f.Token);

        Assert.Equal(handed, Count(emitted, "MistOwnership.Handed(this, ref "));
        Assert.Equal(handed, Count(emitted, ").Spend()"));
        Assert.Equal(drops, Count(emitted, "this.Drop();"));
    }

    [Theory]
    [InlineData("moves this", true, 1)]
    [InlineData("moves this", false, 1)]
    [InlineData("reads this", true, 0)]
    public void ALocalFunctionThatMovesThisHandsItOnInTheEmittedBody(string shape, bool branch, int handed)
    {
        var self = new ThisExpression(HandBuiltModel.Node(), f.Token);
        var inside = Run(f.Call(shape == "moves this" ? f.Take : f.Peek, self));
        var function = new Method("K", f.Void, [], default) { Body = HandBuiltModel.Block(inside), DeclarationNode = HandBuiltModel.Node() };
        Statement called = Run(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), function), [], f.Void, function, []));

        var emitted = EmittedMethod(Member(new LocalFunctionStatement(function, []), branch ? f.If(HandBuiltModel.Block(called)) : called), f.Token);

        Assert.Equal(handed, Count(emitted, "MistOwnership.Handed(this, ref "));
        Assert.Equal(1, Count(emitted, "this.Drop();"));
    }

    [Theory]
    [InlineData("a relevant struct slot stored first", 1, 0)]
    [InlineData("a relevant struct slot stored nowhere first", 0, 0)]
    [InlineData("a class slot stored first", 1, 1)]
    public void AWholeStoreEndsEachSlotItOverwrites(string shape, int ended, int guarded)
    {
        IMistType held = shape.StartsWith("a class", StringComparison.Ordinal) ? f.Token : f.RelevantStruct("Mark");
        var box = HandBuiltModel.Struct("SBox");
        box.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        var slot = new Field("F", held, OwnershipKind.Unrestricted, default) { DeclaringType = box };
        box.FieldsList.Add(slot);
        var whole = new AssignmentExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), box), new NewExpression(HandBuiltModel.Node(), box, [], null, [], []), box);
        var made = held is StructType mark ? f.New(1, mark) : f.New(1);
        Statement[] body = shape.Contains("nowhere", StringComparison.Ordinal) ? [Run(whole)] : [Run(Store(slot, made)), Run(whole)];
        var constructor = new Constructor("SBox", box, [], default) { DeclaringType = box, Body = HandBuiltModel.Block(body), DeclarationNode = HandBuiltModel.Node() };
        box.ConstructorsList.Add(constructor);

        var emitted = EmittedMethod(constructor, box);

        Assert.Equal(ended, Count(emitted, ".F.Drop();"));
        Assert.Equal(guarded, Count(emitted, ".F is not null)"));
    }

    [Theory]
    [InlineData(OwnershipKind.Owned, false, 1)]
    [InlineData(OwnershipKind.Owned, true, 1)]
    [InlineData(OwnershipKind.Frozen, false, 0)]
    public void AConversionReleasesTheOperandItTakesOwnedAtItsExit(OwnershipKind tier, bool isImplicit, int drops)
    {
        var conversion = new CastOperator(f.Int32, Tiered("t", f.Token, tier), isImplicit, new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Sink,
            Body = HandBuiltModel.Block(Return(HandBuiltModel.Literal(f.Int32, 1))),
            DeclarationNode = HandBuiltModel.Node(),
        };
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();

        CastOperatorEmitter.Emit(conversion, writer, new DiagnosticBag());

        Assert.Equal(drops, Count(writer.ToString(), "t.Drop();"));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    public void AConstructorsFirstStoreOfATaskFieldEndsNothing(int stores, int ended)
    {
        var definition = ((ConstructedType)f.ValueTask).Definition;
        var task = f.Model.Interner.GetOrCreateConstructedType(definition, [f.Token]);
        var holder = HandBuiltModel.Class("Holder");
        holder.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        var pending = new Field("V", task, OwnershipKind.Unrestricted, default) { DeclaringType = holder };
        holder.FieldsList.Add(pending);
        var produce = f.Producing(task);
        Statement[] body = [.. Enumerable.Range(0, stores).Select(_ => (Statement)Run(new AssignmentExpression(
            HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), holder), "V", task, member: new FieldResult(pending, holder, [])), f.Call(produce), task)))];
        var constructor = new Constructor("Holder", holder, [], default) { DeclaringType = holder, Body = HandBuiltModel.Block(body), DeclarationNode = HandBuiltModel.Node() };
        holder.ConstructorsList.Add(constructor);

        var emitted = EmittedMethod(constructor, holder);

        Assert.Equal(ended, Count(emitted, ".GetResult() is { } "));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void AnExtensionBlockGetterThatReadsAFreshLinearValueReleasesIt(bool reads, int drops)
    {
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null) { CarrierName = "BoxExtensions", ResolvedReceiverType = f.Box };
        block.PropertiesList.Add(new Property("Fresh", f.Int32, default) { Getter = new PropertyAccessor { ExpressionBody = reads ? Read() : HandBuiltModel.Literal(f.Int32, 1) } });
        var writer = new CSharpWriter();
        var any = false;
        BodyEmitter.ResetTemporaries();

        ExtensionBlockEmitter.Emit(block, writer, new DiagnosticBag(), ref any);

        Assert.Equal(drops, Count(writer.ToString(), ".Drop();"));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void AChainedArgumentThatReadsAFreshLinearValueReleasesIt(bool reads, int drops)
    {
        var baseType = HandBuiltModel.Class("Base");
        var derived = HandBuiltModel.Class("Derived", baseType);
        var chained = new Constructor("Base", baseType, [new Parameter("n", f.Int32)], default) { DeclaringType = baseType };
        baseType.ConstructorsList.Add(chained);
        var source = new Constructor("Derived", derived, [], default)
        {
            DeclaringType = derived,
            ChainKind = ConstructorChainKind.Base,
            ChainedConstructor = chained,
            ChainParameterTypes = [f.Int32],
            Body = HandBuiltModel.Block(),
            DeclarationNode = HandBuiltModel.Node(),
        };
        source.ChainArgumentsList.Add(reads ? Read() : HandBuiltModel.Literal(f.Int32, 1));
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();

        ConstructorEmitter.Emit(source, derived, writer, new DiagnosticBag());

        Assert.Equal(drops, Count(writer.ToString(), ".Drop();"));
    }

    [Theory]
    [InlineData(TypeParameterConstraintKind.Relevant, 2)]
    [InlineData(TypeParameterConstraintKind.Linear, 1)]
    public void AWithOverARelevantTypeParameterReleasesItAtItsEndAndAgainAtTheHolders(TypeParameterConstraintKind constraint, int releases)
    {
        var item = new TypeParameter("X", 0, new Scope(null), null);
        item.ConstraintsList.Add(new KeywordConstraint(constraint));
        var x = new Parameter("x", item);
        var function = f.Function("RW", HandBuiltModel.Block(With(Ref(x), HandBuiltModel.Block())), x);

        var emitted = EmittedMethod(function, f.Sink);

        Assert.Equal(releases, Count(emitted, "MistOwnership.Released("));
    }

    private Method Member(params Statement[] body)
    {
        var go = new Method("Go", f.Void, [], default) { DeclaringType = f.Token, DeclaredThisTier = ThisTier.Owned, Body = HandBuiltModel.Block(body), DeclarationNode = HandBuiltModel.Node() };
        f.Token.MethodsList.Add(go);
        return go;
    }

    private MemberAccessExpression Read()
    {
        var id = new Field("Id", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = f.Token };
        return new MemberAccessExpression(HandBuiltModel.Node(), f.New(1), "Id", f.Int32, member: new FieldResult(id, f.Token, []));
    }

    private static int Count(string emitted, string part)
    {
        return emitted.Split(part).Length - 1;
    }
}