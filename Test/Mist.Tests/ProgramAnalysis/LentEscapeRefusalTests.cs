using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LendFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class LentEscapeRefusalTests
{
    private readonly LendFragments f = new();

    [Theory]
    [InlineData("S1", "store borrowed 'x' in parameter 'slot', which its caller holds")]
    [InlineData("S2", "store frozen 'x' in parameter 'slot', which its caller holds")]
    [InlineData("S3", "store readonly ref 'x' in parameter 'slot', which its caller holds")]
    [InlineData("S4", "store borrowed 'x' in parameter 'slot', which its caller holds")]
    [InlineData("S8", "store borrowed 'x' in an element of 'a'")]
    [InlineData("S12", "store borrowed 'x' in parameter 'slot', which its caller holds")]
    [InlineData("S13", "store borrowed 'o' in parameter 'slot', which its caller holds")]
    [InlineData("array literal", "store borrowed 'x' in an array")]
    [InlineData("deconstructed", "store borrowed 'x' in parameter 'slot', which its caller holds")]
    [InlineData("reassigned alias", "store borrowed 'x' in parameter 'slot', which its caller holds")]
    [InlineData("pattern", "store borrowed 'x' in parameter 'slot', which its caller holds")]
    [InlineData("coalescing", "store borrowed 'x' in parameter 'slot', which its caller holds")]
    [InlineData("owned field of a lent holder", "store borrowed 'p' in parameter 'slot', which its caller holds")]
    [InlineData("captured outer local", "store borrowed 'x' in 'kept', declared outside this closure")]
    [InlineData("captured outer local through an alias", "store borrowed 'x' in 'kept', declared outside this closure")]
    [InlineData("local outliving the lend's block", "store borrowed 'o' in 'kept', declared outside the block that holds 'o'")]
    [InlineData("local a closure captures", "store borrowed 'x' in 't', which a closure captures")]
    [InlineData("local outliving the lend's enclosing block", "store borrowed 'o' in 'kept', declared outside the block that holds 'o'")]
    [InlineData("ref local naming a local outliving the lend's block", "store borrowed 'o' in 'kept', declared outside the block that holds 'o'")]
    [InlineData("inferred loan of an owned local", "store readonly ref 'y' in parameter 'slot', which its caller holds")]
    public void ALentValueCannotGetOut(string program, string message)
    {
        var (root, owner, member) = Program(program);

        var diagnostic = Assert.Single(f.Analyze(new OwnershipAnalyzer(), root, owner, member));

        Assert.Equal("MIST0508", diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
        Assert.StartsWith($"Cannot {message}:", diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("S7", "parameter 'item'")]
    [InlineData("constructor argument", "parameter 'p'")]
    [InlineData("chain argument", "parameter 'p'")]
    [InlineData("frozen chain argument", "parameter 'p'")]
    [InlineData("collection element", "parameter 'item'")]
    [InlineData("params argument", "parameter 'rest'")]
    public void ALeasePassedToDotNetIsAMoveTheLeaseCannotMake(string program, string destination)
    {
        var (root, owner, member) = Program(program);

        var diagnostic = Assert.Single(f.Analyze(new OwnershipAnalyzer(), root, owner, member));

        Assert.Equal("MIST0264", diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
        Assert.Contains($"owned {destination}", diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("S9")]
    [InlineData("S10")]
    public void ALentValueStoredInAnOwnedFieldIsAMoveTheLeaseCannotMake(string program)
    {
        var (root, owner, member) = Program(program);

        var diagnostic = Assert.Single(f.Analyze(new OwnershipAnalyzer(), root, owner, member));

        Assert.Equal("MIST0264", diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
        Assert.Contains("owned field 'X'", diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("C1")]
    [InlineData("C2")]
    [InlineData("C3")]
    [InlineData("clone")]
    [InlineData("alias given a fresh value")]
    [InlineData("frozen and readonly ref re-lends")]
    [InlineData("ref parameter")]
    [InlineData("chain argument lent on")]
    [InlineData("local declared inside the closure")]
    [InlineData("alias in the lend's block")]
    [InlineData("lambda capturing an unrelated local")]
    [InlineData("collection element lent on")]
    [InlineData("local declared in a block inside the lend's")]
    [InlineData("bare ref parameter stored")]
    public void ALentValueStaysAdmittedWhereItIsOnlyLentOnOrRead(string program)
    {
        var (root, owner, member) = Program(program);

        Assert.Empty(f.Analyze(new OwnershipAnalyzer(), root, owner, member));
    }

    [Fact]
    public void ALentValueGivenToAnOwnedInitializerMemberIsRefusedOnceAsAMoveAndNotAsAnEscape()
    {
        var x = Parameter("x", f.Box, Tier("borrowed"));
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), "Kept", Ref(x, 37), f.Box, member: new FieldResult(f.Kept, f.Holder, []));
        var keeper = Local("Keep", f.Model.Type("Void"), HandBuiltModel.Block(Run(new NewExpression(HandBuiltModel.Node(), f.Holder, [], null, [entry], []))), x);

        var diagnostic = Assert.Single(f.Analyze(new OwnershipAnalyzer(), HandBuiltModel.Block(keeper)));

        Assert.Equal("MIST0264", diagnostic.Number.Value);
    }

    private static MemberModifiers Native => new() { IsClrProjected = true };

    private Method NativeAdd()
    {
        return new Method("Add", f.Model.Type("Void"), [new Parameter("item", f.Box)], Native) { DeclaringType = f.Boxes };
    }

    private static InvocationExpression LendingSlot(Method method, Expression value, Expression slot)
    {
        var callee = new FunctionReferenceExpression(HandBuiltModel.Node(), null, method, method.ReturnType);
        return new InvocationExpression(HandBuiltModel.Node(), callee, [value, slot], method.ReturnType, method, [.. method.ParametersList.Select(parameter => parameter.Type)])
        {
            WrittenRef = [false, true],
        };
    }

    private (object Root, MistType? Owner, object? Member) Program(string program)
    {
        var tier = program switch { "S2" or "frozen chain argument" => "frozen", "S3" => "readonly ref", "bare ref parameter stored" => "ref", _ => "borrowed" };
        var x = Parameter("x", f.Box, Tier(tier));
        var slot = Parameter("slot", f.Box, Tier("borrowed ref"));
        var held = Ref(slot);
        Block keep;
        var extra = new List<LocalVariable>();
        var functions = new List<Statement>();
        switch(program)
        {
            case "S1" or "S2" or "S3" or "S12":
                extra.Add(slot);
                keep = HandBuiltModel.Block(Run(Store(held, Ref(x, 37))));
                break;
            case "S4":
                var y = new LocalVariable("y", f.Box) { InfersOwnership = true };
                extra.Add(slot);
                keep = HandBuiltModel.Block(Declare(y, Ref(x)), Run(Store(held, Ref(y, 37))));
                break;
            case "S7":
                var list = Member(f.Hook, "L", f.Boxes, isStatic: true);
                keep = HandBuiltModel.Block(Run(Call(NativeAdd(), Static(list), 0, Ref(x, 37))));
                break;
            case "S8":
                var a = Parameter("a", f.BoxArray, default);
                extra.Add(a);
                keep = HandBuiltModel.Block(Run(Store(f.Element(Ref(a)), Ref(x, 37))));
                break;
            case "S9" or "S10":
                var w = HandBuiltModel.OwnedClass("W");
                var field = Member(w, "X", f.Box);
                var body = HandBuiltModel.Block(Run(Store(new FieldReferenceExpression(HandBuiltModel.Node(), field), Ref(x, 37))));
                object declared = program == "S9"
                    ? new Constructor("W", w, [x.Parameter!], default) { Body = body, DeclaringType = w }
                    : new Method("Keep", f.Model.Type("Void"), [x.Parameter!], default) { Body = body, DeclaringType = w };
                return (body, w, declared);
            case "S13":
                var b13 = new LocalVariable("b", f.Box) { Ownership = OwnershipKind.Owned };
                var o = new LocalVariable("o", f.Box) { Ownership = OwnershipKind.Borrowed };
                return (HandBuiltModel.Block(Local("Keep", f.Model.Type("Void"), HandBuiltModel.Block(Declare(b13, Fresh(f.Box)), Declare(o, Ref(b13)), Run(Store(held, Ref(o, 37)))), slot)), null, null);
            case "array literal":
                keep = HandBuiltModel.Block(Run(new ArrayLiteralExpression(HandBuiltModel.Node(), f.Box, [Ref(x, 37)], f.BoxArray)));
                break;
            case "deconstructed":
                var tuple = f.Model.Type("(Box, Int32)");
                var first = new LocalVariable("y", f.Box);
                var second = new LocalVariable("n", f.Int32);
                var literal = new TupleLiteralExpression(HandBuiltModel.Node(), [Ref(x), HandBuiltModel.Literal(f.Int32, 1L)], [null, null], tuple);
                extra.Add(slot);
                keep = HandBuiltModel.Block(new TupleDeconstructionStatement([first, second], literal), Run(Store(held, Ref(first, 37))));
                break;
            case "reassigned alias" or "alias given a fresh value":
                var alias = new LocalVariable("y", f.Box);
                var given = program == "reassigned alias" ? (Expression)Ref(x) : Fresh(f.Box);
                var initial = program == "reassigned alias" ? (Expression)Fresh(f.Box) : Ref(x);
                extra.Add(slot);
                keep = HandBuiltModel.Block(Declare(alias, initial), Run(Store(Ref(alias), given)), Run(Store(held, Ref(alias, 37))));
                break;
            case "pattern":
                var bound = new LocalVariable("y", f.Box);
                var test = new IsPatternExpression(HandBuiltModel.Node(), Ref(x), new TypeTestPattern(HandBuiltModel.Node(), f.Box, bound), f.Model.Type("Boolean"));
                extra.Add(slot);
                keep = HandBuiltModel.Block(new IfStatement(test, HandBuiltModel.Block(Run(Store(held, Ref(bound, 37)))), null));
                break;
            case "coalescing":
                extra.Add(slot);
                keep = HandBuiltModel.Block(Run(new AssignmentExpression(HandBuiltModel.Node(), held, Ref(x, 37), f.Box, isCoalescing: true)));
                break;
            case "owned field of a lent holder":
                var lent = Parameter("p", f.Holder, Tier("borrowed"));
                x = lent;
                extra.Add(slot);
                keep = HandBuiltModel.Block(Run(Store(held, Access(Ref(lent), f.Kept, 37))));
                break;
            case "constructor argument":
                var made = HandBuiltModel.Class("W");
                var constructor = new Constructor("W", made, [new Parameter("p", f.Box)], Native) { DeclaringType = made };
                keep = HandBuiltModel.Block(Run(Fresh(made, constructor, 0, Ref(x, 37))));
                break;
            case "chain argument" or "frozen chain argument" or "chain argument lent on":
                var based = HandBuiltModel.Class("W");
                var lentOn = program == "chain argument lent on";
                var chainTarget = new Constructor("W", based, [new Parameter("p", f.Box, lentOn ? Tier("borrowed") : default)], lentOn ? default : Native) { DeclaringType = based };
                var chainArgument = Ref(x, 37);
                return (chainArgument, based, Chained(HandBuiltModel.Class("W2"), chainTarget, [x], chainArgument));
            case "captured outer local" or "captured outer local through an alias" or "local declared inside the closure":
                var outerKept = new LocalVariable("kept", f.Box);
                var throughLocal = new LocalVariable("y", f.Box);
                var insideLocal = new LocalVariable("t", f.Box);
                Statement[] stores = program switch
                {
                    "captured outer local" => [Run(Store(Ref(outerKept), Ref(x, 37)))],
                    "captured outer local through an alias" => [Declare(throughLocal, Ref(x)), Run(Store(Ref(outerKept), Ref(throughLocal, 37)))],
                    _ => [Declare(insideLocal, Fresh(f.Box)), Run(Store(Ref(insideLocal), Ref(x)))],
                };
                var capturing = Local("Keep", f.Model.Type("Void"), HandBuiltModel.Block(stores), isStatic: false, x);
                return (HandBuiltModel.Block(Declare(outerKept, Fresh(f.Box)), capturing), null, null);
            case "local outliving the lend's block" or "alias in the lend's block":
                var lends = new LocalVariable("b", f.Box) { Ownership = OwnershipKind.Owned };
                var borrowed = new LocalVariable("o", f.Box) { Ownership = OwnershipKind.Borrowed };
                var outerLocal = new LocalVariable("kept", f.Box);
                var innerLocal = new LocalVariable("t", f.Box);
                var lentBlock = program == "local outliving the lend's block"
                    ? HandBuiltModel.Block(Declare(borrowed, Ref(lends)), Run(Store(Ref(outerLocal), Ref(borrowed, 37))))
                    : HandBuiltModel.Block(Declare(borrowed, Ref(lends)), Declare(innerLocal, Fresh(f.Box)), Run(Store(Ref(innerLocal), Ref(borrowed))));
                return (HandBuiltModel.Block(Declare(lends, Fresh(f.Box)), Declare(outerLocal, Fresh(f.Box)), lentBlock), null, null);
            case "local a closure captures":
                var seen = new LocalVariable("t", f.Box);
                keep = HandBuiltModel.Block(Declare(seen, Fresh(f.Box)), Run(f.Lambda(Access(Ref(seen), f.V))), Run(Store(Ref(seen), Ref(x, 37))));
                break;
            case "lambda capturing an unrelated local":
                var viewer = new LocalVariable("y", f.Box);
                keep = HandBuiltModel.Block(Declare(viewer, Fresh(f.Box)), Run(f.Lambda(Access(Ref(viewer, 37), f.V))));
                break;
            case "collection element" or "collection element lent on":
                var adds = program == "collection element" ? NativeAdd()
                    : new Method("Add", f.Model.Type("Void"), [new Parameter("item", f.Box, Tier("borrowed"))], default) { DeclaringType = f.Boxes };
                var element = new ObjectInitializerAssignment(HandBuiltModel.Node(), null, Ref(x, 37), f.Box, add: adds);
                keep = HandBuiltModel.Block(Run(new NewExpression(HandBuiltModel.Node(), f.Boxes, [], null, [element], [])));
                break;
            case "params argument":
                var log = new Method("Log", f.Model.Type("Void"), [new Parameter("first", f.Box), new Parameter("rest", f.BoxArray) { IsFlattened = true }], new MemberModifiers { IsStatic = true, IsClrProjected = true });
                keep = HandBuiltModel.Block(Run(Call(log, null, 0, Fresh(f.Box), Fresh(f.Box), Ref(x, 37))));
                break;
            case "local outliving the lend's enclosing block" or "ref local naming a local outliving the lend's block" or "local declared in a block inside the lend's":
                var owner = new LocalVariable("b", f.Box) { Ownership = OwnershipKind.Owned };
                var lentLocal = new LocalVariable("o", f.Box) { Ownership = OwnershipKind.Borrowed };
                var longer = new LocalVariable("kept", f.Box);
                var through = new LocalVariable("r", f.Box) { IsRef = true };
                var shorter = new LocalVariable("t", f.Box);
                var heldBlock = program switch
                {
                    "local outliving the lend's enclosing block" => HandBuiltModel.Block(HandBuiltModel.Block(Declare(lentLocal, Ref(owner)), Run(Store(Ref(longer), Ref(lentLocal, 37))))),
                    "ref local naming a local outliving the lend's block" => HandBuiltModel.Block(Declare(lentLocal, Ref(owner)), Declare(through, Ref(longer)), Run(Store(Ref(through), Ref(lentLocal, 37)))),
                    _ => HandBuiltModel.Block(Declare(lentLocal, Ref(owner)), HandBuiltModel.Block(Declare(shorter, Fresh(f.Box)), Run(Store(Ref(shorter), Ref(lentLocal))))),
                };
                return (HandBuiltModel.Block(Declare(owner, Fresh(f.Box)), Declare(longer, Fresh(f.Box)), heldBlock), null, null);
            case "inferred loan of an owned local":
                var lending = new LocalVariable("b", f.Box) { Ownership = OwnershipKind.Owned };
                var loan = new LocalVariable("y", f.Box) { InfersOwnership = true };
                return (HandBuiltModel.Block(Local("Keep", f.Model.Type("Void"), HandBuiltModel.Block(
                    Declare(lending, Fresh(f.Box)), Declare(loan, Ref(lending)), Run(Store(held, Ref(loan, 37))),
                    Run(Store(Access(Ref(lending), f.V), HandBuiltModel.Literal(f.Int32, 1L)))), slot)), null, null);
            case "bare ref parameter stored":
                extra.Add(slot);
                keep = HandBuiltModel.Block(Run(Store(held, Ref(x))));
                break;
            case "C1":
                keep = HandBuiltModel.Block(Run(Store(Access(Ref(x), f.V), HandBuiltModel.Literal(f.Int32, 5L))), Declare(new LocalVariable("n", f.Int32) { InfersOwnership = true }, Access(Ref(x), f.V)));
                break;
            case "C2":
                var inner = Parameter("y", f.Box, Tier("borrowed"));
                var lend = Local("Inner", f.Model.Type("Void"), HandBuiltModel.Block(Run(Store(Access(Ref(inner), f.V), HandBuiltModel.Literal(f.Int32, 4L)))), inner);
                functions.Add(lend);
                keep = HandBuiltModel.Block(Run(Call(lend.Function, null, 0, Ref(x))));
                break;
            case "C3":
                extra.Add(slot);
                keep = HandBuiltModel.Block(Run(Store(Access(held, f.V), Access(Ref(x), f.V))));
                break;
            case "clone":
                extra.Add(slot);
                keep = HandBuiltModel.Block(Run(Store(held, new CloneExpression(HandBuiltModel.Node(), Ref(x)))));
                break;
            case "frozen and readonly ref re-lends":
                var frozen = Parameter("y", f.Box, Tier("frozen"));
                var view = Parameter("z", f.Box, Tier("readonly ref"));
                var freeze = Local("Freeze", f.Model.Type("Void"), HandBuiltModel.Block(), frozen);
                var look = Local("Look", f.Model.Type("Void"), HandBuiltModel.Block(), view);
                functions.AddRange([freeze, look]);
                keep = HandBuiltModel.Block(Run(Call(freeze.Function, null, 0, Ref(x))), Run(Call(look.Function, null, 0, Ref(x))));
                break;
            default:
                var swap = new Method("Swap", f.Model.Type("Void"), [new Parameter("y", f.Box, Tier("ref"))], Native with { IsStatic = true });
                keep = HandBuiltModel.Block(Run(Call(swap, null, 0, Ref(x))));
                break;
        }

        var keeper = Local("Keep", f.Model.Type("Void"), keep, [x, .. extra]);
        var lender = new LocalVariable("b", f.Box) { Ownership = OwnershipKind.Owned };
        if(program == "S12")
        {
            var owned = Parameter("b", f.Box, Tier("owned"));
            var outerSlot = Parameter("outer", f.Box, Tier("borrowed ref"));
            var outer = Local("Outer", f.Model.Type("Void"), HandBuiltModel.Block(Run(LendingSlot(keeper.Function, Ref(owned), Ref(outerSlot)))), owned, outerSlot);
            var top = new LocalVariable("t", f.Box) { Ownership = OwnershipKind.Owned };
            return (HandBuiltModel.Block([.. functions, keeper, outer, Declare(top, Fresh(f.Box)), Run(LendingSlot(outer.Function, Fresh(f.Box), Ref(top)))]), null, null);
        }

        return (HandBuiltModel.Block([.. functions, keeper, Declare(lender, Fresh(f.Box))]), null, null);
    }
}