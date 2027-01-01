using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Declarations;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Declarations;

[Trait("Tier", "1")]
public sealed class ClosedProgramTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAllocatedViewKeepsBothContractAndBodyInEitherReachOrder(bool slotFirst)
    {
        var project = HandBuiltModel.Class("Program");
        var box = HandBuiltModel.Class("Box<>");
        project.Assembly = box.Assembly = new MistAssembly("Project", MistAssemblyKind.Self);
        box.TypeParametersList.Add(new TypeParameter("T", 0, new(null), box));
        var view = new ConstructedType(box, [UnknownType.Instance]);
        var read = new Method("Read", project, [], default) { DeclaringType = box };
        var make = new Constructor("Box", box, [], default) { DeclaringType = box };
        var main = new Method("Main", project, [], default) { DeclaringType = project };
        var slot = new MethodKey(read, view, []);
        var constructor = new MethodKey(make, view, []);
        var closure = new CloseDeclarations(signature =>
        {
            var references = new BodyReferences([], signature.Key.Declaration != main ? []
                : slotFirst ? [(slot, null), (constructor, null)] : [(constructor, null), (slot, null)], []);
            return new LoweredBody(signature, [], null, new LoweredBlock(signature), references);
        });

        var closed = Assert.Single(closure.From(main, [project, box]).Declarations, type => type.Declaration == box);

        Assert.Equal(slot, Assert.Single(closed.Signatures).Signature.Key);
        Assert.Empty(closed.Bodyless);
        Assert.Equal(2, closed.Members.Length);
        Assert.Contains(closed.Members, member => member.Signature.Key == slot);
        Assert.Contains(closed.Members, member => member.Signature.Key == constructor);
    }

    [Fact]
    public void RootsIncludeUncalledProjectMembersAndOnlyReachedStandardMethods()
    {
        var project = HandBuiltModel.Class("Project");
        project.Assembly = new MistAssembly("Project", MistAssemblyKind.Self);
        var library = HandBuiltModel.Class("Library");
        library.Assembly = new MistAssembly("Standard", MistAssemblyKind.Standard);
        var main = new Method("Main", project, [], default) { DeclaringType = project };
        var unused = new Method("Unused", project, [], default) { DeclaringType = project };
        project.MethodsList.AddRange([main, unused]);
        var reached = new Method("Reached", library, [], default) { DeclaringType = library };
        var skipped = new Method("Skipped", library, [], default) { DeclaringType = library };
        library.MethodsList.AddRange([reached, skipped]);
        var visits = new List<Method>();
        var closure = new CloseDeclarations(signature =>
        {
            var method = signature.Key.Declaration;
            visits.Add(method);
            var references = new BodyReferences([], method == main ? [(MethodKey.Plain(main), null), (MethodKey.Plain(reached), null)] : [], []);
            return new LoweredBody(method, [], null, new LoweredBlock(method), references);
        });

        var program = closure.From(main, [project]);

        Assert.Equal([main, unused, reached], visits);
        Assert.Same(reached, Assert.Single(program.Declarations.Single(type => type.Declaration == library).Members).Signature.Key.Declaration);
    }

    [Theory]
    [InlineData("ref")]
    [InlineData("lent")]
    [InlineData("value")]
    public void ClosingAnAbstractSlotPreservesTheParameterAndItsPassingMode(string taking)
    {
        var assembly = new MistAssembly("Project", MistAssemblyKind.Self);
        var project = HandBuiltModel.Class("Program");
        var contract = new AbstractType("IChange", "Probe", null, null, null);
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        project.Assembly = contract.Assembly = gauge.Assembly = assembly;
        var modifier = new ParameterModifier(IsReadonly: false, IsRef: taking == "ref", taking == "lent" ? OwnershipKind.Borrowed : OwnershipKind.Unrestricted);
        var slot = new Method("Change", project, [new Parameter("target", gauge, modifier)], default) { DeclaringType = contract };
        contract.MethodsList.Add(slot);
        var main = new Method("Main", project, [], default) { DeclaringType = project };
        project.MethodsList.Add(main);
        var closure = new CloseDeclarations(signature =>
        {
            var method = signature.Key.Declaration;
            return new LoweredBody(method, [], null, new LoweredBlock(method), new BodyReferences([], method == main ? [(MethodKey.Plain(slot), null)] : [], []));
        });

        var program = closure.From(main, [project]);
        var signature = Assert.Single(program.Declarations.Single(type => type.Declaration == contract).Signatures).Signature;
        Assert.Same(slot, signature.Key.Declaration);
        Assert.Same(gauge, Assert.Single(signature.Parameters));
        Assert.Equal(modifier, Assert.Single(signature.Key.Declaration.ParametersList).Modifier);
    }

    [Fact]
    public void EnclosingAndMethodArgumentsBothIdentifyACopy()
    {
        var outer = HandBuiltModel.Class("Outer<>");
        var inner = HandBuiltModel.Class("Inner");
        var method = new Method("Map", inner, [], default) { DeclaringType = inner };
        var left = HandBuiltModel.Class("Left");
        var right = HandBuiltModel.Class("Right");
        MethodKey key(IMistType enclosing, IMistType argument)
        {
            var holder = new ConstructedType(inner, [], new ConstructedType(outer, [enclosing]));
            return new MethodKey(method, holder, [argument]);
        }

        var copies = new HashSet<MethodKey> { key(left, right), key(left, left), key(right, right) };
        Assert.False(copies.Add(key(left, right)));
        Assert.Equal(3, copies.Count);
    }

    [Fact]
    public void QueueSubstitutesFieldsAndSignaturesBeforeRequestingEachCopyOnce()
    {
        var assembly = new MistAssembly("Project", MistAssemblyKind.Self);
        var project = HandBuiltModel.Class("Program");
        var box = HandBuiltModel.Class("Box<>");
        project.Assembly = box.Assembly = assembly;
        var parameter = new TypeParameter("T", 0, new(null), box);
        box.TypeParametersList.Add(parameter);
        box.FieldsList.Add(new Field("Value", parameter, default, default) { DeclaringType = box });
        var argument = new TypeParameter("R", 0, new(null), box);
        var map = new Method("Map", argument, [new Parameter("value", parameter)], default) { DeclaringType = box };
        map.TypeParametersList.Add(argument);
        box.MethodsList.Add(map);
        var main = new Method("Main", project, [], default) { DeclaringType = project };
        var holder = new ConstructedType(box, [project]);
        var visits = new List<ClosedSignature>();
        var closure = new CloseDeclarations(signature =>
        {
            visits.Add(signature);
            var references = new BodyReferences([], signature.Key.Declaration == main
                ? [(new(map, holder, [project]), null), (new(map, new ConstructedType(box, [project]), [project]), null), (new(map, holder, [holder]), null)]
                : [], []);
            return new LoweredBody(signature, [], null, new LoweredBlock(signature), references);
        });

        var program = closure.From(main, [project, box]);

        Assert.Equal(3, visits.Count);
        Assert.Same(project, Assert.Single(visits[1].Parameters));
        Assert.Same(project, visits[1].Result);
        Assert.Same(holder, visits[2].Result);
        var copy = Assert.Single(program.Declarations, type => type.Declaration == box);
        Assert.Same(project, Assert.Single(copy.Fields).Type);
        Assert.Equal(2, copy.Members.Length);
    }

    [Fact]
    public void TopLevelStatementsCarryTheirExitCodeThroughAnIntegerEntry()
    {
        var model = new HandBuiltModel();
        var integer = model.Type("Int32");
        var statements = new Method("Main", model.Type("Void"), [], new MemberModifiers { IsStatic = true })
        {
            Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(integer, 7), integer) { IsExitCode = true }),
        };

        var entry = MemberBody.Entry(statements, new MistAssembly("Project", MistAssemblyKind.Self), integer);

        Assert.Same(integer, entry.ReturnType);
        Assert.Same(statements.Body, entry.Body);
        Assert.True(entry.IsTopLevelProgram);
    }
}