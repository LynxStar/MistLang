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

// abstract ISource { type Item; Item Echo(Item item) { Item held = item; return held; } }
[Trait("Tier", "2")]
public sealed class RestatedSlotDefaultEmissionTests
{
    private static readonly MistAssembly Assembly = new("Probe", MistAssemblyKind.Self);

    private readonly HandBuiltModel built = new();
    private readonly AbstractType source = new("ISource", "Probe", new Scope(null), null, null) { Assembly = Assembly };

    public RestatedSlotDefaultEmissionTests()
    {
        var item = new TypeSlot("Item", 0, source.Scope, source);
        source.TypeSlotsList.Add(item);
        var given = new Parameter("item", item);
        var held = new LocalVariable("held", item);
        source.MethodsList.Add(new Method("Echo", item, [given], DeclarationFragments.Public)
        {
            DeclaringType = source,
            Scope = source.Scope,
            Body = HandBuiltModel.Block(
                new LocalDeclarationStatement(held, null),
                new ReturnStatement(new LocalReferenceExpression(HandBuiltModel.Node(), held), item)),
        });
    }

    [Theory]
    [InlineData("class", "string", "public string Echo(string item)")]
    [InlineData("struct", "string", "public string Echo(string item)")]
    [InlineData("generic", "T", "public T Echo(T item)")]
    public void ADefaultIsRestatedInTheTypeThatFillsTheSlot(string form, string filler, string signature)
    {
        ConcreteType conformer = form == "struct" ? HandBuiltModel.Struct("Wrd") : HandBuiltModel.Class(form == "generic" ? "Wrd<>" : "Wrd");
        IMistType type = built.Type("String");
        if(form == "generic")
        {
            var own = new TypeParameter("T", 0, conformer.Scope, conformer);
            conformer.TypeParametersList.Add(own);
            type = own;
        }

        Fill(conformer, type);

        var lines = Emit(conformer);

        Assert.Contains(signature, lines);
        Assert.Contains(lines, line => line.StartsWith($"{filler} held", StringComparison.Ordinal));
    }

    [Fact]
    public void AMemberWrittenInTheFillersTypeAnswersTheSlot_SoNothingIsRestated()
    {
        var conformer = HandBuiltModel.Class("Wrd");
        Fill(conformer, built.Type("String"));
        var text = built.Type("String");
        conformer.MethodsList.Add(new Method("Echo", text, [new Parameter("given", text)], DeclarationFragments.Public)
        {
            DeclaringType = conformer,
            Scope = conformer.Scope,
            Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(text, "own"), text)),
        });

        Assert.Equal("public string Echo(string given)", Assert.Single(Emit(conformer), line => line.Contains("Echo(", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(Accessibility.Public, Accessibility.Internal, "internal")]
    [InlineData(Accessibility.Public, Accessibility.Public, "public")]
    [InlineData(Accessibility.Internal, Accessibility.Internal, "public")]
    public void ARestatedDefaultIsNoMoreAccessibleThanTheFillerItsConformerExposes(Accessibility owner, Accessibility filler, string expected)
    {
        var word = new ClassType("Word", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { Accessibility = filler } };
        var conformer = new ClassType("Wrd", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { Accessibility = owner } };
        Fill(conformer, word);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Contains($"{expected} Word Echo(Word item)", Emit(conformer));
    }

    [Fact]
    public void AFillerHiddenFromTheAssemblyIsGrantedToTheDefaultRestatedInIt()
    {
        var self = built.Model.AddSelfAssembly("Hidden");
        var outer = new ClassType("Outer", "Probe", new Scope(null), null, null) { Assembly = self, Modifiers = DeclarationFragments.Public };
        var secret = new ClassType("Secret", "Probe", new Scope(outer.Scope), outer, null) { Assembly = self, Modifiers = new MemberModifiers { Accessibility = Accessibility.Private } };
        var conformer = new ClassType("One", "Probe", new Scope(outer.Scope), outer, null) { Modifiers = DeclarationFragments.Public };
        Fill(conformer, secret);
        conformer.Assembly = self;
        conformer.BaseAbstractTypes.Add(source);
        outer.NestedTypes.AddRange([secret, conformer]);
        var unit = new CompilationUnit { SourcePath = "outer.mist" };
        unit.Types.Add(outer);
        self.CompilationUnits.Add(unit);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.True(UnionSpecialization.GrantsAssemblyAccess(secret));
    }

    private static void Fill(ConcreteType conformer, IMistType filler)
    {
        conformer.Assembly = Assembly;
        conformer.NestedTypes.Add(new TypeAlias("Item", "Probe", conformer.Scope, conformer, null!) { AliasedType = filler });
    }

    private List<string> Emit(ConcreteType conformer)
    {
        conformer.BaseAbstractTypes.Add(source);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        TypeEmitter.EmitTypeBody(conformer, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return [.. writer.ToString().Split('\n').Select(line => line.Trim())];
    }
}