using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.BindingFragments;
using static Mist.Tests.Helpers.FlagsFragments;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class FlagChangeBindingTests
{
    private readonly FlagsFragments f = new();

    private IMistType Boolean => f.Built.Type("Boolean");

    public FlagChangeBindingTests()
    {
        _ = f.Fragments.Local("on", Boolean);
    }

    [Fact]
    public void AssigningAFlagWritesTheReceiverAndYieldsTheBoolAssigned()
    {
        var write = Change(Local("read", Index(Local("write"))), Local("on"));
        var change = Assert.IsType<FlagChangeExpression>(write.Value);

        Assert.Equal("read", Assert.IsType<LocalReferenceExpression>(write.Target).Local.Name);
        Assert.Equal((BinaryOperatorKind.SetFlags, IncrementForm.None), (write.OperatorKind, write.IncrementForm));
        Assert.Same(Boolean, write.Type);
        Assert.Same(f.Access, write.ResultType);
        Assert.Null(write.Operator);
        Assert.Equal("write", Assert.IsType<LocalReferenceExpression>(change.Flags).Local.Name);
        Assert.Equal("on", Assert.IsType<LocalReferenceExpression>(change.On).Local.Name);
        Assert.Same(f.Access, change.Type);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void TheWriteStaysOfTheRefinedTypeItsTargetHolds()
    {
        var refined = HandBuiltModel.Refined(f.Access, "Reading");
        _ = f.Fragments.Local("reading", refined);

        var write = Change(Local("reading", Index(Literal(Local("write"), Local("read")))), Local("on"));

        Assert.Same(refined, write.Target.Type);
        Assert.Same(f.Access, write.ResultType);
        Assert.Equal(2, Assert.IsType<FlagsLiteralExpression>(Assert.IsType<FlagChangeExpression>(write.Value).Flags).Elements.Count);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void OneValueCanChangeAFlagInTwoVariables()
    {
        var outer = Change(Local("read", Index(Local("write"))), Assign(Local("write", Index(Local("read"))), "=", Local("on")));

        var inner = Assert.IsType<CompoundAssignmentExpression>(Assert.IsType<FlagChangeExpression>(outer.Value).On);
        Assert.Equal("write", Assert.IsType<LocalReferenceExpression>(inner.Target).Local.Name);
        Assert.Same(Boolean, inner.Type);
        Assert.Empty(f.Errors);
    }

    [Theory]
    [InlineData("receiver")]
    [InlineData("index")]
    [InlineData("value")]
    public void AWriteOfWhatAlreadyFailedIsNotASecondMistake(string part)
    {
        _ = f.Fragments.Local("broken", part == "value" ? Boolean : f.Access, failed: true);

        _ = f.Bind(Assign(Local(part == "receiver" ? "broken" : "read", Index(Local(part == "index" ? "broken" : "write"))), "=", Local(part == "value" ? "broken" : "on")));

        Assert.Empty(f.Errors);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASetterThatStoresAnUnknownIsHiddenFromAFlagAsFromAnAssignment(bool stores)
    {
        var box = UnknownViewDecisionTests.Generic("Box", null, "T");
        box.Assembly = f.Built.Model.AddSelfAssembly("Probe");
        var held = new Field("Held", box.TypeParametersList[0], OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = box };
        var storage = new FieldReferenceExpression(HandBuiltModel.Node(), held);
        var marks = new Property("Marks", f.Access, DeclarationFragments.Public)
        {
            DeclaringType = box,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block() },
            Setter = new PropertyAccessor
            {
                Body = stores
                    ? HandBuiltModel.Block(new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), storage, storage, storage.Type)))
                    : HandBuiltModel.Block(),
            },
        };
        box.FieldsList.Add(held);
        box.PropertiesList.Add(marks);
        f.Fragments.Register(box);
        f.Fragments.Builder.StorageWrites.MarkComplete(marks);
        _ = f.Fragments.Local("box", f.Built.Interner.GetOrCreateConstructedType(box, [UnknownType.Instance]));

        _ = f.Bind(Local("box", Member("Marks"), Index(Local("read"))));
        Assert.Empty(f.Errors);
        _ = f.Bind(Assign(Local("box", Member("Marks")), "=", Local("read")));
        var assigned = f.Errors;
        _ = f.Bind(Assign(Local("box", Member("Marks"), Index(Local("read"))), "=", Local("on")));

        Assert.Equal(stores ? ["MIST0395"] : [], assigned);
        Assert.Equal([.. assigned, .. assigned], f.Errors);
    }

    private static PostfixSuffixNode Member(string name)
    {
        var suffix = At<MemberAccessSuffixPostfixSuffixNode>();
        suffix.Name = Token(name);
        return suffix;
    }

    private CompoundAssignmentExpression Change(ExpressionNode target, ExpressionNode value)
    {
        return Assert.IsType<CompoundAssignmentExpression>(f.Bind(Assign(target, "=", value)));
    }
}