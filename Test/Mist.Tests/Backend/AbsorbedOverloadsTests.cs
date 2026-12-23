using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A body a derived struct absorbs keeps the overload its base bound (specs/struct-inheritance, introduction: struct
/// inheritance has no method overriding), so that overload takes a name C# has nothing to choose among.
/// </summary>
[Trait("Tier", "1")]
public sealed class AbsorbedOverloadsTests
{
    private readonly HandBuiltModel model = new();

    [Theory]
    [InlineData("implicit")]
    [InlineData("this")]
    [InlineData("group")]
    [InlineData("static")]
    public void AnOverloadABaseBodyCalls_IsChosenAgainWhereTheDerivedStructDeclaresAnother(string form)
    {
        var root = Struct("Root");
        var chosen = Declare(root, "Add", form == "static", "Int64");
        Call(root, chosen, form);
        var kid = Struct("Kid", root);
        _ = Declare(kid, "Add", isStatic: false, "Int32");

        Assert.Same(chosen, Assert.Single(AbsorbedOverloads.Rechosen(kid)));
        Assert.Same(chosen, Assert.Single(AbsorbedOverloads.Rechosen(Struct("Low", kid))));
        using var names = OverloadNames.Enter([], [root, kid]);
        Assert.Equal("Add\u01C0long", OverloadNames.Of(chosen));
        Assert.Null(OverloadNames.Of(kid.MethodsList[0]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnOverloadOfOneParameter_RivalsACallOfTwoArgumentsOnlyWhereItTakesParams(bool flattened)
    {
        var root = Struct("Root");
        var chosen = Declare(root, "Add", isStatic: false, "Int64", "Int64");
        Call(root, chosen, "implicit");
        var kid = Struct("Kid", root);
        Declare(kid, "Add", isStatic: false, "Int32").ParametersList[0].IsFlattened = flattened;

        Assert.Equal(flattened ? [chosen] : [], AbsorbedOverloads.Rechosen(kid));
    }

    [Theory]
    [InlineData("uncalled")]
    [InlineData("otherName")]
    [InlineData("otherCount")]
    [InlineData("nearerBody")]
    [InlineData("qualified")]
    public void AnOverloadNothingChoosesAgain_KeepsItsName(string shape)
    {
        var root = Struct("Root");
        var chosen = Declare(root, "Add", isStatic: false, "Int64");
        var kid = Struct("Kid", root);
        if(shape != "uncalled")
        {
            Call(shape == "nearerBody" ? kid : root, chosen, "implicit");
        }

        var other = Declare(kid, shape == "otherName" ? "Sum" : "Add", isStatic: false, shape == "otherCount" ? ["Int32", "Int32"] : ["Int32"]);
        if(shape == "qualified")
        {
            _ = kid.MethodsList.Remove(other);
            kid.MethodsList.Add(new Method("Add", other.ReturnType, other.ParametersList, DeclarationFragments.Public)
            {
                DeclaringType = kid,
                ImplementedClosing = new AbstractType("IAdd", "Probe", new Scope(null), null, null),
            });
        }

        Assert.Empty(AbsorbedOverloads.Rechosen(kid));
    }

    [Fact]
    public void ADefaultTheDerivedStructRestates_CompetesUnlessTheBasesMemberFillsIt()
    {
        var root = Struct("Root");
        var chosen = Declare(root, "Add", isStatic: false, "Int64");
        Call(root, chosen, "implicit");

        Assert.Same(chosen, Assert.Single(AbsorbedOverloads.Rechosen(listing("Int32"))));
        Assert.Empty(AbsorbedOverloads.Rechosen(listing("Int64")));

        StructType listing(string parameter)
        {
            var more = new AbstractType("IMore", "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
            var integer = model.Type("Int32");
            more.MethodsList.Add(new Method("Add", integer, [new Parameter("value", model.Type(parameter))], DeclarationFragments.Public)
            {
                DeclaringType = more,
                Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(integer, 4L), integer)),
            });
            var kid = Struct("Kid", root);
            kid.BaseAbstractTypes.Add(more);
            return kid;
        }
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public void AnIndexerABaseBodyReads_IsChosenAgainOnlyWhereANearerStructDeclaresOne(bool declared, bool absorbed, bool rechosen)
    {
        var root = Struct("Root");
        var chosen = index(root, "Int64");
        var node = HandBuiltModel.Node();
        var read = new IndexExpression(node, new ThisExpression(node, root), HandBuiltModel.Literal(model.Type("Int64"), 1L), model.Type("Int32")) { Indexer = chosen };
        root.MethodsList.Add(new Method("Go", read.Type, [], DeclarationFragments.Public)
        {
            DeclaringType = root,
            Body = HandBuiltModel.Block(new ReturnStatement(read, read.Type)),
        });
        var kid = Struct("Kid", root);
        if(declared)
        {
            _ = index(kid, "Int32");
        }

        var (writer, diagnostics, anyEmitted) = (new CSharpWriter(), new DiagnosticBag(), false);
        TypeEmitter.Emit(absorbed ? kid : root, ConstraintClosureMap.Build(model.Model, diagnostics), model.Model.VariadicUses, writer, diagnostics, ref anyEmitted);
        var text = writer.ToString();

        Assert.Contains("return this[", text, StringComparison.Ordinal);
        Assert.Equal(rechosen, text.Contains("this[((long)", StringComparison.Ordinal));

        Indexer index(StructType owner, string parameter)
        {
            var indexer = new Indexer(model.Type("Int32"), [new Parameter("at", model.Type(parameter))], DeclarationFragments.Public)
            {
                DeclaringType = owner,
                Getter = new PropertyAccessor
                {
                    Accessibility = Accessibility.Public,
                    Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(model.Type("Int32"), 5L), model.Type("Int32"))),
                },
            };
            owner.IndexersList.Add(indexer);
            return indexer;
        }
    }

    private Method Declare(StructType owner, string name, bool isStatic, params string[] parameters)
    {
        var method = new Method(name, model.Type("Int32"), [.. parameters.Select((type, i) => new Parameter($"p{i}", model.Type(type)))],
            DeclarationFragments.Public with { IsStatic = isStatic })
        {
            DeclaringType = owner,
        };
        owner.MethodsList.Add(method);
        return method;
    }

    private static void Call(StructType owner, Method called, string form)
    {
        var node = HandBuiltModel.Node();
        var argument = HandBuiltModel.Literal(called.ParametersList[0].Type, 1L);
        Expression value = form switch
        {
            "group" => new FunctionReferenceExpression(node, null, called, new FunctionType([.. called.ParametersList.Select(each => each.Type)], called.ReturnType)),
            "this" => CloneFragments.Call(called, new ThisExpression(node, owner), 40, argument),
            "static" => CloneFragments.Call(called, new TypeReferenceExpression(node, owner), 40, argument),
            _ => CloneFragments.Call(called, receiver: null, 40, argument),
        };
        owner.MethodsList.Add(new Method("Go", value.Type, [], DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(new ReturnStatement(value, value.Type)),
        });
    }

    private static StructType Struct(string name, StructType? baseType = null)
    {
        var type = HandBuiltModel.Struct(name);
        type.BaseType = baseType;
        return type;
    }
}