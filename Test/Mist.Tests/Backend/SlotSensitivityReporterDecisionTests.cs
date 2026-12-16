using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// Where <see cref="SlotSensitivity"/>'s reporter looks for a closing that fills a slot-sensitive parameter, over
/// hand-built bodies and declarations (runtime-dependent-values design, <em>Identity by value: a closing as a type
/// argument</em>): a closing written at a body site that names a type, in a declared type's base, constraint or member
/// signature, in a source extension block's receiver, or as a written type argument of a call or a method named as a
/// value, is refused at the place it is written, and one place refuses one parameter once. <see cref="SlotSensitivityRefusalTests"/> holds the reasons and
/// their wording at a construction and a call.
/// </summary>
[Trait("Tier", "2")]
public sealed class SlotSensitivityReporterDecisionTests
{
    private const int At = 20;

    private const string Routed =
        "whose dependent parameter 'Capacity' is closed somewhere with a value known only when the program runs, so every closing of";

    private readonly HandBuiltSlots slots = new();
    private readonly TypeParameter capacity;
    private readonly ClassType ring;
    private readonly ClassType shown;
    private readonly ConstructedType closing;

    public SlotSensitivityReporterDecisionTests()
    {
        ring = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
        ring.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        TypeParameterDomainResolver.ProjectValues(ring);
        capacity = ring.TypeParametersList[0];
        shown = TypeValueReader("Shown<>", "W");
        closing = slots.Closed(shown, slots.Closed(ring, slots.Literal(3)));
    }

    [Theory]
    [InlineData("type reference")]
    [InlineData("type literal")]
    [InlineData("array creation")]
    [InlineData("stackalloc")]
    [InlineData("as")]
    [InlineData("cast")]
    [InlineData("default")]
    [InlineData("type test")]
    [InlineData("property pattern")]
    [InlineData("tuple pattern")]
    [InlineData("lambda parameter")]
    [InlineData("local declaration")]
    [InlineData("local function")]
    public void AClosingWrittenAtABodySiteIsRefusedAtThatSite(string site)
    {
        var node = HandBuiltModel.Node(At);
        object written = site switch
        {
            "type reference" => new TypeReferenceExpression(node, closing),
            "type literal" => new TypeLiteralExpression(node, closing, slots.Refinements.Built.Type("Type")),
            "array creation" => new ArrayCreationExpression(node, closing, slots.Refinements.Literal(2L), slots.Closed(slots.Array, closing, slots.Literal(2))),
            "stackalloc" => new StackallocExpression(node, closing, slots.Refinements.Literal(2L), slots.Closed(slots.Array, closing, slots.Literal(2))),
            "as" => new AsExpression(node, Unknown(), closing, AsConversionKind.Narrowing, null, closing),
            "cast" => new CastExpression(node, Unknown(), closing, [], closing),
            "default" => new DefaultExpression(node, closing),
            "type test" => new TypeTestPattern(node, closing, binding: null),
            "property pattern" => new PropertyPattern(node, closing, []),
            "tuple pattern" => new TuplePattern(node, [], new TupleType([closing, slots.Int]), new TupleType([closing, slots.Int]), binding: null),
            "lambda parameter" => new LambdaExpression(node, [new LocalVariable("x", closing)], Unknown(), null, isStatic: false, UnknownType.Instance),
            "local declaration" => new LocalDeclarationStatement(new LocalVariable("x", closing), HandBuiltModel.Literal(UnknownType.Instance, offset: At)),
            _ => new LocalFunctionStatement(new Method("Make", closing, [], new MemberModifiers()) { DeclarationNode = node }, []),
        };

        var refused = Assert.Single(Report([Body(shown), written]));

        Assert.Equal(Refusal(), refused.Message);
        Assert.Equal(At + 1, refused.Position().Start.Column);
    }

    [Theory]
    [InlineData("base type", 0)]
    [InlineData("type parameter constraint", 0)]
    [InlineData("field", At)]
    [InlineData("property", At)]
    [InlineData("indexer", At)]
    [InlineData("method return", At)]
    [InlineData("method parameter", At)]
    public void AClosingInADeclaredTypesSignatureIsRefusedAtThatMember(string member, int offset)
    {
        var declared = new ClassType("Holder", "Probe", new Scope(null), null, new BodyTypeTypeDeclarationNode { Span = new Storm.Runtime.SourceSpan(0, 1), Origin = HandBuiltModel.Node().Origin });
        var node = HandBuiltModel.Node(At);

        switch(member)
        {
            case "base type":
                declared.BaseType = closing;
                break;

            case "type parameter constraint":
                var h = new TypeParameter("H", 0, declared.Scope, declared);
                h.ConstraintsList.Add(new TypeConstraint(closing));
                declared.TypeParametersList.Add(h);
                break;

            case "field":
                declared.FieldsList.Add(new Field("held", closing, default, new MemberModifiers()) { DeclaringType = declared, DeclarationNode = node });
                break;

            case "property":
                declared.PropertiesList.Add(new Property("Held", closing, new MemberModifiers()) { DeclarationNode = node });
                break;

            case "indexer":
                declared.IndexersList.Add(new Indexer(slots.Int, [new Parameter("key", closing)], new MemberModifiers()) { DeclarationNode = node });
                break;

            case "method return":
                declared.MethodsList.Add(new Method("Make", closing, [], new MemberModifiers()) { DeclaringType = declared, DeclarationNode = node });
                break;

            default:
                declared.MethodsList.Add(new Method("Take", slots.Int, [new Parameter("value", closing)], new MemberModifiers()) { DeclaringType = declared, DeclarationNode = node });
                break;
        }

        var refused = Assert.Single(Report([Body(shown)], [declared]));

        Assert.Equal(Refusal(), refused.Message);
        Assert.Equal(offset + 1, refused.Position().Start.Column);
    }

    [Fact]
    public void AClosingAsAnExtensionBlocksReceiverIsRefusedAtTheBlockAndABlockWithoutADeclarationIsNotLookedAt()
    {
        var declared = Extension(source: true);
        var projected = Extension(source: false);

        var refused = Assert.Single(Report([Body(shown)], blocks: [declared, projected]));

        Assert.Equal(Refusal(), refused.Message);
        Assert.Equal(At + 1, refused.Position().Start.Column);
    }

    [Fact]
    public void AClosingNestedInAWrittenTypeArgumentOfACallIsRefusedAtTheCall()
    {
        var owner = HandBuiltModel.Class("Api");
        var p = new TypeParameter("P", 0, new Scope(null), null);
        var pass = new Method("Pass", slots.Int, [], new MemberModifiers { IsStatic = true }) { DeclaringType = owner, Scope = owner.Scope, Body = HandBuiltModel.Block() };
        pass.TypeParametersList.Add(p);
        p.DeclaringMethod = pass;
        owner.MethodsList.Add(pass);
        var call = new InvocationExpression(
            HandBuiltModel.Node(At), new MethodReferenceExpression(HandBuiltModel.Node(), pass, [closing]), [], slots.Int, pass, []);

        var refused = Assert.Single(Report([Body(shown), pass.Body!, call]));

        Assert.Equal(Refusal(), refused.Message);
        Assert.Equal(At + 1, refused.Position().Start.Column);
    }

    [Fact]
    public void AClosingWrittenAsATypeArgumentOfAMethodNamedAsAValueIsRefusedAtTheReference()
    {
        var owner = HandBuiltModel.Class("Api");
        var a = new TypeParameter("A", 0, new Scope(null), null);
        var same = new Method("Same", slots.Refinements.Bool, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = owner,
            Scope = owner.Scope,
            Body = HandBuiltModel.Block(HandBuiltRefinements.Evaluate(new TypeLiteralExpression(HandBuiltModel.Node(), a, slots.Refinements.Built.Type("Type")))),
        };
        same.TypeParametersList.Add(a);
        a.DeclaringMethod = same;
        owner.MethodsList.Add(same);
        var reference = new FunctionReferenceExpression(HandBuiltModel.Node(At), null, same, UnknownType.Instance) { TypeArguments = [slots.Closed(ring, slots.Literal(4))] };

        var refused = Assert.Single(Report([same.Body!, reference]));

        Assert.Equal(Refusal("A", "Same", 4), refused.Message);
        Assert.Equal(At + 1, refused.Position().Start.Column);
    }

    [Fact]
    public void OnePlaceRefusesOneParameterOnceAndEachOtherParameterOrPlaceAgain()
    {
        var pair = TypeValueReader("Both<>", "X", "Y");
        var twice = new LambdaExpression(
            HandBuiltModel.Node(At), [new LocalVariable("a", closing), new LocalVariable("b", closing)], Unknown(), null, isStatic: false, UnknownType.Instance);
        var elsewhere = new DefaultExpression(HandBuiltModel.Node(At + 10), closing);
        var both = new DefaultExpression(HandBuiltModel.Node(At + 20), slots.Closed(pair, slots.Closed(ring, slots.Literal(3)), slots.Closed(ring, slots.Literal(4))));

        var refused = Report([Body(shown), Body(pair), twice, elsewhere, both]);

        Assert.Equal(
            [
                (At + 1, Refusal()),
                (At + 11, Refusal()),
                (At + 21, Refusal("X", "Both")),
                (At + 21, Refusal("Y", "Both", 4)),
            ],
            refused.Select(diagnostic => (diagnostic.Position().Start.Column, diagnostic.Message)));
    }

    private static string Refusal(string parameter = "W", string declaration = "Shown", long value = 3)
    {
        return $"'Ring<{value}>' cannot fill '{parameter}' of '{declaration}': it mentions 'Ring<{value}>', {Routed} 'Ring<{value}>' is one C# type, "
            + $"and '{declaration}' reads a type that mentions '{parameter}' as a type value, and a CLR type cannot carry the slot's value.";
    }

    private IReadOnlyList<Diagnostic> Report(IEnumerable<object> roots, IEnumerable<MemberType>? types = null, IEnumerable<ExtensionBlock>? blocks = null)
    {
        var bodies = roots.ToList();
        var declared = types?.ToList() ?? [];
        var model = slots.Refinements.Built.Model;
        using var routes = SlotRoutes.Enter([capacity]);
        var closings = model.TypeInterner.ConstructedTypes
            .Where(constructed => constructed.Definition is IHasTypeParameters)
            .Select(constructed => ((IHasTypeParameters)constructed.Definition, constructed.TypeArguments))
            .Concat(model.GenericCalls.All().Select(call => ((IHasTypeParameters)call.Method, call.TypeArguments)));
        var sensitivity = SlotSensitivity.Discover(bodies, declared, closings);
        var diagnostics = new DiagnosticBag();

        sensitivity.Report(bodies.Select(root => new SourceRoot(root, null, MistAssembly.Synthetic, null)), declared, blocks ?? [], diagnostics);

        return diagnostics.ToImmutableArray();
    }

    private ClassType TypeValueReader(string name, params string[] parameters)
    {
        var reader = HandBuiltModel.Class(name);
        reader.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        var read = new List<Statement>();

        foreach(var parameter in parameters)
        {
            var declared = new TypeParameter(parameter, reader.TypeParametersList.Count, reader.Scope, reader);
            reader.TypeParametersList.Add(declared);
            read.Add(HandBuiltRefinements.Evaluate(new TypeLiteralExpression(HandBuiltModel.Node(), declared, slots.Refinements.Built.Type("Type"))));
        }

        reader.MethodsList.Add(new Method("Name", slots.Refinements.Bool, [], new MemberModifiers())
        {
            DeclaringType = reader,
            Scope = reader.Scope,
            Body = HandBuiltModel.Block([.. read]),
        });
        return reader;
    }

    private ExtensionBlock Extension(bool source)
    {
        var node = HandBuiltModel.Node(At);
        var block = new ExtensionBlock("self", "Probe", new Scope(null), source ? new ExtensionBlockDeclarationNode { Span = node.Span, Origin = node.Origin } : null)
        {
            ResolvedReceiverType = closing,
        };
        return block;
    }

    private static Block Body(ClassType type)
    {
        return type.MethodsList[0].Body!;
    }

    private static Expression Unknown()
    {
        return HandBuiltRefinements.Local(UnknownType.Instance, "x");
    }
}