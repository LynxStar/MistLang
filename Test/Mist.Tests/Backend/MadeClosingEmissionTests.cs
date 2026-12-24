using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class MadeClosingEmissionTests : IDisposable
{
    private readonly HandBuiltSlots slots = new();
    private readonly CompilationUnit unit = new() { SourcePath = "probe.mist" };
    private readonly ClassType box;
    private readonly ClassType shelf;
    private readonly ClassType parent;

    public MadeClosingEmissionTests()
    {
        UnknownClosings.Reset();
        slots.Refinements.Built.Model.AddSelfAssembly("Probe").CompilationUnits.Add(unit);
        box = Generic("Box<>");
        shelf = Generic("Shelf<>");
        parent = Generic("Base<>");
    }

    public void Dispose()
    {
        UnknownClosings.Reset();
    }

    [Theory]
    [InlineData("view", "MistǀUnknownClosing.Made(new Probe.Shelf<dynamic>(), typeof(Probe.Shelf<Probe.Box<object>>))")]
    [InlineData("unknown", "new Probe.Shelf<object>()")]
    [InlineData("known", "new Probe.Shelf<int>()")]
    public void ACreationRecordsTheClosingItsCSharpClassDoesNotName(string closing, string emitted)
    {
        Tests(slots.Closed(shelf, parent.TypeParametersList[0]));

        Assert.Equal(emitted, Emit(shelf, Named(closing)));
    }

    [Theory]
    [InlineData("the class over a parameter", true)]
    [InlineData("the class over a view", true)]
    [InlineData("a pair holding the class", true)]
    [InlineData("a base of the class", true)]
    [InlineData("the class over a number", false)]
    [InlineData("another class", false)]
    [InlineData("nothing", false)]
    public void ACreationRecordsItsClosingOnlyWhereTheProgramTestsForOne(string tested, bool recorded)
    {
        var element = parent.TypeParametersList[0];
        var made = shelf;

        if(tested == "a base of the class")
        {
            made = Generic("Deep<>");
            made.BaseType = slots.Closed(shelf, made.TypeParametersList[0]);
        }

        Tests(tested switch
        {
            "the class over a view" => slots.Closed(shelf, Named("view")),
            "a pair holding the class" => new TupleType([slots.Closed(shelf, element), slots.Int]),
            "the class over a number" => slots.Closed(shelf, slots.Int),
            "another class" => slots.Closed(box, element),
            "nothing" => slots.Int,
            _ => slots.Closed(shelf, element),
        });

        Assert.Equal(recorded, Emit(made, Named("view")).Contains(".Made(", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheTestAsksTheRecordOnlyWhereACreationKeepsOne(bool recorded)
    {
        Tests(slots.Closed(shelf, parent.TypeParametersList[0]));
        _ = Emit(shelf, Named(recorded ? "view" : "unknown"));
        _ = UnknownClosings.Test(slots.Closed(shelf, Named("view")), "o");
        var writer = new CSharpWriter();
        UnknownClosings.Emit(writer);

        Assert.Equal(recorded, writer.ToString().Contains("made.TryGetValue(value, out var recorded) ? recorded : value?.GetType()", StringComparison.Ordinal));
        Assert.Equal(recorded, writer.ToString().Contains("T Made<T>(", StringComparison.Ordinal));
    }

    private IMistType Named(string closing)
    {
        return closing switch
        {
            "view" => slots.Closed(box, UnknownType.Instance),
            "unknown" => UnknownType.Instance,
            _ => slots.Int,
        };
    }

    private void Tests(IMistType tested)
    {
        var test = new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(UnknownType.Instance, "o"), PatternFragments.Test(tested), slots.Int);
        parent.MethodsList.Add(new Method("Go", slots.Int, [], default) { DeclaringType = parent, Body = HandBuiltModel.Block(HandBuiltRefinements.Evaluate(test)) });
    }

    private string Emit(ClassType made, IMistType argument)
    {
        using var closings = MadeClosings.Enter(slots.Refinements.Built.Model);
        using var copy = TypeNameEmitter.Substituting(TypeSubstitution.Empty.With(parent.TypeParametersList[0], argument));
        var diagnostics = new DiagnosticBag();
        var emitted = BodyEmitter.Render(
            new NewExpression(HandBuiltModel.Node(), slots.Closed(made, parent.TypeParametersList[0]), [], constructor: null, [], parameterTypes: null), diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return emitted;
    }

    private ClassType Generic(string name)
    {
        var type = HandBuiltModel.Class(name);
        type.TypeParametersList.Add(new TypeParameter("T", 0, type.Scope, type));
        unit.Types.Add(type);
        _ = slots.Refinements.Built.Model.RegisterType(type);
        return type;
    }
}