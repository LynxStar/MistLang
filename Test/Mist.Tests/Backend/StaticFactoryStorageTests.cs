using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// Static storage builds a type parameter C# has no constraint for from the factory each closing registers, because it has
/// no hidden factory of its own to read (generic-constraints Requirement 6.5).
/// </summary>
[Trait("Tier", "2")]
public sealed class StaticFactoryStorageTests
{
    private const string Supplied = "MistStaticFactory<System.Func<X, Y>>.Supplied ?? ((__arg0_0) => (Y)System.Activator.CreateInstance(typeof(Y), [__arg0_0])!)";

    private readonly DeclarationFragments source = new();
    private readonly MistAssembly self;
    private readonly ClassType store;
    private readonly ClassType product;
    private readonly TypeParameter input;
    private readonly TypeParameter made;

    public StaticFactoryStorageTests()
    {
        self = source.Built.Model.AddSelfAssembly("probe");
        store = source.Class("Store<,>");
        input = DeclarationFragments.Parameter(store, store.Scope, "X");
        made = DeclarationFragments.Parameter(store, store.Scope, "Y");
        made.ConstraintsList.Add(new ConstructorConstraint([input]));
        product = source.Class("Product");
        product.ConstructorsList.Add(new Constructor("Product", product, [new Parameter("k", Integer)], DeclarationFragments.Public) { DeclaringType = product });
        store.Assembly = product.Assembly = self;
        self.CompilationUnits.Add(new CompilationUnit { SourcePath = "store.mist", Types = { store, product } });
    }

    [Theory]
    [InlineData("field")]
    [InlineData("auto-property")]
    [InlineData("static constructor")]
    [InlineData("computed property")]
    public void StaticStorageBuildsAFactoredParameterFromTheFactoryItsClosingRegisters(string member)
    {
        Declare(member);
        _ = Closed(Integer, product);

        var (body, registry) = Emit([made]);

        Assert.Contains(Supplied, body, StringComparison.Ordinal);
        Assert.DoesNotContain("= __construct_Y_0(", body, StringComparison.Ordinal);
        Assert.Contains("if(type == typeof(System.Func<int, Refusal.Product>))", registry, StringComparison.Ordinal);
        Assert.Contains("(System.Func<int, Refusal.Product>)((__arg0_0) => new Refusal.Product(__arg0_0))", registry, StringComparison.Ordinal);
    }

    [Fact]
    public void AClosingWhoseProductTakesNoSuchInputRegistersNoFactory()
    {
        Declare("field");
        _ = Closed(Integer, product);
        _ = Closed(source.Built.Type("String"), product);

        var (_, registry) = Emit([made]);

        Assert.Contains("typeof(System.Func<int, Refusal.Product>)", registry, StringComparison.Ordinal);
        Assert.DoesNotContain("System.Func<string, Refusal.Product>", registry, StringComparison.Ordinal);
    }

    [Fact]
    public void AParameterCSharpIsGivenAConstraintForKeepsItsOwnConstruction()
    {
        Declare("field");
        _ = Closed(Integer, product);

        var (body, registry) = Emit([]);

        Assert.Contains("Built = Y.__New(", body, StringComparison.Ordinal);
        Assert.Empty(registry);
    }

    [Fact]
    public void TheHolderOfAValueRoutedTypeReadsTheFactoryItIsHanded()
    {
        Declare("field");
        var length = new TypeParameter("N", 2, store.Scope, store) { IsDependent = true, Domain = Integer };
        store.TypeParametersList.Add(length);
        _ = Closed(Integer, product, source.Built.Interner.LiftLiteral(Integer, 3L));
        using var routes = SlotRoutes.Enter([length]);

        var (body, registry) = Emit([made]);

        Assert.Contains("this.Built = __construct_Y_0(", body, StringComparison.Ordinal);
        Assert.Empty(registry);
    }

    private ClassType Integer => source.Built.Type("Int32");

    private ConstructedType Closed(params IMistType[] arguments)
    {
        return source.Built.Interner.GetOrCreateConstructedType(store, arguments);
    }

    private void Declare(string member)
    {
        var modifiers = DeclarationFragments.Public with { IsStatic = true };
        var creation = new NewExpression(HandBuiltModel.Node(), made, [HandBuiltRefinements.Local(input, "seed")], null, [], [input]);

        switch(member)
        {
            case "field":
                store.FieldsList.Add(new Field("Built", made, OwnershipKind.Unrestricted, modifiers) { DeclaringType = store, Initializer = creation });
                break;
            case "auto-property":
                store.PropertiesList.Add(new Property("Built", made, modifiers) { DeclaringType = store, Getter = new PropertyAccessor { IsAuto = true }, Initializer = creation });
                break;
            case "computed property":
                store.PropertiesList.Add(new Property("Built", made, modifiers) { DeclaringType = store, Getter = new PropertyAccessor { ExpressionBody = creation } });
                break;
            default:
                store.ConstructorsList.Add(new Constructor("Store", store, [], modifiers) { DeclaringType = store, Body = HandBuiltModel.Block(HandBuiltRefinements.Evaluate(creation)) });
                break;
        }
    }

    private (string Body, string Registry) Emit(IReadOnlyList<TypeParameter> factored)
    {
        var model = source.Built.Model;
        var diagnostics = new DiagnosticBag();
        var body = new CSharpWriter();
        var registry = new CSharpWriter();
        using var witnesses = ClosingWitnesses.Enter([], factored);
        using var factories = ZeroedFactories.Enter(model);
        TypeEmitter.EmitTypeBody(store, ConstraintClosureMap.Build(model, diagnostics), model.VariadicUses, body, diagnostics);
        ZeroedFactories.Emit(registry);
        Assert.Empty(diagnostics.ToImmutableArray());
        return (body.ToString(), registry.ToString());
    }
}