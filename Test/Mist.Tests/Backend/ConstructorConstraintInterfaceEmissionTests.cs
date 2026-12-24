// Asserted on the emitted text, since an interface that spells a parameter no scope binds, or a closing type
// that lists one interface or factory twice, fails only in Roslyn.

using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ConstructorConstraintInterfaceEmissionTests
{
    private readonly HandBuiltModel built = new();
    private readonly ClassType box = HandBuiltModel.Class("Box<>");
    private readonly ClassType widget = HandBuiltModel.Class("Widget");
    private readonly TypeParameter argument;
    private readonly ClassType integer;
    private readonly ClassType text;
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };

    public ConstructorConstraintInterfaceEmissionTests()
    {
        var source = new MistAssembly("Probe", MistAssemblyKind.Self);
        box.Assembly = source;
        widget.Assembly = source;
        widget.Modifiers = Public;
        argument = new TypeParameter("A", 1, widget.Scope, null);
        integer = built.Type("Int32");
        text = built.Type("String");
    }

    [Theory]
    [InlineData("Factory", "where T : Mist.Emission.CSharp.__IConstruct_0<T, A>")]
    [InlineData("Mixed", "where T : Mist.Emission.CSharp.__IConstruct_int_1<T, A>")]
    [InlineData("Boxed", "where T : Mist.Emission.CSharp.__IConstruct_0<T, Probe.Box<A>>")]
    [InlineData("Builder", "where T : Mist.Emission.CSharp.__IConstruct_0<T, A>")]
    [InlineData("Sized", "where T : Mist.Emission.CSharp.__IConstruct_int<T>")]
    public void AConstraintClosesTheInterfaceWithItsOwnOpenPositions(string typeName, string clause)
    {
        Assert.Contains(clause, Lines(EmitDeclaration(Declaration(typeName))));
    }

    [Theory]
    [InlineData("Mist.Emission.CSharp.__IConstruct_0<Widget, int>")]
    [InlineData("Mist.Emission.CSharp.__IConstruct_0<Widget, string>")]
    [InlineData("Mist.Emission.CSharp.__IConstruct_int<Widget>")]
    [InlineData("Mist.Emission.CSharp.__IConstruct_int_1<Widget, string>")]
    [InlineData("Mist.Emission.CSharp.__IConstruct_0<Widget, Probe.Box<int>>")]
    public void AClosingTypeImplementsEachInterfaceItsUsesClose_Once(string closed)
    {
        var declaration = Lines(EmitDeclaration(ClosedWidget())).Single(line => line.StartsWith("public class Widget", StringComparison.Ordinal));

        _ = Assert.Single(Regex.Matches(declaration, $@"{Regex.Escape(closed)}(,|$)"));
    }

    [Theory]
    [InlineData("public static Widget __New(int arg0)")]
    [InlineData("public static Widget __New(string arg0)")]
    [InlineData("public static Widget __New(int arg0, string arg1)")]
    [InlineData("public static Widget __New(Probe.Box<int> arg0)")]
    public void AClosingTypeDeclaresEachFactoryItsInterfacesAskFor_Once(string factory)
    {
        _ = Assert.Single(Lines(EmitDeclaration(ClosedWidget())), line => line == factory);
    }

    [Theory]
    [InlineData("Factory", "__IConstruct_0<T, TArg0>", "TArg0 arg0")]
    [InlineData("Mixed", "__IConstruct_int_1<T, TArg1>", "int arg0, TArg1 arg1")]
    [InlineData("Boxed", "__IConstruct_0<T, TArg0>", "TArg0 arg0")]
    [InlineData("Sized", "__IConstruct_int<T>", "int arg0")]
    public void AnInterfaceIsDeclaredOverItsSignaturesOpenPositions(string typeName, string declared, string parameters)
    {
        var signature = Signature(typeName);

        Assert.Equal(
            declared,
            $"{ConstructorConstraintInterfaces.InterfaceName(signature)}<{ConstructorConstraintInterfaces.TypeParameters(signature)}>");
        Assert.Equal(parameters, ConstructorConstraintInterfaces.DeclaredParameters(signature));
    }

    [Theory]
    [InlineData("Factory", "public interface __IConstruct_0<T, TArg0>")]
    [InlineData("Builder", "public interface __IConstruct_0<T, TArg0>")]
    [InlineData("Sized", "public interface __IConstruct_int<T>")]
    public void AConstraintDeclaredInsideNestedTypes_DeclaresTheInterfaceItsClauseNames(string typeName, string declared)
    {
        ConstructorConstraintInterfaces.Reset();
        var outer = HandBuiltModel.Class("Outer");
        var middle = Nested("Middle", outer);
        _ = Declaration(typeName, middle);
        _ = EmitDeclaration(outer);

        Assert.Equal([declared], DeclaredInterfaces());
    }

    [Fact]
    public void ATypeNestedInAGeneric_IsAnOpenPositionOfAConstraintWrittenInsideTheGeneric()
    {
        var outer = HandBuiltModel.Class("Outer<>");
        outer.TypeParametersList.Add(new TypeParameter("K", 0, outer.Scope, outer));
        var node = Nested("Node", outer);
        node.Modifiers = Public;

        Assert.Equal("__IConstruct_int_1", ConstructorConstraintInterfaces.InterfaceName([integer, node]));
        Assert.Equal("T, TArg1", ConstructorConstraintInterfaces.TypeParameters([integer, node]));
        Assert.Equal("int arg0, TArg1 arg1", ConstructorConstraintInterfaces.DeclaredParameters([integer, node]));
    }

    [Fact]
    public void ATypeNestedInAPlainType_IsAClosedPosition()
    {
        var node = Nested("Node", HandBuiltModel.Class("Outer"));
        node.Modifiers = Public;

        Assert.Equal("T", ConstructorConstraintInterfaces.TypeParameters([node]));
    }

    [Fact]
    public void ANestedConstraintBuiltThroughAFactory_DeclaresNoInterface()
    {
        ConstructorConstraintInterfaces.Reset();
        var outer = HandBuiltModel.Class("Outer");
        var sized = Declaration("Sized", outer);
        using var witnesses = ClosingWitnesses.Enter([], sized.TypeParametersList);
        _ = EmitDeclaration(outer);

        Assert.False(ConstructorConstraintInterfaces.Used());
    }

    [Fact]
    public void SignaturesApartOnlyInPunctuation_NameDifferentInterfaces()
    {
        var run = HandBuiltModel.Class("Boxint");
        run.Assembly = box.Assembly;

        Assert.NotEqual(
            ConstructorConstraintInterfaces.InterfaceName([run]),
            ConstructorConstraintInterfaces.InterfaceName([new ConstructedType(box, [integer])]));
    }

    [Fact]
    public void ConstraintsApartOnlyInTupleElementNames_ShareOneFactoryThatNamesNoElement()
    {
        var pair = new TupleType([integer, integer]);
        var named = new NamedTupleType(pair, ["a", "b"]);
        widget.ConstructorsList.Add(new Constructor("Widget", widget, [new Parameter("p", pair)], Public)
        {
            DeclaringType = widget,
            Body = HandBuiltModel.Block(),
        });
        foreach(var (name, required) in new (string, IMistType)[] { ("Top<>", pair), ("In<>", named) })
        {
            var declaration = HandBuiltModel.Class(name);
            var product = new TypeParameter("T", 0, declaration.Scope, declaration);
            product.ConstraintsList.Add(new ConstructorConstraint([required]));
            declaration.TypeParametersList.Add(product);
            built.Model.ConstructorConstraintClosures.RecordType(declaration, [widget], HandBuiltModel.Node());
        }

        var lines = Lines(EmitDeclaration(widget));

        Assert.Equal("public static Widget __New((int, int) arg0)", Assert.Single(lines, line => line.Contains("__New(", StringComparison.Ordinal)));
        Assert.Equal(2, Regex.Count(Assert.Single(lines, line => line.StartsWith("public class Widget", StringComparison.Ordinal)), "__IConstruct_"));
    }

    [Fact]
    public void AFactoryForAConstructorCSharpDoesNotTellApart_PassesItsMarker()
    {
        var first = Overload(text);
        _ = Overload(SizedSequenceTypes.OptionalOf(text));
        var declaration = HandBuiltModel.Class("Top<>");
        var product = new TypeParameter("T", 0, declaration.Scope, declaration);
        product.ConstraintsList.Add(new ConstructorConstraint([text]));
        declaration.TypeParametersList.Add(product);
        built.Model.ConstructorConstraintClosures.RecordType(declaration, [widget], HandBuiltModel.Node());
        using var names = OverloadNames.Enter([], [widget]);

        var marker = OverloadNames.Marker(first);
        Assert.NotNull(marker);

        Assert.Contains($"return new Widget({OverloadNames.MarkerArgument(marker)}, arg0);", Lines(EmitDeclaration(widget)));
    }

    [Fact]
    public void ConstraintsApartOnlyInWhatCSharpDrops_AskForAnInterfaceAndAFactoryEach()
    {
        foreach(var (name, required) in new (string, IMistType)[]
        {
            ("Three<>", SizedSequenceTypes.ArrayOf(integer, 3)), ("Four<>", SizedSequenceTypes.ArrayOf(integer, 4)),
            ("Bare<>", text), ("Absent<>", SizedSequenceTypes.OptionalOf(text)),
        })
        {
            _ = Overload(required);
            built.Model.ConstructorConstraintClosures.RecordType(Requiring(name, [required]), [widget], HandBuiltModel.Node());
        }

        var lines = Lines(EmitDeclaration(widget));
        var factories = lines.FindAll(line => line.StartsWith("public static Widget __New", StringComparison.Ordinal));

        Assert.Equal(4, factories.Select(line => line[..line.IndexOf('(')]).Distinct(StringComparer.Ordinal).Count());
        Assert.Contains("public static Widget __New(string arg0)", factories);
        Assert.Equal(4, Regex.Matches(Assert.Single(lines, line => line.StartsWith("public class Widget", StringComparison.Ordinal)), @"__IConstruct_\w+").DistinctBy(match => match.Value).Count());
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void ACreationInStaticStorage_NamesTheMemberOfTheLengthItSelected(int length)
    {
        var sized = SizedSequenceTypes.ArrayOf(integer, length);
        var product = Assert.Single(Requiring("Top<>", [SizedSequenceTypes.ArrayOf(integer, 3)], [SizedSequenceTypes.ArrayOf(integer, 4)]).TypeParametersList);
        var creation = new NewExpression(HandBuiltModel.Node(), product, [new DefaultExpression(HandBuiltModel.Node(), sized)], null, [], [sized]);
        var writer = new CSharpWriter();
        using var native = ConstructorWitnesses.NativeScope();

        BodyEmitter.EmitExpression(creation, writer, new DiagnosticBag());

        Assert.Contains($"T.{ConstructorConstraintInterfaces.Member([sized])})(", writer.ToString());
        Assert.NotEqual(ConstructorConstraintInterfaces.Member([SizedSequenceTypes.ArrayOf(integer, 7 - length)]), ConstructorConstraintInterfaces.Member([sized]));
    }

    [Theory]
    [InlineData(true, "((System.Func<int, T>)T.__New)(7)")]
    [InlineData(false, "T.__New(7)")]
    public void ACreationInStaticStorage_NamesTheSignatureItSelectedBesideAnotherOfItsLength(bool rivalled, string expected)
    {
        var declaration = HandBuiltModel.Class("Top<>");
        var product = new TypeParameter("T", 0, declaration.Scope, declaration);
        product.ConstraintsList.Add(new ConstructorConstraint([integer]));
        product.ConstraintsList.Add(new ConstructorConstraint(rivalled ? [text] : [text, text]));
        declaration.TypeParametersList.Add(product);
        var creation = new NewExpression(HandBuiltModel.Node(), product, [HandBuiltModel.Literal(integer, 7L)], null, [], [integer]);
        var writer = new CSharpWriter();
        using var native = ConstructorWitnesses.NativeScope();

        BodyEmitter.EmitExpression(creation, writer, new DiagnosticBag());

        Assert.Equal(expected, writer.ToString());
    }

    [Fact]
    public void ACreationFromALengthNoConstraintNames_NamesTheMemberTheConstraintDeclares()
    {
        var product = Assert.Single(Requiring("Top<>", [SizedSequenceTypes.ArrayOf(integer, null)], [text]).TypeParametersList);
        var sized = SizedSequenceTypes.ArrayOf(integer, 3);
        var creation = new NewExpression(HandBuiltModel.Node(), product, [new DefaultExpression(HandBuiltModel.Node(), sized)], null, [], [sized]);
        var writer = new CSharpWriter();
        using var native = ConstructorWitnesses.NativeScope();

        BodyEmitter.EmitExpression(creation, writer, new DiagnosticBag());

        Assert.Contains("T.__New)(", writer.ToString());
    }

    private static ClassType Requiring(string name, params IMistType[][] signatures)
    {
        var declaration = HandBuiltModel.Class(name);
        var product = new TypeParameter("T", 0, declaration.Scope, declaration);
        product.ConstraintsList.AddRange(signatures.Select(signature => new ConstructorConstraint(signature)));
        declaration.TypeParametersList.Add(product);
        return declaration;
    }

    private Constructor Overload(IMistType parameter)
    {
        var constructor = new Constructor("Widget", widget, [new Parameter("p", parameter)], Public)
        {
            DeclaringType = widget,
            DeclarationNode = HandBuiltModel.Node(),
            Body = HandBuiltModel.Block(),
        };
        widget.ConstructorsList.Add(constructor);
        return constructor;
    }

    private static List<string> DeclaredInterfaces()
    {
        var writer = new CSharpWriter();
        ConstructorConstraintInterfaces.Emit(writer);
        return Lines(writer.ToString()).FindAll(line => line.StartsWith("public interface", StringComparison.Ordinal));
    }

    private static ClassType Nested(string name, ClassType owner)
    {
        var nested = new ClassType(name, "Probe", new Scope(null), owner, null);
        owner.NestedTypes.Add(nested);
        return nested;
    }

    private IMistType[] Signature(string name)
    {
        return name switch
        {
            "Mixed" => [integer, argument],
            "Boxed" => [new ConstructedType(box, [argument])],
            "Sized" => [integer],
            _ => [argument],
        };
    }

    private ClassType Declaration(string name, ClassType? owner = null)
    {
        var arityName = name == "Builder" ? name : name == "Sized" ? "Sized<>" : $"{name}<,>";
        var declaration = owner is null ? HandBuiltModel.Class(arityName) : Nested(arityName, owner);
        var product = new TypeParameter("T", 0, declaration.Scope, declaration);
        product.ConstraintsList.Add(new ConstructorConstraint(Signature(name)));

        if(name == "Builder")
        {
            var build = new Method("Build", product, [new Parameter("arg", argument)], Public with { IsStatic = true })
            {
                DeclaringType = declaration,
                Body = HandBuiltModel.Block(),
            };
            build.TypeParametersList.AddRange([product, argument]);
            declaration.MethodsList.Add(build);
        }
        else
        {
            declaration.TypeParametersList.Add(product);
            if(name != "Sized")
            {
                declaration.TypeParametersList.Add(argument);
            }
        }

        return declaration;
    }

    private ClassType ClosedWidget()
    {
        var boxedInteger = new ConstructedType(box, [integer]);
        foreach(var parameters in new IMistType[][] { [integer], [text], [integer, text], [boxedInteger] })
        {
            widget.ConstructorsList.Add(new Constructor("Widget", widget,
                parameters.Select((type, i) => new Parameter($"p{i}", type)).ToList(), Public)
            {
                DeclaringType = widget,
                Body = HandBuiltModel.Block(),
            });
        }

        var closures = built.Model.ConstructorConstraintClosures;
        var factory = Declaration("Factory");
        closures.RecordType(factory, [widget, integer], HandBuiltModel.Node());
        closures.RecordType(factory, [widget, text], HandBuiltModel.Node());
        closures.RecordType(Declaration("Sized"), [widget], HandBuiltModel.Node());
        closures.RecordType(Declaration("Mixed"), [widget, text], HandBuiltModel.Node());
        closures.RecordType(Declaration("Boxed"), [widget, integer], HandBuiltModel.Node());
        var method = Assert.Single(Declaration("Builder").MethodsList);
        closures.RecordMethod(method, [widget, integer], TypeSubstitution.ForParameters(method.TypeParametersList, [widget, integer]),
            HandBuiltModel.Node());

        return widget;
    }

    private string EmitDeclaration(MemberType declaration)
    {
        var model = built.Model;
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();

        TypeEmitter.EmitTypeBody(
            declaration, ConstraintClosureMap.Build(model, diagnostics), model.VariadicUses, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    private static List<string> Lines(string emitted)
    {
        return [.. emitted.Split('\n').Select(line => line.Trim())];
    }
}