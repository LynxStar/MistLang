using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class StructCopyFlowTests
{
    [Theory]
    [InlineData("binding")]
    [InlineData("parameter")]
    [InlineData("field")]
    public void MovingAnOwnedStructInvalidatesItsSource(string destination)
    {
        var f = new UsesFragments();
        var type = f.Blade;
        var carrier = HandBuiltModel.OwnedClass("Carrier");
        var field = LendFragments.Member(carrier, "Held", type);
        var holder = new LocalVariable("holder", carrier);
        var source = new LocalVariable("source", type) { Ownership = OwnershipKind.Owned };
        var value = UsesFragments.Ref(source);
        var take = f.Static("Take", f.F.Int32, UsesFragments.Taking("owned", type));
        var look = f.Static("Look", f.F.Int32, UsesFragments.Taking("readonly ref", type));
        Statement move = destination switch
        {
            "parameter" => new ExpressionStatement(UsesFragments.Call(take, null, value)),
            "field" => LendFragments.Run(LendFragments.Store(LendFragments.Access(UsesFragments.Ref(holder), field), value)),
            _ => new LocalDeclarationStatement(new LocalVariable("other", type) { Ownership = OwnershipKind.Owned }, value),
        };
        var later = new LocalReferenceExpression(HandBuiltModel.Node(40), source);
        var body = HandBuiltModel.Block(
            new LocalDeclarationStatement(holder, UsesFragments.New(carrier, null, [])),
            new LocalDeclarationStatement(source, UsesFragments.New(type, null, [])),
            move,
            new ExpressionStatement(UsesFragments.Call(look, null, later)));

        var diagnostic = Assert.Single(f.F.Model.Analyze(new OwnershipCheckAnalyzer(), body, [.. f.F.Types, carrier, type]));

        Assert.Equal("MIST0227", diagnostic.Number.Value);
        Assert.Equal(41, diagnostic.Position().Start.Column);
        Assert.Contains("'source'", diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOwnedStructCopiedFromALeaseLeavesItsSourceUsable(bool nested)
    {
        var f = new UsesFragments();
        var type = f.Blade;
        if(nested)
        {
            var wrapper = UsesFragments.Struct("Wrapper", new MemberModifiers { IsOwned = true });
            wrapper.FieldsList.Add(new Field("Wrapped", type, OwnershipKind.Unrestricted, default) { DeclaringType = wrapper });
            type = wrapper;
        }

        var lease = CheckFragments.Lent("source", "readonly ref", type);
        var clone = new CloneExpression(HandBuiltModel.Node(), UsesFragments.Ref(lease));
        var owned = new LocalVariable("owned", type) { Ownership = OwnershipKind.Owned };
        var look = f.Static("Look", f.F.Int32, UsesFragments.Taking("readonly ref", type));
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(owned, clone),
            new ExpressionStatement(UsesFragments.Call(look, null, UsesFragments.Ref(lease))));

        Assert.Empty(f.F.Model.Analyze(new OwnershipCheckAnalyzer(), body, [.. f.F.Types, type]));
        var context = f.F.Model.Context(new OwnershipCheckAnalyzer(), new DiagnosticBag(), body, [.. f.F.Types, type]);
        Assert.Equal(true, OwnershipResults.Of(context).RunsClone(clone));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABorrowedStructLocalHoldsItsOwnerAgainstAMove(bool throughField)
    {
        var f = new UsesFragments();
        var type = f.Blade;
        var carrier = HandBuiltModel.OwnedClass("Carrier");
        var field = LendFragments.Member(carrier, "Held", type);
        var source = new LocalVariable("source", throughField ? carrier : type);
        Expression value = throughField ? LendFragments.Access(UsesFragments.Ref(source), field) : UsesFragments.Ref(source);
        var lease = new LocalVariable("lease", type) { Ownership = OwnershipKind.Borrowed };
        var take = f.Static("Take", f.F.Int32, UsesFragments.Taking("owned", source.Type));
        var body = HandBuiltModel.Block(
            new LocalDeclarationStatement(source, UsesFragments.New(source.Type, null, [])),
            new LocalDeclarationStatement(lease, value),
            new ExpressionStatement(UsesFragments.Call(take, null, UsesFragments.Ref(source))));

        var diagnostic = Assert.Single(f.F.Model.Analyze(new OwnershipCheckAnalyzer(), body, [.. f.F.Types, carrier, type]));

        Assert.Equal("MIST0229", diagnostic.Number.Value);
        Assert.Contains("source", diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnUnavailableCloneNamesTheOwnedFieldAndItsBlockingType(bool mistType)
    {
        var (type, clones) = StructCopyDecisionTests.Mixed("mixed");
        var structure = Assert.IsType<StructType>(type);
        var held = new ClassType(mistType ? "Bad" : "StringBuilder", "Probe", new Scope(null), null,
            mistType ? DeclarationFragments.At<BodyTypeTypeDeclarationNode>() : null);
        if(mistType)
        {
            held.FieldsList.Add(new Field("Plain", structure.FieldsList[1].Type, OwnershipKind.Unrestricted, default) { DeclaringType = held });
        }

        structure.FieldsList[1] = new Field("Own", held, OwnershipKind.Owned, default) { DeclaringType = structure };
        var model = new HandBuiltModel();
        model.Model.Clones = clones;
        var local = new LocalVariable("m", type);
        var source = new LocalReferenceExpression(HandBuiltModel.Node(20), local);
        var access = new MemberAccessExpression(HandBuiltModel.Node(40), source, "Clone", ErrorType.Instance, member: new NotFoundResult());
        var body = HandBuiltModel.Block(new ExpressionStatement(new InvocationExpression(HandBuiltModel.Node(40), access, [], ErrorType.Instance, null, null)));

        var diagnostic = Assert.Single(model.Analyze(new OperatorAnalyzer(), body));

        Assert.Equal("MIST0506", diagnostic.Number.Value);
        Assert.Equal("hand-built.mist", diagnostic.Location.Path);
        Assert.Equal(1, diagnostic.Position().Start.Line);
        Assert.Equal(41, diagnostic.Position().Start.Column);
        Assert.Equal(mistType
            ? "Cannot clone this 'Mixed': 'Mixed' cannot be cloned: field 'Own' of 'Mixed' is owned but holds 'Bad', which cannot be cloned (field 'Plain' of 'Bad' is not owned and holds 'Style', which can change)."
            : "Cannot clone this 'Mixed': 'Mixed' cannot be cloned: field 'Own' of 'Mixed' is owned but holds 'StringBuilder', which cannot be cloned (it implements no 'IClonable<T>').", diagnostic.Message);
    }
}