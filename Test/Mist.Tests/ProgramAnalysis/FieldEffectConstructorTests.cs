using Mist.ProgramAnalysis;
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
        var signatures = new ConstructorSignatures(_ => retainsReceiver, isReadonly ? new HashSet<object> { constructor } : []);
        var local = new LocalVariable("box", box);
        var allocation = new NewExpression(HandBuiltModel.Node(), box, [], constructor, [], []);
        var target = new MemberAccessExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), local),
            field.Name, field.Type, member: new FieldResult(field, box, []));
        var method = f.Method("Make", HandBuiltModel.Block(
            new LocalDeclarationStatement(local, allocation),
            HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(target, f.H.Literal(2L)))));

        Assert.Equal(mayWrite, new FieldEffects(signatures).MayWrite(f.Call(method)));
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
        var signatures = ConstructorSignatures.Publish([box], []);
        var allocation = new NewExpression(HandBuiltModel.Node(), box, [], chain, [], []);
        var method = f.Method("Make", HandBuiltModel.Block(new LocalDeclarationStatement(new LocalVariable("box", box), allocation)));

        Assert.Equal(!publishesReceiver, signatures.KeepsReceiver(chain));
        Assert.Equal(publishesReceiver, new FieldEffects(signatures).MayWrite(f.Call(method)));
    }
}