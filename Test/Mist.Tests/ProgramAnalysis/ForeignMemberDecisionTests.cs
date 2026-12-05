using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirement 11: which members .NET declares, and the tier an argument passed to one is taken at.
/// </summary>
[Trait("Tier", "1")]
public sealed class ForeignMemberDecisionTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("a .NET-projected method", true)]
    [InlineData("an intrinsic method", true)]
    [InlineData("a method of an intrinsic type", true)]
    [InlineData("a method of a type of the ambient assembly", true)]
    [InlineData("an instance member of Standard's universal extension block", true)]
    [InlineData("a member of a program's own universal extension block", false)]
    [InlineData("a Mist method", false)]
    [InlineData("a Mist method with a node-less parameter", false)]
    [InlineData("an element indexer", false)]
    [InlineData("a .NET-projected indexer", true)]
    [InlineData("a .NET-projected property", true)]
    [InlineData("a .NET-projected field", true)]
    [InlineData("a tuple element", false)]
    public void ForeignIsReadFromTheMemberAndItsDeclaringType(string member, bool foreign)
    {
        var host = HandBuiltModel.Class("Host");
        var intrinsic = HandBuiltModel.Class("Text");
        intrinsic.Modifiers = new MemberModifiers { IsIntrinsic = true };
        var ambient = HandBuiltModel.Class("Registry");
        ambient.Assembly = MistAssembly.Ambient;
        var array = new ClassType("Array<,>", "Standard", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };

        object found = member switch
        {
            "a .NET-projected method" => Method(new MemberModifiers { IsClrProjected = true }, host),
            "an intrinsic method" => Method(new MemberModifiers { IsIntrinsic = true }, host),
            "a method of an intrinsic type" => Method(default, intrinsic),
            "a method of a type of the ambient assembly" => Method(default, ambient),
            "an instance member of Standard's universal extension block" => Universal(MistAssemblyKind.Standard),
            "a member of a program's own universal extension block" => Universal(MistAssemblyKind.Self),
            "a Mist method" => Method(default, host, new Parameter("e", f.Engine) { DeclarationNode = DeclarationFragments.At<ParameterNode>() }),
            "a Mist method with a node-less parameter" => Method(default, host, new Parameter("e", f.Engine)),
            "an element indexer" => new Indexer(f.Engine, [new Parameter("i", f.Int32)], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = array },
            "a .NET-projected indexer" => new Indexer(f.Engine, [new Parameter("i", f.Int32)], new MemberModifiers { IsClrProjected = true }) { DeclaringType = host },
            "a .NET-projected property" => new Property("Value", f.Engine, new MemberModifiers { IsClrProjected = true }) { DeclaringType = host },
            "a .NET-projected field" => new Field("Value", f.Engine, OwnershipKind.Unrestricted, new MemberModifiers { IsClrProjected = true }) { DeclaringType = host },
            _ => Tuple(f.Engine, f.Int32).PositionalFields[0],
        };

        Assert.Equal(foreign, ForeignMembers.Is(found));
    }

    [Theory]
    [InlineData("an object parameter", OwnershipKind.Owned, false)]
    [InlineData("a generic parameter", OwnershipKind.Owned, false)]
    [InlineData("an in parameter", OwnershipKind.Owned, false)]
    [InlineData("a ref parameter", OwnershipKind.Unrestricted, true)]
    [InlineData("an out parameter", OwnershipKind.Unrestricted, true)]
    [InlineData("a parameter of a Mist callee", OwnershipKind.Unrestricted, false)]
    [InlineData("a value that can be copied", OwnershipKind.Unrestricted, false)]
    public void AnOwnedValuePassedToADotNetParameterIsMovedIntoIt(string parameter, OwnershipKind tier, bool byReference)
    {
        var item = new TypeParameter("T", 0, new Scope(null), null);
        var (declared, argument) = parameter switch
        {
            "a generic parameter" => (new Parameter("item", item), Ref(Local("e", f.Engine))),
            "an in parameter" => (new Parameter("item", f.Engine, new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.In)), Ref(Local("e", f.Engine))),
            "a ref parameter" => (new Parameter("item", f.Engine, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref)), Ref(Local("e", f.Engine))),
            "an out parameter" => (new Parameter("item", f.Engine, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Out)), Ref(Local("e", f.Engine))),
            "a value that can be copied" => (new Parameter("item", f.Model.Type("Object")), (Expression)HandBuiltModel.Literal(f.Int32, 1)),
            _ => (new Parameter("item", f.Model.Type("Object")), Ref(Local("e", f.Engine))),
        };
        var callee = Method(new MemberModifiers { IsStatic = true, IsClrProjected = parameter != "a parameter of a Mist callee" }, HandBuiltModel.Class("Api"), declared);

        var taken = ForeignMembers.Taken(declared, callee, argument, f.Clones());

        Assert.Equal((tier, byReference), (taken.Ownership, taken.IsRef));
        Assert.Equal(declared.Modifier.Direction, taken.Direction);
    }

    [Theory]
    [InlineData("a switch with an owned arm", OwnershipKind.Owned)]
    [InlineData("a coalesce with an owned operand", OwnershipKind.Owned)]
    [InlineData("a switch of copyable values", OwnershipKind.Unrestricted)]
    public void ASelectionPassedToADotNetParameterIsAMoveWhereAnyLeafIsAnOwnedValue(string selection, OwnershipKind tier)
    {
        var top = f.Model.Type("Object");
        var declared = new Parameter("item", top);
        var callee = Method(new MemberModifiers { IsStatic = true, IsClrProjected = true }, HandBuiltModel.Class("Api"), declared);
        var one = HandBuiltModel.Literal(f.Int32, 1);
        Expression argument = selection switch
        {
            "a switch with an owned arm" => Choice(top, Ref(Local("e", f.Engine)), one),
            "a coalesce with an owned operand" => new CoalesceExpression(HandBuiltModel.Node(), Ref(Local("o", top)), Ref(Local("e", f.Engine)), top),
            _ => Choice(top, one, HandBuiltModel.Literal(f.Int32, 2)),
        };

        Assert.Equal(tier, ForeignMembers.Taken(declared, callee, argument, f.Clones()).Ownership);
    }

    [Theory]
    [InlineData(true, OwnershipKind.Unrestricted, true)]
    [InlineData(false, OwnershipKind.Owned, false)]
    public void AnOwnedValueWrittenRefToADotNetInParameterStaysAReference(bool writtenRef, OwnershipKind tier, bool byReference)
    {
        var declared = new Parameter("item", f.Engine, new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.In));
        var callee = Method(new MemberModifiers { IsStatic = true, IsClrProjected = true }, HandBuiltModel.Class("Api"), declared);

        var taken = ForeignMembers.Taken(declared, callee, Ref(Local("e", f.Engine)), f.Clones(), writtenRef);

        Assert.Equal((tier, byReference), (taken.Ownership, taken.IsRef));
    }

    [Theory]
    [InlineData("a .NET ValueTask of a copyable result", true)]
    [InlineData("a .NET ValueTask of an owned result", false)]
    [InlineData("a .NET ValueTask of a container of owned results", false)]
    [InlineData("a Mist ValueTask of a copyable result", false)]
    [InlineData("a .NET Task of a copyable result", false)]
    public void OnlyADotNetValueTaskWhoseResultHoldsNoOwnedValueIsFresh(string result, bool fresh)
    {
        var valueTask = Task("ValueTask<>", SubstructuralDiscipline.Linear);
        var shelf = f.Model.Interner.GetOrCreateConstructedType(f.Shelf, [f.Engine]);
        var produced = result switch
        {
            "a .NET ValueTask of an owned result" => f.Model.Interner.GetOrCreateConstructedType(valueTask, [f.Engine]),
            "a .NET ValueTask of a container of owned results" => f.Model.Interner.GetOrCreateConstructedType(valueTask, [shelf]),
            "a .NET Task of a copyable result" => f.Model.Interner.GetOrCreateConstructedType(Task("Task<>", SubstructuralDiscipline.Relevant), [f.Int32]),
            _ => f.Model.Interner.GetOrCreateConstructedType(valueTask, [f.Int32]),
        };
        var member = Method(new MemberModifiers { IsStatic = true, IsClrProjected = !result.StartsWith("a Mist", StringComparison.Ordinal) }, HandBuiltModel.Class("Api"));

        Assert.Equal(fresh, ForeignMembers.ReturnsFreshTask(member, produced, f.Clones()));
    }

    [Theory]
    [InlineData("ValueTask<>", "Drop", true)]
    [InlineData("Task<>", "Drop", false)]
    [InlineData("ValueTask<>", "AsTask", false)]
    public void OnlyAValueTasksOwnDropSuppliesItsContract(string task, string name, bool supplies)
    {
        var declaring = Task(task, SubstructuralDiscipline.Linear);
        var member = new Method(name, f.Int32, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = declaring };

        Assert.Equal(supplies, ForeignMembers.SuppliesContract(member));
    }

    [Theory]
    [InlineData("a .NET-projected property", true)]
    [InlineData("a .NET-projected indexer", true)]
    [InlineData("a Mist property", false)]
    [InlineData("a field", false)]
    [InlineData("an intrinsic collection's indexer", true)]
    [InlineData("an array element", false)]
    public void ADotNetSetterIsAParameterAndAFieldIsNot(string target, bool setter)
    {
        var host = HandBuiltModel.Class("Host");
        var receiver = Ref(Local("h", host));
        var list = new ClassType(target == "an array element" ? "Array<,>" : "List<>", "Standard", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
        list.IndexersList.Add(new Indexer(f.Model.Type("Object"), [new Parameter("i", f.Int32)], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = list });
        Expression written = target switch
        {
            "an intrinsic collection's indexer" or "an array element" => new IndexExpression(HandBuiltModel.Node(), Ref(Local("l", list)), HandBuiltModel.Literal(f.Int32, 0), f.Model.Type("Object")),
            "a .NET-projected property" => new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Value", f.Engine,
                member: new PropertyResult(new Property("Value", f.Engine, new MemberModifiers { IsClrProjected = true }) { DeclaringType = host }, host, [])),
            "a .NET-projected indexer" => new IndexExpression(HandBuiltModel.Node(), receiver, HandBuiltModel.Literal(f.Int32, 0), f.Engine)
            {
                Indexer = new Indexer(f.Engine, [new Parameter("i", f.Int32)], new MemberModifiers { IsClrProjected = true }) { DeclaringType = host },
            },
            "a Mist property" => new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Value", f.Engine,
                member: new PropertyResult(new Property("Value", f.Engine, default) { DeclaringType = host }, host, [])),
            _ => Access(receiver, new Field("Value", f.Engine, OwnershipKind.Unrestricted, new MemberModifiers { IsClrProjected = true }) { DeclaringType = host }),
        };

        Assert.Equal(setter, ForeignMembers.Setter(written) is not null);
    }

    private ClassType Task(string name, SubstructuralDiscipline discipline)
    {
        var task = f.Model.Type(name);
        task.Modifiers = new MemberModifiers { IsIntrinsic = true, Discipline = discipline };
        return task;
    }

    private SwitchExpression Choice(IMistType type, Expression first, Expression second)
    {
        return new SwitchExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(f.Int32, 0), [
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null), null, first),
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null), null, second)], type);
    }

    private static Method Method(MemberModifiers modifiers, MemberType owner, params Parameter[] parameters)
    {
        return new Method("Take", owner, [.. parameters], modifiers) { DeclaringType = owner };
    }

    private Method Universal(MistAssemblyKind kind)
    {
        var assembly = new AssemblyScope(new ProgramScope(f.Model.Model), new MistAssembly("Owner", kind), f.Model.Model, new DiagnosticBag());
        var block = new ExtensionBlock("self", "Standard", new ExtensionScope(new FileScope(assembly, f.Model.Model, new DiagnosticBag())), null)
        {
            ResolvedReceiverType = UnknownType.Instance,
        };

        return new Method("ToString", f.Model.Type("String"), [], DeclarationFragments.Public) { DeclaringBlock = block, Body = HandBuiltModel.Block() };
    }
}