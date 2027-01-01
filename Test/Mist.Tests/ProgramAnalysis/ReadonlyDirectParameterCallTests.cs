using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ReadonlyDirectParameterCallTests
{
    private const string Direct = "readonly parameter 'p'";

    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("getter", "Peek", Direct)]
    [InlineData("property pattern", "Peek", Direct)]
    [InlineData("list pattern", "Count", Direct)]
    [InlineData("method group", "Bump", Direct)]
    [InlineData("enumeration", "GetEnumerator", Direct)]
    [InlineData("member function", "Invoke", "'p.Callback', reached through readonly parameter 'p'")]
    public void ANonReadonlyMemberUsedOnAReadonlyParameterIsRefusedWhereDirectParametersAreJudged(string form, string member, string receiver)
    {
        var p = Parameter(f.Counter, isReadonly: true);

        var refusal = Assert.NotNull(Judge(form, p, membersAreReadonly: false, includeDirectParameters: true));

        Assert.Equal("MIST0253", refusal.Diagnostic.Number.Value);
        Assert.Equal(member, refusal.Member);
        Assert.Equal(receiver, refusal.Receiver);
        Assert.Null(Judge(form, p, membersAreReadonly: false, includeDirectParameters: false));
    }

    [Theory]
    [InlineData("getter")]
    [InlineData("indexer")]
    [InlineData("property pattern")]
    [InlineData("list pattern")]
    [InlineData("method group")]
    [InlineData("enumeration")]
    public void AReadonlyMemberUsedOnAReadonlyParameterIsAdmitted(string form)
    {
        Assert.Null(Judge(form, Parameter(f.Counter, isReadonly: true), membersAreReadonly: true, includeDirectParameters: true));
    }

    [Theory]
    [InlineData("getter")]
    [InlineData("indexer")]
    [InlineData("property pattern")]
    [InlineData("list pattern")]
    [InlineData("method group")]
    [InlineData("enumeration")]
    [InlineData("member function")]
    public void AnyMemberUsedOnAPlainParameterIsAdmitted(string form)
    {
        Assert.Null(Judge(form, Parameter(f.Counter, isReadonly: false), membersAreReadonly: false, includeDirectParameters: true));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AFunctionValueIsCalledThroughAReadonlyParameterOnlyWhenItIsPureOrIsTheParameterItself(bool isMember, bool isPure)
    {
        var type = new FunctionType([], f.Int32, isPure);
        var p = Parameter(isMember ? f.Counter : type, isReadonly: true);
        Expression callee = isMember ? Access(p, Hold(f.Counter, "Callback", type)) : p;
        var call = new InvocationExpression(HandBuiltModel.Node(), callee, [], f.Int32, null, []);

        Assert.Null(ReadonlyLocalReceivers.MutableCall(new FlowGraphs(), call, _ => false, includeDirectParameters: true));
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void OnlyAReadonlyRefParameterOfAnOwnedTypeIsLeftToTheReferenceRules(bool isRef, bool ownedType, bool held)
    {
        var type = ownedType ? f.Engine : f.Counter;
        var clones = new CloneDerivation(f.Types);
        var p = Parameter(type, isReadonly: true, isRef);
        var bump = new Method("Bump", f.Void, [], default) { DeclaringType = type };
        var call = new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), p, bump.Name, f.Void), [], f.Void, bump, []);
        var level = new Property("Level", f.Int32, default) { Getter = new PropertyAccessor { IsAuto = true }, Setter = new PropertyAccessor { IsAuto = true }, DeclaringType = type };
        var set = new MemberAccessExpression(HandBuiltModel.Node(), p, level.Name, f.Int32, member: new PropertyResult(level, type, []));

        Assert.Equal(!held, ReadonlyParameterReceivers.LeftToReferenceRules(p.Local, clones));
        Assert.Equal(held ? "MIST0253" : null, ReadonlyLocalReceivers.MutableCall(new FlowGraphs(), call, _ => false, includeDirectParameters: true, clones)?.Diagnostic.Number.Value);
        Assert.Equal(held ? "MIST0253" : null, ReadonlyLocalReceivers.MutableGetter(new FlowGraphs(),
            set, AccessDirection.Read, _ => false, _ => false, includeDirectParameters: true, clones)?.Diagnostic.Number.Value);
        Assert.Equal(held ? "MIST0254" : null, ReadonlyParameterReceivers.WriteThrough(new FlowGraphs(), set, clones)?.Diagnostic.Number.Value);
    }

    [Fact]
    public void AReadonlyRefParameterIsHeldOnlyWhereDirectParametersAreJudged()
    {
        var p = Parameter(f.Counter, isReadonly: true, isRef: true);
        var bump = new Method("Bump", f.Void, [], default) { DeclaringType = f.Counter };
        var call = new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), p, bump.Name, f.Void), [], f.Void, bump, []);

        Assert.Null(ReadonlyLocalReceivers.MutableCall(new FlowGraphs(), call, _ => false, includeDirectParameters: false, new CloneDerivation(f.Types)));
        Assert.Null(ReadonlyLocalReceivers.MutableCall(new FlowGraphs(), call, _ => true, includeDirectParameters: true, new CloneDerivation(f.Types)));
    }

    [Theory]
    [InlineData(true, "MIST0254")]
    [InlineData(false, null)]
    public void AnAutoPropertyOfAStructIsSetThroughARefParameterOnlyWhenTheParameterIsNotReadonly(bool isReadonly, string? expected)
    {
        var point = HandBuiltModel.Struct("Pt");
        var width = new Property("W", f.Int32, default) { Getter = new PropertyAccessor { IsAuto = true }, Setter = new PropertyAccessor { IsAuto = true }, DeclaringType = point };
        var set = new MemberAccessExpression(HandBuiltModel.Node(), Parameter(point, isReadonly, isRef: true), width.Name, f.Int32, member: new PropertyResult(width, point, []));

        var write = ReadonlyParameterReceivers.WriteThrough(new FlowGraphs(), set, new CloneDerivation([point]));

        Assert.Equal(expected, write?.Diagnostic.Number.Value);
    }

    private ReadonlyCall? Judge(string form, LocalReferenceExpression p, bool membersAreReadonly, bool includeDirectParameters)
    {
        var node = HandBuiltModel.Node();
        var peek = new Property("Peek", f.Int32, default) { Getter = new PropertyAccessor(), DeclaringType = f.Counter };
        var count = new Property("Count", f.Int32, default) { Getter = new PropertyAccessor(), DeclaringType = f.Counter };
        var slots = new Indexer(f.Int32, [new Parameter("index", f.Int32)], default) { Getter = new PropertyAccessor(), DeclaringType = f.Counter };
        var bump = new Method("Bump", f.Void, [], default) { DeclaringType = f.Counter };
        var binding = new CatchAllPattern(node, f.Int32, new LocalVariable("item", f.Int32));
        object site = form switch
        {
            "getter" => new MemberAccessExpression(node, p, peek.Name, f.Int32, member: new PropertyResult(peek, f.Counter, [])),
            "indexer" => new IndexExpression(node, p, HandBuiltModel.Literal(f.Int32, 0L), f.Int32) { Indexer = slots },
            "property pattern" => new PropertySubpattern(node, peek.Name, binding, f.Int32, new PropertyResult(peek, f.Counter, [])),
            "list pattern" => new ListPattern(node, [new ListPatternElement(binding, IsSlice: false, f.Int32)], f.Counter)
            {
                CountMember = new PropertyResult(count, f.Counter, []),
                Indexer = slots,
            },
            "method group" => new FunctionReferenceExpression(node, p, bump, new FunctionType([], f.Void, isPure: false)),
            "enumeration" => new ForEachStatement(new LocalVariable("item", f.Int32), p, HandBuiltModel.Block())
            {
                GetEnumerator = new Method("GetEnumerator", f.Counter, [], default) { DeclaringType = f.Counter },
            },
            "member function" => new InvocationExpression(
                node, Access(p, Hold(f.Counter, "Callback", new FunctionType([], f.Int32, isPure: false))), [], f.Int32, null, []),
            _ => throw new ArgumentOutOfRangeException(nameof(form)),
        };

        return site switch
        {
            InvocationExpression call => ReadonlyLocalReceivers.MutableCall(new FlowGraphs(), call, _ => membersAreReadonly, includeDirectParameters),
            MemberAccessExpression or IndexExpression => ReadonlyLocalReceivers.MutableGetter(new FlowGraphs(),
                (Expression)site, AccessDirection.Read, _ => membersAreReadonly, _ => membersAreReadonly, includeDirectParameters),
            _ => ReadonlyLocalReceivers.MutableImplicitCall(new FlowGraphs(),
                site, site is PropertySubpattern or ListPattern ? p : null, _ => membersAreReadonly, _ => membersAreReadonly, _ => membersAreReadonly, includeDirectParameters),
        };
    }

    private static LocalReferenceExpression Parameter(IMistType type, bool isReadonly, bool isRef = false)
    {
        var modifier = new ParameterModifier(isReadonly, isRef, OwnershipKind.Unrestricted, !isRef ? ByRefDirection.None : isReadonly ? ByRefDirection.In : ByRefDirection.Ref);
        return Ref(new LocalVariable("p", type) { IsRef = isRef, Parameter = new Parameter("p", type, modifier) });
    }
}