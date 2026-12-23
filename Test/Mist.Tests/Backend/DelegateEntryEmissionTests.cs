using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class DelegateEntryEmissionTests
{
    private readonly HandBuiltModel model = new();

    [Theory]
    [InlineData("")]
    [InlineData("Void")]
    [InlineData("Int32")]
    public void AFunctionValueEntersANamedDelegateThroughItsConstruction(string other)
    {
        Assert.Equal("new Predicate(f.Invoke)", Entering(Local(Function()), Slot(Nominal("Predicate"), other)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Void")]
    public void ANamedDelegateEntersAFunctionThroughItsConstruction(string other)
    {
        Assert.Equal("new System.Func<int, bool>(f.Invoke)", Entering(Local(Nominal("Predicate")), Slot(Function(), other)));
    }

    [Fact]
    public void AFunctionValueEntersTheConstituentThatIsAFunctionAsItIs()
    {
        var slot = model.Interner.GetOrCreateUnionType([Nominal("Predicate"), Function()]);

        Assert.DoesNotContain("new ", Entering(Local(Function()), slot), StringComparison.Ordinal);
    }

    [Fact]
    public void AProjectedDelegateKeepsItsIdentityInTheDelegateItIs()
    {
        var nominal = Nominal("Predicate");
        var projected = new FunctionType([model.Type("Int32")], model.Type("Boolean"), clrDelegateType: nominal);

        Assert.Equal("f", Entering(Local(projected), Slot(nominal, "Void")));
    }

    [Fact]
    public void ACoalescedFunctionValueIsConstructedAsTheDelegateItStandsInFor()
    {
        var nominal = Nominal("Predicate");
        var left = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("p", Slot(nominal, "Void")));

        Assert.Equal("p ?? new Predicate(f.Invoke)",
            Entering(new CoalesceExpression(HandBuiltModel.Node(), left, Local(Function()), nominal), nominal));
    }

    private static LocalReferenceExpression Local(IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("f", type));
    }

    private IMistType Slot(IMistType type, string other)
    {
        return other.Length == 0 ? type : model.Interner.GetOrCreateUnionType([type, model.Type(other)]);
    }

    private FunctionType Function()
    {
        return new FunctionType([model.Type("Int32")], model.Type("Boolean"));
    }

    private ClassType Nominal(string name)
    {
        var type = HandBuiltModel.Class(name);
        type.BaseType = new ClassType("MulticastDelegate", "System", new Scope(null), null, null);
        type.MethodsList.Add(new Method("Invoke", model.Type("Boolean"), [new Parameter("n", model.Type("Int32"))], new MemberModifiers()));
        return type;
    }

    private static string Entering(Expression value, IMistType slot)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.EmitEntering(value, slot, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}