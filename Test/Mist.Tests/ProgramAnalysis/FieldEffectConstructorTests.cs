using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class FieldEffectConstructorTests
{
    [Theory]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    public void FieldEffectsUseThePublishedConstructorSignature(bool retainsReceiver, bool isReadonly, bool mayWrite)
    {
        var f = new FieldEffectFragments();
        var box = HandBuiltModel.Class("Box");
        var field = new Field("Count", f.H.Int, default, default) { DeclaringType = box };
        box.FieldsList.Add(field);
        var constructor = new Constructor(box.Name, box, [], default) { Body = HandBuiltModel.Block(), DeclaringType = box };
        var signatures = new ConstructorSignatures(new Dictionary<object, ConstructorSignature>
        {
            [constructor] = new(retainsReceiver, new Promise(isReadonly, false, false)),
        });
        var local = new LocalVariable("box", box);
        var allocation = new NewExpression(HandBuiltModel.Node(), box, [], constructor, [], []);
        var target = new MemberAccessExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), local),
            field.Name, field.Type, member: new FieldResult(field, box, []));
        var method = f.Method("Make", HandBuiltModel.Block(
            new LocalDeclarationStatement(local, allocation),
            HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(target, f.H.Literal(2L)))));

        Assert.Equal(mayWrite, new FieldEffects(new FlowGraphs(), signatures).MayWrite(f.Call(method)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FieldEffectsSeeReadonlyFromTheWholeConstructorChain(bool publishesReceiver)
    {
        var f = new FieldEffectFragments();
        var box = HandBuiltModel.Class("Box");
        var sink = new Field("Published", box, default, new MemberModifiers { IsStatic = true }) { DeclaringType = box };
        box.FieldsList.Add(sink);
        var entry = new Constructor(box.Name, box, [new Parameter("value", f.H.Int)], default)
        {
            Body = publishesReceiver
                ? HandBuiltModel.Block(HandBuiltRefinements.Evaluate(
                    HandBuiltRefinements.Assign(new FieldReferenceExpression(HandBuiltModel.Node(), sink), new ThisExpression(HandBuiltModel.Node(), box))))
                : HandBuiltModel.Block(),
            DeclaringType = box,
        };
        var chain = new Constructor(box.Name, box, [], default)
        {
            Body = HandBuiltModel.Block(),
            ChainedConstructor = entry,
            ChainKind = ConstructorChainKind.This,
            DeclaringType = box,
        };
        box.ConstructorsList.Add(chain);
        box.ConstructorsList.Add(entry);
        var signatures = ConstructorSignatures.Publish(new FlowGraphs(), [box], []);
        var allocation = new NewExpression(HandBuiltModel.Node(), box, [], chain, [], []);
        var method = f.Method("Make", HandBuiltModel.Block(new LocalDeclarationStatement(new LocalVariable("box", box), allocation)));

        Assert.Equal(!publishesReceiver, signatures.KeepsReceiver(chain));
        Assert.Equal(publishesReceiver, new FieldEffects(new FlowGraphs(), signatures).MayWrite(f.Call(method)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FieldEffectsKeepAFreshSelfLinkOnlyWhileItStaysPrivate(bool publishesReceiver)
    {
        var f = new FieldEffectFragments();
        var box = HandBuiltModel.Class("Box");
        var self = new Field("Self", box, default, new MemberModifiers { IsStatic = publishesReceiver }) { DeclaringType = box };
        var value = new Field("Value", f.H.Int, default, default) { DeclaringType = box };
        box.FieldsList.AddRange([self, value]);
        var constructor = new Constructor(box.Name, box, [], default)
        {
            DeclaringType = box,
            Body = HandBuiltModel.Block(HandBuiltRefinements.Evaluate(
                HandBuiltRefinements.Assign(new FieldReferenceExpression(HandBuiltModel.Node(), self), new ThisExpression(HandBuiltModel.Node(), box)))),
        };
        box.ConstructorsList.Add(constructor);

        var contracts = ConstructorSignatures.Publish(new FlowGraphs(), [box], []);
        var local = new LocalVariable("box", box);
        var allocation = new NewExpression(HandBuiltModel.Node(), box, [], constructor, [], []);
        var target = new MemberAccessExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), local),
            value.Name, value.Type, member: new FieldResult(value, box, []));
        var method = f.Method("Make", HandBuiltModel.Block(
            new LocalDeclarationStatement(local, allocation),
            HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(target, f.H.Literal(2L)))));

        Assert.Equal(!publishesReceiver, contracts.KeepsReceiver(constructor));
        Assert.Equal(publishesReceiver, new FieldEffects(new FlowGraphs(), contracts).MayWrite(f.Call(method)));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ConstructorPublicationUsesTheInferredReadonlyPromiseOfItsHelper(bool helperWrites, bool inChain)
    {
        var f = new FieldEffectFragments();
        var box = HandBuiltModel.Class("Box");
        var value = new Field("Value", f.H.Int, default, new MemberModifiers { IsStatic = true }) { DeclaringType = box };
        box.FieldsList.Add(value);
        var target = new FieldReferenceExpression(HandBuiltModel.Node(), value);
        var helper = f.Method("Helper", helperWrites
                ? HandBuiltModel.Block(HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(target, f.H.Literal(2L))),
                    new ReturnStatement(f.H.Literal(1L), f.H.Int))
                : f.Reads(),
            new MemberModifiers { IsStatic = true }, box);
        box.MethodsList.Add(helper);
        var entry = new Constructor(box.Name, box, [new Parameter("value", f.H.Int)], default) { Body = HandBuiltModel.Block(), DeclaringType = box };
        var constructor = new Constructor(box.Name, box, [], default)
        {
            DeclaringType = box,
            Body = inChain ? HandBuiltModel.Block() : HandBuiltModel.Block(HandBuiltRefinements.Evaluate(f.Call(helper))),
            ChainedConstructor = inChain ? entry : null,
            ChainKind = inChain ? ConstructorChainKind.This : ConstructorChainKind.None,
        };
        box.ConstructorsList.Add(constructor);
        if(inChain)
        {
            box.ConstructorsList.Add(entry);
            constructor.ChainArgumentsList.Add(f.Call(helper));
        }

        var contracts = ConstructorSignatures.Publish(new FlowGraphs(), [box], []);

        Assert.Equal(!helperWrites, contracts.IsReadonly(constructor));
        var published = helperWrites ? Promise.All : Promise.None;
        var withSuppliedPromise = new ReadonlyInference(new FlowGraphs(), member => ReferenceEquals(member, helper) ? published : Promise.All, constructors: contracts);
        Assert.Equal(helperWrites, withSuppliedPromise.IsReadonly(constructor));
    }
}