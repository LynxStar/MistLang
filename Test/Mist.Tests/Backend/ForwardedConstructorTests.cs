using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A type parameter that fills <c>Y : new(X)</c> meets it whenever its own constraint closes to the same signature
/// (generic-constraints Requirement 5.8), though C# sees one interface for each way the constraint is written.
/// </summary>
public sealed class ForwardedConstructorTests
{
    private readonly DeclarationFragments source = new();
    private readonly ClassType maker;
    private readonly TypeParameter input;
    private readonly TypeParameter made;

    public ForwardedConstructorTests()
    {
        maker = source.Class("Maker<,>");
        input = DeclarationFragments.Parameter(maker, maker.Scope, "X");
        made = Constrain(DeclarationFragments.Parameter(maker, maker.Scope, "Y"), input);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("new(int) for new(X) at int", true)]
    [InlineData("new(W) for new(X) at W", false)]
    [InlineData("new(W), new(int) for new(X) at int", true)]
    [InlineData("new(int) for new(int)", false)]
    public void AParameterIsBuiltThroughItsFactoryOnlyWhereTheTwoConstraintsAreDifferentInterfaces(string filled, bool found)
    {
        var width = Parameter("W");
        var offered = Parameter("Z");
        foreach(var written in filled[..filled.IndexOf(" for", StringComparison.Ordinal)].Split(", "))
        {
            _ = Constrain(offered, written == "new(W)" ? width : Integer);
        }

        if(filled.EndsWith("for new(int)", StringComparison.Ordinal))
        {
            made.ConstraintsList.Clear();
            _ = Constrain(made, Integer);
        }

        IReadOnlyList<IMistType> arguments = [filled.EndsWith("at W", StringComparison.Ordinal) ? width : Integer, offered];

        Assert.Equal(found ? [made] : [], ForwardedConstructors.Of([(maker, arguments)], []));
        Assert.Equal(found ? [made] : [], ForwardedConstructors.Of([], [new TypeArgumentClosing(
            made, offered, HandBuiltModel.Node(), TypeSubstitution.ForParameters([input, made], arguments))]));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("new(int)", true)]
    [InlineData("new(Q)", false)]
    public void ASlotIsBuiltThroughItsFactoryOnlyWhereTheParameterThatFillsItPromisesAnotherInterface(string offers, bool found)
    {
        var makes = source.Abstract("IMakes<>");
        var written = DeclarationFragments.Parameter(makes, makes.Scope, "Z");
        var slot = new TypeSlot("Item", 0, makes.Scope, makes);
        _ = Constrain(slot, written);
        IMistType closed = offers == "new(Q)" ? Parameter("Q") : Integer;
        var closing = TypeSubstitution.ForParameters([written], [closed]);
        var fill = new SlotFill(slot, Constrain(Parameter("R"), closed), type => closing.Apply(type, interner: null), HandBuiltModel.Node());

        Assert.Equal(found ? [slot] : [], ForwardedConstructors.Of([], [], [fill]));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ASlotThatAFactoredParameterFillsIsFactoredToo()
    {
        var slot = Constrain(new TypeSlot("Item", 0, new Scope(null), null), Integer);
        var offered = Constrain(Parameter("R"), Integer);
        var fill = new SlotFill((TypeSlot)slot, offered, type => type, HandBuiltModel.Node());

        Assert.Contains(slot, ClosingWitnesses.Factored([], [], new HashSet<TypeParameter>(), [offered], [fill]));
        Assert.Empty(ClosingWitnesses.Factored([], [], new HashSet<TypeParameter>(), [], [fill]));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AParameterThatAFactoredOneFillsIsFactoredToo()
    {
        var offered = Constrain(Parameter("Z"), Integer);
        var outer = source.Class("Outer<,>");
        var passed = DeclarationFragments.Parameter(outer, outer.Scope, "X");
        var forwarding = Constrain(DeclarationFragments.Parameter(outer, outer.Scope, "Y"), passed);

        var found = ForwardedConstructors.Of([(maker, [passed, forwarding]), (outer, [Integer, offered])], []);

        Assert.Equal(new HashSet<TypeParameter> { made, forwarding }, found);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false)]
    [InlineData(true)]
    public void AForwardedParameterPassesTheFactoryItWasGiven(bool closedByTheReceiver)
    {
        var width = Parameter("W");
        var offered = Constrain(Parameter("Z"), width);

        var arguments = closedByTheReceiver
            ? ConstructorWitnesses.Arguments([made], [offered], enclosing: TypeSubstitution.ForParameters([input], [width]))
            : ConstructorWitnesses.Arguments([input, made], [width, offered]);

        Assert.Equal(["__construct_Z_0"], arguments);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnAbstractReadsTheFactoryOfAForwardedParameterFromItsConformer()
    {
        var self = source.Built.Model.AddSelfAssembly("probe");
        var makes = source.Abstract("IMakes<,>");
        var taken = DeclarationFragments.Parameter(makes, makes.Scope, "X");
        _ = Constrain(DeclarationFragments.Parameter(makes, makes.Scope, "Y"), taken);
        var conformer = source.Class("Gives<>");
        var offered = Constrain(DeclarationFragments.Parameter(conformer, conformer.Scope, "Z"), Integer);
        conformer.BaseAbstractTypes.Add(source.Built.Interner.GetOrCreateConstructedType(makes, [Integer, offered]));
        var unit = new CompilationUnit { SourcePath = "gives.mist" };
        unit.Types.AddRange([makes, conformer]);
        self.CompilationUnits.Add(unit);
        makes.Assembly = conformer.Assembly = self;

        Assert.Contains("System.Func<X, Y> __construct_Y_0 { get; }", Emit(makes));
        Assert.Contains("System.Func<int, Z> Refusal.IMakes<int, Z>.__construct_Y_0 => __construct_Z_0;", Emit(conformer));
    }

    private ClassType Integer => source.Built.Type("Int32");

    private List<string> Emit(MemberType type)
    {
        var model = source.Built.Model;
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        using var witnesses = ClosingWitnesses.Enter(model, diagnostics);
        TypeEmitter.EmitTypeBody(type, ConstraintClosureMap.Build(model, diagnostics), model.VariadicUses, writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return [.. writer.ToString().Split('\n').Select(line => line.Trim())];
    }

    private static TypeParameter Parameter(string name)
    {
        return new TypeParameter(name, 0, new Scope(null), null);
    }

    private static TypeParameter Constrain(TypeParameter parameter, IMistType taken)
    {
        parameter.ConstraintsList.Add(new ConstructorConstraint([taken]));
        return parameter;
    }
}