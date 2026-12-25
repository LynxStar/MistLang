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

[Trait("Tier", "2")]
public sealed class NestedMonomorphEmissionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConcreteWidthsAreDeclaredAndReferencedInsideTheirOwner(bool genericOwner)
    {
        var built = new HandBuiltModel();
        var owner = HandBuiltModel.Class(genericOwner ? "Outer<>" : "Outer");
        var integer = built.Type("Int32");
        ConstructedType? enclosing = null;
        if(genericOwner)
        {
            owner.TypeParametersList.Add(new TypeParameter("T1", 0, owner.Scope, owner));
            enclosing = built.Interner.GetOrCreateConstructedType(owner, [integer]);
        }

        var nested = new ClassType("Inner<>", "Probe", owner.Scope, owner, null)
        {
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Private },
        };
        owner.NestedTypes.Add(nested);
        var pack = new TypeParameter("Ts", 0, nested.Scope, nested) { IsDependent = true, PackKind = TypePackKind.Unbracketed };
        nested.TypeParametersList.Add(pack);
        nested.FieldsList.Add(new Field("Item", new TupleType([new SpreadType(pack)]), OwnershipKind.Unrestricted, DeclarationFragments.Public)
        {
            DeclaringType = nested,
        });
        var domain = SizedSequenceTypes.ArrayOf(built.Type("Type"), null);
        var text = built.Type("String");
        var empty = built.Interner.GetOrCreateConstructedType(nested, [built.Interner.LiftPack(domain, new TypePackValue([]))], enclosing);
        var pair = built.Interner.GetOrCreateConstructedType(nested, [built.Interner.LiftPack(domain, new TypePackValue([integer, text]))], enclosing);
        _ = built.Interner.GetOrCreateConstructedType(nested, [built.Interner.LiftPack(domain, new TypePackValue([text, integer]))], enclosing);
        var (types, methods, _) = MonomorphSet.Discover(built.Model);
        var diagnostics = new DiagnosticBag();
        var closures = ConstraintClosureMap.Build(built.Model, diagnostics);
        var writer = new CSharpWriter();
        var anyEmitted = false;

        Assert.False(MonomorphEmitter.Emit(types, closures, methods, new CSharpWriter(), diagnostics));
        TypeEmitter.Emit(owner, closures, methods, writer, diagnostics, ref anyEmitted, MonomorphEmitter.NestedWidths(types));

        var emitted = writer.ToString().ReplaceLineEndings("\n");
        var parameters = genericOwner ? "T2, T3" : "T1, T2";
        var ownerName = genericOwner ? "Probe.Outer<int>" : "Probe.Outer";
        Assert.Contains("\n    private class Inner_0\n", emitted, StringComparison.Ordinal);
        Assert.Contains($"\n    private class Inner_2<{parameters}>\n", emitted, StringComparison.Ordinal);
        Assert.Equal(2, emitted.Split("private class Inner_", StringSplitOptions.None).Length - 1);
        Assert.DoesNotContain("class Inner<Ts>", emitted, StringComparison.Ordinal);
        Assert.Equal($"{ownerName}.Inner_0", TypeNameEmitter.Emit(empty));
        Assert.Equal($"{ownerName}.Inner_2<int, string>", TypeNameEmitter.Emit(pair));
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public void OuterPackTypeValuesCannotBeShadowedByDeclaredMethodParameters(int width, bool nested)
    {
        var outer = Pack("Ts");
        var inner = Pack("Us");
        var type = new ClassType("Box", "Probe", null, null, null);
        type.TypeParametersList.Add(outer);
        var owner = type;
        if(nested)
        {
            owner = new ClassType("Inner", "Probe", type.Scope, type, null);
            owner.TypeParametersList.Add(new TypeParameter("T2", 0, owner.Scope, owner));
            type.NestedTypes.Add(owner);
        }

        var first = new TypeParameter("T1", 0, new Scope(null), null);
        var last = new TypeParameter("T3", 2, new Scope(null), null);
        var runtimeType = new ClassType("Type", "Standard", null, null, null);
        var result = SizedSequenceTypes.ArrayOf(runtimeType, 2);
        var method = new Method("Types", result,
            [new Parameter("first", first),
                new Parameter("args", new TupleType([new SpreadType(inner)])) { IsFlattened = true },
                new Parameter("last", last)], default)
        {
            DeclaringType = owner,
            Body = new Block(null!)
            {
                Statements = [new ReturnStatement(new TypeReferenceExpression(null!, outer), result)],
            },
        };
        method.TypeParametersList.AddRange([first, inner, last]);
        owner.MethodsList.Add(method);
        var enclosing = MonomorphSet.TypeSpecialization(type, [2])!;
        using var outerScope = enclosing.Enter();
        var specialized = Monomorph.For(method.TypeParametersList, [width])!;
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        using(specialized.Enter())
        {
            MethodEmitter.Emit(method, false, writer, diagnostics);
        }

        var outerNames = enclosing.Expansion(outer).Select(parameter => parameter.Name).ToArray();
        var methodParameters = specialized.Parameters(method.TypeParametersList);
        Assert.Empty(outerNames.Intersect(methodParameters.Concat(owner.TypeParametersList)
            .Select(parameter => parameter.Name)));
        Assert.Same(first, methodParameters[0]);
        Assert.Same(last, methodParameters[^1]);
        Assert.Contains($"Types_{width}<{string.Join(", ", methodParameters.Select(parameter => parameter.Name))}>", writer.ToString());
        Assert.Contains($"return new System.Type[] {{ typeof({outerNames[0]}), typeof({outerNames[1]}) }};", writer.ToString());
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void MethodSpecializationRetainsOuterPackAndRestoresItsScope(int width)
    {
        var outer = Pack("Ts");
        var inner = Pack("Us");
        var integer = new ClassType("Int32", "Standard", null, null, null);
        var method = new Method("Count", integer,
            [new Parameter("args", new TupleType([new SpreadType(inner)])) { IsFlattened = true }],
            new MemberModifiers { Accessibility = Accessibility.Public })
        {
            Body = new Block(null!)
            {
                Statements = [new ReturnStatement(
                    new MemberAccessExpression(null!, new TypeReferenceExpression(null!, outer), "Length", integer), integer)],
            },
        };
        method.TypeParametersList.Add(inner);
        var enclosing = Monomorph.For([outer], [2])!;
        using var outerScope = enclosing.Enter();
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        using(Monomorph.For([inner], [width])!.Enter())
        {
            MethodEmitter.Emit(method, false, writer, diagnostics);
            Assert.Equal(2, Monomorph.InScope()!.Expansion(outer).Count);
            Assert.Equal(width, Monomorph.InScope()!.Expansion(inner).Count);
            Assert.Empty(Monomorph.InScope()!.Expansion(outer).Select(p => p.Name)
                .Intersect(Monomorph.InScope()!.Expansion(inner).Select(p => p.Name)));
        }

        Assert.Same(enclosing, Monomorph.InScope());
        Assert.Contains("return 2;", writer.ToString());
        Assert.Contains($"Count_{width}", writer.ToString());
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    private static TypeParameter Pack(string name)
    {
        return new TypeParameter(name, 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed };
    }
}