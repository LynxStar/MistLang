using Mist.Lowering;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Lowering;

[Trait("Tier", "1")]
public sealed class ClosedProgramTests
{
    [Fact]
    public void BodyRequestsIdentifyMissingBodiesBeforeAskingForAPlan()
    {
        var input = new AnalysisHandoff(new(), new());
        var member = new Method("Missing", HandBuiltModel.Class("Owner"), [], default);

        var error = Assert.Throws<UnsupportedConstructException>(() => input.Request(member, TypeSubstitution.Empty));
        Assert.Contains("bodyless member Missing", error.Message);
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
            var references = new BodyReferences([], method == main ? [MethodKey.Plain(main), MethodKey.Plain(reached)] : [], [], false);
            return new LoweredBody(method, [], null, new LoweredBlock(method), references);
        });

        var program = closure.From(main, [project]);

        Assert.Equal([main, unused, reached], visits);
        Assert.Same(reached, Assert.Single(program.Declarations.Single(type => type.Declaration == library).Members).Signature.Key.Declaration);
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
                ? [new(map, holder, [project]), new(map, new ConstructedType(box, [project]), [project]), new(map, holder, [holder])]
                : [], [], false);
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
    public void OneWaitingCopyLeavesOtherArgumentsSynchronous()
    {
        var owner = HandBuiltModel.Class("Owner");
        var method = new Method("Call", owner, [], default) { DeclaringType = owner };
        var wait = new MethodKey(method, owner, [owner]);
        var other = new MethodKey(method, owner, [HandBuiltModel.Class("Other")]);
        var caller = MethodKey.Plain(new Method("Caller", owner, [], default) { DeclaringType = owner });

        var result = WaitAnalysis.Propagate([
            (caller, new BodyReferences([], [new(method, owner, [owner])], [], false)),
            (wait, new BodyReferences([], [], [], true)),
            (other, new BodyReferences([], [], [], false))]);

        Assert.True(result.SetEquals([wait, caller]));
    }

    [Fact]
    public void WaitingPropagatesThroughARecursiveComponentButNotToItsOtherCallees()
    {
        var owner = HandBuiltModel.Class("Owner");
        var a = MethodKey.Plain(new Method("A", owner, [], default) { DeclaringType = owner });
        var b = MethodKey.Plain(new Method("B", owner, [], default) { DeclaringType = owner });
        var waits = MethodKey.Plain(new Method("Wait", owner, [], default) { DeclaringType = owner });
        var leaf = MethodKey.Plain(new Method("Leaf", owner, [], default) { DeclaringType = owner });

        var result = WaitAnalysis.Propagate([
            (a, new BodyReferences([], [b, leaf], [], false)),
            (b, new BodyReferences([], [a, waits], [], false)),
            (waits, new BodyReferences([], [], [], true)),
            (leaf, new BodyReferences([], [], [], false))]);

        Assert.True(result.SetEquals([a, b, waits]));
    }
}