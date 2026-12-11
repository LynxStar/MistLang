using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ClrCallbackDisposalSelectionTests
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };
    private const string DisposalContract = "System.IDisposable";

    private readonly ClassType unit = Intrinsic("Void");
    private readonly ClassType integer = Intrinsic("Int32");

    [Fact]
    public void ForeachSelectsTheRenamedDisposalMemberOfAnInheritedConformance()
    {
        var disposable = new AbstractType("IDisposable", "System", new Scope(null), null, null);
        var dispose = Declare(disposable, "Dispose", unit, Public);
        var protocol = new AbstractType("IResourceEnumerator", "Probe", new Scope(null), null, null);
        protocol.BaseAbstractTypes.Add(disposable);
        var disposeWithCode = Declare(protocol, "Dispose", unit, Public, new Parameter("code", integer));

        var parent = HandBuiltModel.Class("BaseEnumerator");
        var releaseWithCode = Declare(parent, "ReleaseWithCode", unit, Public, new Parameter("code", integer));
        var release = Declare(parent, "Release", unit, Public);
        _ = Declare(parent, "Dispose", unit, Public);
        parent.ConformancesList.Add(new ConformanceDeclaration(parent, protocol, "Probe",
            [new MethodMapping(releaseWithCode, disposeWithCode, protocol), new MethodMapping(release, dispose, disposable)],
            [], HandBuiltModel.Node()));

        var enumerator = HandBuiltModel.Class("Enumerator", parent);
        var loop = Loop(enumerator);

        Assert.True(ClrCallbacks.Implements(enumerator, DisposalContract));
        Assert.Same(release, ClrCallbacks.Answering(enumerator, "Dispose", 0));
        Assert.Same(release, ClrCallbacks.DisposeOf(loop));
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void AnsweringDoesNotSelectAStaticOrWrongArityMethod(bool isStatic, int arity)
    {
        var enumerator = HandBuiltModel.Class("Enumerator");
        var parameters = arity == 0 ? Array.Empty<Parameter>() : [new Parameter("code", integer)];
        _ = Declare(enumerator, "Dispose", unit, Public with { IsStatic = isStatic }, parameters);

        Assert.Null(ClrCallbacks.Answering(enumerator, "Dispose", 0));
    }

    [Fact]
    public void ForeachDoesNotSelectDisposeWithoutDisposableConformance()
    {
        var contract = new AbstractType("IDisposable", "Probe", new Scope(null), null, null);
        _ = Declare(contract, "Dispose", unit, Public);
        var enumerator = HandBuiltModel.Class("Enumerator");
        enumerator.BaseAbstractTypes.Add(contract);
        var dispose = Declare(enumerator, "Dispose", unit, Public);
        var loop = Loop(enumerator);

        Assert.False(ClrCallbacks.Implements(enumerator, DisposalContract));
        Assert.Same(dispose, ClrCallbacks.Answering(enumerator, "Dispose", 0));
        Assert.Null(ClrCallbacks.DisposeOf(loop));
    }

    private ForEachStatement Loop(ClassType enumerator)
    {
        var sequence = HandBuiltModel.Class("Sequence");
        var getEnumerator = Declare(sequence, "GetEnumerator", enumerator, Public);
        var moveNext = Declare(enumerator, "MoveNext", Intrinsic("Boolean"), Public);
        var current = new Property("Current", integer, Public) { DeclaringType = enumerator, Getter = new PropertyAccessor() };
        enumerator.PropertiesList.Add(current);
        return new ForEachStatement(new LocalVariable("item", integer),
            new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("sequence", sequence)), HandBuiltModel.Block())
        {
            GetEnumerator = getEnumerator,
            MoveNext = moveNext,
            Current = current,
        };
    }

    private static Method Declare(MemberType owner, string name, IMistType returnType, MemberModifiers modifiers, params Parameter[] parameters)
    {
        var method = new Method(name, returnType, [.. parameters], modifiers) { DeclaringType = owner };
        owner.MethodsList.Add(method);
        return method;
    }

    private static ClassType Intrinsic(string name)
    {
        return new ClassType(name, "Standard", new Scope(null), null, null)
        {
            Modifiers = new MemberModifiers { IsIntrinsic = true },
        };
    }
}