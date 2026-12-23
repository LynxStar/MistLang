using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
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

namespace Mist.Tests.Backend;

// abstract ISource { type Item; }   class Words : ISource { type Item = string; }
[Trait("Tier", "2")]
public sealed class SlotOptionalTests
{
    private readonly HandBuiltModel built = new();
    private readonly AbstractType source;
    private readonly TypeSlot item;
    private readonly CompilationUnit unit = new() { SourcePath = "probe.mist" };
    private readonly MistAssembly self;

    public SlotOptionalTests()
    {
        self = built.Model.AddSelfAssembly("Probe");
        self.CompilationUnits.Add(unit);
        source = Declare(new AbstractType("ISource", "Probe", new Scope(null), null, null));
        item = new TypeSlot("Item", 0, source.Scope, source);
        source.TypeSlotsList.Add(item);
    }

    [Theory]
    [InlineData("default(Item)!", "Probe.ISource<string>", "Item")]
    [InlineData("default(Item)!", "Probe.ISource<string>", "Item", "String")]
    [InlineData("default(Itemλoptional)!", "Probe.ISource<string, string?>", "Itemλoptional", "Point")]
    [InlineData("default(Itemλoptional)!", "Probe.ISource<string, string?>", "Itemλoptional", "String", "Point")]
    public void AnOptionalOfASlot_HasItsOwnParameterOnlyWhereAFillerIsNoReference(string empty, string closed, string spelled, params string[] fillers)
    {
        var optional = Optional(item);
        foreach(var filler in fillers)
        {
            _ = Filling(filler, filler == "Point" ? HandBuiltModel.Struct(filler) : built.Type(filler));
        }

        var words = Filling("Words", built.Type("String"));
        using var scope = SlotOptionals.Enter(built.Model);

        Assert.Equal(empty, SlotOptionals.Empty(optional));
        Assert.Equal(spelled, TypeNameEmitter.Emit(optional).TrimEnd('?'));
        Assert.Equal(closed, TypeNameEmitter.Emit(SlotLift.Base(source, words)!));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFillerThatIsAnUnconstrainedParameterOrAnOptional_IsNoReference(bool open)
    {
        var optional = Optional(item);
        _ = Filling("Words", open ? new TypeParameter("T", 0, new Scope(null), null) : Optional(built.Type("String")));

        using var scope = SlotOptionals.Enter(built.Model);

        Assert.Equal("default(Itemλoptional)!", SlotOptionals.Empty(optional));
    }

    [Theory]
    [InlineData(TypeParameterConstraintKind.Class)]
    [InlineData(TypeParameterConstraintKind.Struct)]
    public void AnOptionalCSharpCanSpell_KeepsNull(TypeParameterConstraintKind kind)
    {
        item.ConstraintsList.Add(new KeywordConstraint(kind));
        var optional = Optional(item);
        _ = Filling("Points", HandBuiltModel.Struct("Point"));

        using var scope = SlotOptionals.Enter(built.Model);

        Assert.Null(SlotOptionals.Lifted(item));
        Assert.Equal("null", SlotOptionals.Empty(optional));
        Assert.Equal("null", SlotOptionals.Empty(Optional(built.Type("String"))));
    }

    [Theory]
    [InlineData("String", false)]
    [InlineData("Point", true)]
    public void ADefaultThatNamesTheOptional_IsStatedByEachConformerWhereTheParameterIsLifted(string filler, bool closes)
    {
        var optional = Optional(item);
        var named = Default("Maybe", optional);
        var other = Default("Tag", item);
        var words = Filling("Words", filler == "Point" ? HandBuiltModel.Struct(filler) : built.Type(filler));

        using var scope = SlotOptionals.Enter(built.Model);

        Assert.Equal((closes, false), (SlotOptionals.Closes(named), SlotOptionals.Closes(other)));
        Assert.Equal(closes, Emit(source).Contains("Itemλoptional Maybe();", StringComparer.Ordinal));
        Assert.Contains($"public {(closes ? "Point" : "string")}? Maybe()", Emit(words));
    }

    [Fact]
    public void AStructThatConformsThroughAWithBlock_RunsADefaultThatNamesTheOptionalOnItself()
    {
        var named = Default("Maybe", Optional(item));
        var tag = Default("Tag", item);
        var raw = Declare(HandBuiltModel.Struct("Raw"));
        Fill(raw, HandBuiltModel.Struct("Point"));
        var step = DeclarationFragments.Method(source, "Step", built.Type("Boolean"));
        var mapping = new MethodMapping(DeclarationFragments.Method(raw, "Move", built.Type("Boolean")), step, source);
        raw.ConformancesList.Add(new ConformanceDeclaration(raw, source, "Probe", [mapping], [], HandBuiltModel.Node()));

        using var scope = SlotOptionals.Enter(built.Model);
        var restated = Assert.Single(DefaultMemberDuplication.For(raw, raw.MethodsList));

        Assert.Same(named, restated.Method);
        Assert.NotSame(tag, restated.Method);
        Assert.Equal((false, true), (restated.Explicit, restated.AnswersClosing));
        Assert.Contains($"Point? Probe.ISource<Point, Point?>.Maybe() => this.{restated.GeneratedName}();", Emit(raw));
        using var body = QualifiedCall.Restating(raw, named, restated.Path);
        Assert.Null(QualifiedCall.Through(raw, step));
        Assert.Equal(InheritedDefaultBridges.Relay(raw, mapping)!, QualifiedCall.Name(raw, step));
    }

    [Theory]
    [InlineData("String", false)]
    [InlineData("Point", true)]
    public void AGenericThatHoldsTheOptionalOfItsParametersSlot_IsEmittedPerClosingWhereAFillerIsNoReference(string filler, bool expected)
    {
        var method = Generic();
        _ = Optional(new AssociatedType(method.TypeParametersList[0], item, source, []));
        _ = Filling("Words", filler == "Point" ? HandBuiltModel.Struct(filler) : built.Type(filler));

        using var scope = SlotOptionals.Enter(built.Model);
        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Equal(expected, UnionSpecialization.Specializes(method));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheParameterIsWithdrawnOnlyWhereNothingReadsTheEmptyOptional(bool empty)
    {
        var body = HandBuiltModel.Block();
        var method = Generic(body);
        var optional = Optional(new AssociatedType(method.TypeParametersList[0], item, source, []));
        if(empty)
        {
            body.Statements = [new ExpressionStatement(new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, optional))];
        }

        _ = Optional(item);
        _ = Filling("Points", HandBuiltModel.Struct("Point"));

        using var scope = SlotOptionals.Enter(built.Model);

        Assert.Equal(!empty, SlotOptionals.Withdraw(built.Model));
        Assert.Equal(empty, SlotOptionals.Lifted(item) is not null);
        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());
        Assert.Equal(empty, UnionSpecialization.Specializes(method));
    }

    private UnionType Optional(IMistType type)
    {
        return (UnionType)built.Interner.GetOrCreateUnionType([type, built.Type("Void")]);
    }

    private Method Default(string name, IMistType returns)
    {
        return QualifiedFixture.Default(source, name, returns);
    }

    private Method Generic(Block? body = null)
    {
        var helpers = Declare(HandBuiltModel.Class("Helpers"));
        var method = new Method("Use", built.Type("Void"), [], DeclarationFragments.Public) { DeclaringType = helpers, Body = body };
        var parameter = new TypeParameter("T", 0, helpers.Scope, null) { DeclaringMethod = method };
        parameter.ConstraintsList.Add(new TypeConstraint(source));
        method.TypeParametersList.Add(parameter);
        helpers.MethodsList.Add(method);
        return method;
    }

    private ClassType Filling(string name, IMistType filler)
    {
        var conformer = Declare(HandBuiltModel.Class($"{name}Source"));
        conformer.BaseAbstractTypes.Add(source);
        Fill(conformer, filler);
        return conformer;
    }

    private static void Fill(ConcreteType conformer, IMistType filler)
    {
        conformer.NestedTypes.Add(new TypeAlias("Item", "Probe", conformer.Scope, conformer, null!) { AliasedType = filler });
    }

    private T Declare<T>(T type) where T : MemberType
    {
        type.Assembly = self;
        unit.Types.Add(type);
        _ = built.Model.RegisterType(type);
        return type;
    }

    private static List<string> Emit(MemberType type)
    {
        var writer = new CSharpWriter();
        TypeEmitter.EmitTypeBody(type, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, new DiagnosticBag());
        return [.. writer.ToString().Split('\n').Select(line => line.Trim())];
    }
}