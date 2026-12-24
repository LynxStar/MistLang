using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed partial class ConvertedViewCopyTests
{
    private static readonly MemberModifiers Static = new() { Accessibility = Accessibility.Public, IsStatic = true };

    [Theory]
    [InlineData("a view", "a number", "Probe.Base<Probe.Box<object>>.Made")]
    [InlineData("a view", "an inherited number", "Probe.Base<Probe.Box<object>>.Made")]
    [InlineData("a view", "its parameter", "Probe.Base<dynamic>.Made")]
    [InlineData("a view", "nothing", "Probe.Base<dynamic>.Made")]
    [InlineData("unknown", "a number", "Probe.Base<object>.Made")]
    [InlineData("a number", "a number", "Probe.Base<int>.Made")]
    public void AStaticIsReadFromTheClassOfItsOwnClosing(string argument, string kept, string read)
    {
        var holder = kept == "an inherited number" ? Generic("Root<>") : parent;
        parent.BaseType = ReferenceEquals(holder, parent) ? null : slots.Closed(holder, parent.TypeParametersList[0]);
        if(kept != "nothing")
        {
            Keep(holder, kept == "its parameter" ? holder.TypeParametersList[0] : slots.Int);
        }

        IMistType closed = argument switch { "a view" => view, "unknown" => UnknownType.Instance, _ => slots.Int };
        var named = new TypeReferenceExpression(HandBuiltModel.Node(), slots.Closed(parent, closed));

        Assert.Equal(read, Emitted(new MemberAccessExpression(HandBuiltModel.Node(), named, "Made", slots.Int)));
    }

    [Fact]
    public void ABareStaticIsReadFromTheClassItsTypeDerivesFrom()
    {
        var made = Keep(parent, slots.Int);
        using var holding = FieldReceiver.Holding(Derived(parent), "Probe.HBase", []);

        Assert.Equal("Probe.Base<Probe.Box<object>>.Made", Emitted(new FieldReferenceExpression(HandBuiltModel.Node(), made)));
    }

    [Theory]
    [InlineData("its parameter", true, true)]
    [InlineData("its parameter", false, false)]
    [InlineData("a method taking its parameter", true, true)]
    [InlineData("a method reading its parameter's default", true, true)]
    [InlineData("a number", true, false)]
    [InlineData("nothing", true, false)]
    public void AClassWhoseStaticsMentionItsParameterIsCopiedForAnotherClosing(string kept, bool derived, bool copied)
    {
        var element = parent.TypeParametersList[0];
        _ = kept == "nothing" ? null : Keep(parent, kept == "its parameter" ? element : slots.Int);
        if(kept.StartsWith("a method", StringComparison.Ordinal))
        {
            var takes = kept == "a method taking its parameter";
            parent.MethodsList.Add(new Method("Up", slots.Int, takes ? [new Parameter("k", element)] : [], Static)
            {
                DeclaringType = parent,
                Body = takes ? null : HandBuiltModel.Block(HandBuiltRefinements.Evaluate(new DefaultExpression(HandBuiltModel.Node(), element))),
            });
        }

        _ = derived ? Derived(parent) : null;
        _ = slots.Closed(parent, view);

        Assert.Equal(copied, Copied(parent));
    }

    private static Field Keep(ClassType owner, IMistType type)
    {
        var field = new Field("Made", type, default, Static) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        return field;
    }

    private static string Emitted(Expression expression)
    {
        var writer = new CSharpWriter();
        BodyEmitter.EmitExpression(expression, writer, new DiagnosticBag());
        return writer.ToString();
    }
}