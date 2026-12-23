using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.FrameFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class FrameEscapeSiteTests
{
    private readonly FrameFragments f = new();

    [Theory]
    [InlineData("holder-local")]
    [InlineData("holder-built-at-the-return")]
    [InlineData("holder-reassigned-from-a-heap-span-is-still-stack-bound")]
    public void AHolderOfStackMemoryIsRefusedAtTheReturn(string shape)
    {
        var st = Local("st", f.Span);
        var h = Local("h", f.Holder);
        var body = shape switch
        {
            "holder-local" => HandBuiltModel.Block(Declare(st, f.Stackalloc()), Declare(h, f.NewHolder(Ref(st))), Return(Ref(h, 37))),
            "holder-built-at-the-return" => HandBuiltModel.Block(Declare(st, f.Stackalloc()), Return(f.NewHolder(Ref(st), 37))),
            _ => HandBuiltModel.Block(
                Declare(st, f.Stackalloc()), Declare(h, f.NewHolder(Ref(st))),
                Run(Assign(Ref(h), f.NewHolder(Ref(Parameter("p", f.Span))))), Return(Ref(h, 37))),
        };

        AssertSite(f.Model.Analyze(new EscapeAnalyzer(), body), "MIST0265", "This 'Holder' refers to stackalloc memory");
    }

    [Fact]
    public void AStackSpanBoundByAPatternIsRefusedWhereTheBindingIsReturned()
    {
        var st = Local("st", f.Span);
        var three = Local("three", f.Span);
        var test = new IsPatternExpression(
            HandBuiltModel.Node(), Ref(st), new ProgramModel.Model.Patterns.TypeTestPattern(HandBuiltModel.Node(), f.Span, three), f.Model.Type("Boolean"));
        var body = HandBuiltModel.Block(Declare(st, f.Stackalloc()), new IfStatement(test, HandBuiltModel.Block(Return(Ref(three, 37))), null));

        AssertSite(f.Model.Analyze(new EscapeAnalyzer(), body), "MIST0265", "This 'Span");
    }

    // A switch arm's binding aliases the scrutinee as an `is` binding does (stack-only-types Requirement 8.1-8.2),
    // so returning the arm's binding returns the stack memory the scrutinee was declared from.
    [Fact]
    public void AStackSpanBoundByASwitchArmIsRefusedWhereTheArmReturnsIt()
    {
        var st = Local("st", f.Span);
        var three = Local("three", f.Span);
        var arm = new SwitchArm(
            HandBuiltModel.Node(), new ProgramModel.Model.Patterns.TypeTestPattern(HandBuiltModel.Node(), f.Span, three), null, Ref(three));
        var body = HandBuiltModel.Block(Declare(st, f.Stackalloc()), Return(new SwitchExpression(HandBuiltModel.Node(37), Ref(st), [arm], f.Span)));

        AssertSite(f.Model.Analyze(new EscapeAnalyzer(), body), "MIST0265", "This 'Span");
    }

    // A ref-struct foreach variable is drawn from its collection, as a match enumerated from a span
    // is (stack-only-types Requirement 8.2/8.4), so it carries the frame the collection was built from.
    [Fact]
    public void ARefStructForEachVariableDrawnFromStackMemoryIsRefusedWhereTheLoopReturnsIt()
    {
        AssertSite(f.Model.Analyze(new EscapeAnalyzer(), LoopReturningItsVariable(stackBacked: true)), "MIST0265", "This 'Holder' refers to stackalloc memory");
    }

    // The same loop over a caller's span returns nothing tied to this frame (stack-only-types Requirement 8.6).
    [Fact]
    public void ARefStructForEachVariableDrawnFromACallersSpanIsAdmittedWhereTheLoopReturnsIt()
    {
        Assert.Empty(f.Model.Analyze(new EscapeAnalyzer(), LoopReturningItsVariable(stackBacked: false)));
    }

    [Fact]
    public void ALambdaResultOverItsOwnStackMemoryIsRefused()
    {
        var lambda = new LambdaExpression(
            HandBuiltModel.Node(), [], f.Stackalloc(37), null, false, f.Model.Interner.GetOrCreateFunctionType([], f.Span));

        AssertSite(f.Model.Analyze(new EscapeAnalyzer(), Run(lambda)), "MIST0265", "This 'Span");
    }

    [Theory]
    [InlineData("heap-declared-local", "local 'heap'")]
    [InlineData("parameter", "parameter 'p'")]
    [InlineData("field-of-this", "field 'Data' of 'this'")]
    [InlineData("field-of-a-heap-holder", "field 'Data' of local 'h'")]
    public void StackMemoryStoredWhereItOutlivesTheFrameIsRefusedAtTheValue(string shape, string destination)
    {
        var st = Local("st", f.Span);
        var heap = Local("heap", f.Span);
        var h = Local("h", f.Holder);
        Expression target = shape switch
        {
            "heap-declared-local" => Ref(heap),
            "parameter" => Ref(Parameter("p", f.Span)),
            "field-of-this" => new FieldReferenceExpression(HandBuiltModel.Node(), f.Data),
            _ => Member(Ref(h), f.Data),
        };
        var body = HandBuiltModel.Block(
            Declare(st, f.Stackalloc()),
            Declare(heap, Ref(Parameter("q", f.Span))),
            Declare(h, f.NewHolder(Ref(Parameter("r", f.Span)))),
            Run(Assign(target, Ref(st, 37))));

        AssertSite(f.Model.Analyze(new EscapeAnalyzer(), body), "MIST0266", $"cannot be stored in {destination}:");
    }

    [Theory]
    [InlineData("assigned", "inner local", "local 's'")]
    [InlineData("assigned", "copy of the inner view", "local 's'")]
    [InlineData("assigned", "outer local", null)]
    [InlineData("assigned", "scoped inner local", null)]
    [InlineData("assigned", "inner stack memory", null)]
    [InlineData("swapped", "copy of the inner view", "local 's'")]
    [InlineData("assigned to a field", "inner local", "field 'Data' of local 'h'")]
    [InlineData("assigned to a field", "outer local", null)]
    public void AViewOfAnInnerBlocksStorageIsNotStoredWhereItOutlivesTheBlock(string store, string viewed, string? destination)
    {
        var (outer, inner) = (Local("c", f.Point), Local("e", f.Point));
        var (s, copy, h) = (Local("s", f.Span), Local("t", f.Span), Local("h", f.Holder));
        var given = Ref(viewed.Contains("outer", StringComparison.Ordinal) ? outer : inner, 37);
        Expression value = viewed switch
        {
            "copy of the inner view" => Ref(copy, 37),
            "inner stack memory" => f.Stackalloc(37),
            _ => View(given, viewed.StartsWith("scoped", StringComparison.Ordinal)),
        };
        Expression stored = store switch
        {
            "swapped" => new SwapExpression(HandBuiltModel.Node(), Ref(s), value, f.Span),
            "assigned to a field" => Assign(Member(Ref(h), f.Data), value),
            _ => Assign(Ref(s), value),
        };
        var body = HandBuiltModel.Block(
            Declare(outer, HandBuiltModel.Literal(f.Point)), Declare(s, View(Ref(outer))), Declare(h, f.NewHolder(View(Ref(outer)))),
            HandBuiltModel.Block(Declare(inner, HandBuiltModel.Literal(f.Point)), Declare(copy, View(Ref(inner))), Run(stored)));

        var findings = f.Model.Analyze(new EscapeAnalyzer(), body);

        if(destination is null)
        {
            Assert.Empty(findings);
        }
        else
        {
            AssertSite(findings, "MIST0266", $"refers to local 'e', so it cannot be stored in {destination}:");
        }
    }

    [Fact]
    public void ALambdaStoresAViewOfWhatItCapturesFromAnInnerBlock()
    {
        var (captured, s) = (Local("c", f.Point), Local("s", f.Span));
        var body = HandBuiltModel.Block(Declare(s, f.Stackalloc()), Run(Assign(Ref(s), View(Ref(captured)))));
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], null, body, false, f.Model.Interner.GetOrCreateFunctionType([], f.Integer));

        Assert.Empty(f.Model.Analyze(new EscapeAnalyzer(), HandBuiltModel.Block(HandBuiltModel.Block(Declare(captured, HandBuiltModel.Literal(f.Point)), Run(lambda)))));
    }

    private InvocationExpression View(Expression given, bool isScoped = false)
    {
        var parameter = new Parameter("c", f.Point, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref, isScoped));
        return Call(new Method("View", f.Span, [parameter], new MemberModifiers { IsStatic = true }), null, 37, given);
    }

    [Theory]
    [InlineData(false, false, true, true)]
    [InlineData(true, false, true, true)]
    [InlineData(false, true, true, false)]
    [InlineData(true, true, true, false)]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, false)]
    public void OperatorStoresRespectTheDeclarationScope(bool compound, bool frameLocal, bool stackOperand, bool escapes)
    {
        var p = Ref(Parameter("p", f.Span));
        var st = Local("st", f.Span);
        var h = Local("h", f.Holder);
        var operand = stackOperand ? Ref(st) : p;
        var op = new Operator(
            OperatorKind.Plus, f.Holder, [new Parameter("a", f.Holder), new Parameter("b", f.Span)],
            new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Holder };
        var node = HandBuiltModel.Node(37);
        Expression store = compound
            ? new CompoundAssignmentExpression(node, Ref(h), BinaryOperatorKind.Add, operand, f.Holder, op, IncrementForm.None)
            : Assign(Ref(h), new BinaryExpression(node, Ref(h), BinaryOperatorKind.Add, operand, f.Holder) { Operator = op });
        var body = HandBuiltModel.Block(Declare(st, f.Stackalloc()), Declare(h, f.NewHolder(frameLocal ? Ref(st) : p)), Run(store));

        var diagnostics = f.Model.Analyze(new EscapeAnalyzer(), body);
        if(escapes)
        {
            AssertSite(diagnostics, "MIST0266", "This 'Holder' refers to stackalloc memory, so it cannot be stored in local 'h'");
        }
        else
        {
            Assert.Empty(diagnostics);
        }
    }

    [Fact]
    public void StackMemoryLentBesideAHeapHolderTheCallCouldStoreItInIsRefusedAtTheArgument()
    {
        var st = Local("st", f.Span);
        var h = Local("h", f.Holder);
        var body = HandBuiltModel.Block(
            Declare(st, f.Stackalloc()),
            Declare(h, f.NewHolder(Ref(Parameter("p", f.Span)))),
            Run(Call(f.Put, Ref(h), 0, Ref(st, 37))));

        AssertSite(f.Model.Analyze(new EscapeAnalyzer(), body), "MIST0267", "passed to 'Put' alongside local 'h'");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StackMemoryPassedToAReadonlyRefExtensionFollowsTheReceiverPassingMode(bool borrowed)
    {
        var holder = new StructType("Pair", "Probe", new Scope(null), null, null)
        {
            Modifiers = new MemberModifiers { IsRef = true, IsOwned = borrowed },
        };
        var block = SignatureFragments.Extension(holder, out var self);
        var value = new Field("Value", f.Integer, OwnershipKind.Unrestricted, default) { DeclaringType = holder };
        holder.FieldsList.Add(value);
        var cellBody = HandBuiltModel.Block(
            Run(Assign(Member(Ref(self), value), HandBuiltModel.Literal(f.Integer, 1L))),
            Return(new FieldReferenceExpression(HandBuiltModel.Node(), f.Shared), isRef: true));
        var cell = new Method("Cell", f.Integer, [new Parameter("scratch", f.Span)], new MemberModifiers { IsRef = true, ReturnsReadonlyRef = true })
        {
            DeclaringBlock = block,
            Body = cellBody,
        };
        block.MethodsList.Add(cell);

        var scratch = Local("scratch", f.Span);
        var pair = Local("pair", holder);
        var body = HandBuiltModel.Block(
            Declare(pair, Ref(Parameter("p", holder))),
            Declare(scratch, f.Stackalloc()),
            Declare(Local("result", f.Integer), Call(cell, Ref(pair), 0, Ref(scratch, 37))));

        var diagnostics = f.Model.Analyze(new EscapeAnalyzer(),
            [new SourceRoot(body, null, MistAssembly.Synthetic, null), new SourceRoot(cellBody, null, MistAssembly.Synthetic, cell)]);
        if(borrowed)
        {
            AssertSite(diagnostics, "MIST0267", "passed to 'Cell' alongside local 'pair'");
        }
        else
        {
            Assert.Empty(diagnostics);
        }
    }

    [Theory]
    [InlineData("local", "local 'x'")]
    [InlineData("alias-of-a-local", "local 'x'")]
    [InlineData("readonly-alias-of-a-local", "local 'x'")]
    [InlineData("tuple-element", "local 'pair'")]
    [InlineData("value-parameter", "parameter 'p'")]
    [InlineData("element-of-stack-memory", "stackalloc memory")]
    public void AReferenceReturnedToFrameStorageIsRefusedAtTheReturnedValue(string shape, string origin)
    {
        var x = Local("x", f.Integer);
        var alias = new LocalVariable("alias", f.Integer) { IsRef = true, IsReadonly = shape == "readonly-alias-of-a-local" };
        var tuple = new TupleType([f.Integer, f.Integer]);
        var pair = new LocalVariable("pair", tuple);
        var st = Local("st", f.Span);
        var body = shape switch
        {
            "local" => HandBuiltModel.Block(Declare(x, HandBuiltModel.Literal(f.Integer, 1L)), Return(Ref(x, 37), isRef: true)),
            "alias-of-a-local" or "readonly-alias-of-a-local" => HandBuiltModel.Block(
                Declare(x, HandBuiltModel.Literal(f.Integer, 1L)), Declare(alias, Ref(x)), Return(Ref(alias, 37), isRef: true)),
            "tuple-element" => HandBuiltModel.Block(Declare(pair, null), Return(Member(Ref(pair), tuple.PositionalFields[0], 37), isRef: true)),
            "value-parameter" => HandBuiltModel.Block(Return(Ref(Parameter("p", f.Integer), 37), isRef: true)),
            _ => HandBuiltModel.Block(Declare(st, f.Stackalloc()), Return(f.Element(Ref(st), 37), isRef: true)),
        };

        AssertSite(f.Model.Analyze(new EscapeAnalyzer(), body), "MIST0268", $"it refers to {origin},");
    }

    [Theory]
    [InlineData("alias-of-a-class-field")]
    [InlineData("alias-of-a-ref-parameter")]
    [InlineData("static-field")]
    [InlineData("element-of-a-span-parameter")]
    public void AReferenceReturnedToStorageThatOutlivesTheCallIsAdmitted(string shape)
    {
        var alias = Local("alias", f.Integer, isRef: true);
        var body = shape switch
        {
            "alias-of-a-class-field" => HandBuiltModel.Block(
                Declare(alias, Member(Ref(Parameter("box", f.Box)), f.Value)), Return(Ref(alias), isRef: true)),
            "alias-of-a-ref-parameter" => HandBuiltModel.Block(
                Declare(alias, Ref(Parameter("p", f.Integer, byRef: true))), Return(Ref(alias), isRef: true)),
            "static-field" => HandBuiltModel.Block(Return(new FieldReferenceExpression(HandBuiltModel.Node(), f.Shared), isRef: true)),
            _ => HandBuiltModel.Block(Return(f.Element(Ref(Parameter("s", f.Span))), isRef: true)),
        };

        Assert.Empty(f.Model.Analyze(new EscapeAnalyzer(), body));
    }

    [Fact]
    public void FrameBoundValuesUsedWithinTheFrameAreAdmitted()
    {
        var st = Local("st", f.Span);
        var other = Local("other", f.Span);
        var h = Local("h", f.Holder);
        var heap = Local("heap", f.Holder);
        var body = HandBuiltModel.Block(
            Declare(st, f.Stackalloc()),
            Declare(other, f.Stackalloc()),
            Declare(h, f.NewHolder(Ref(st))),
            Run(Assign(Member(Ref(h), f.Data), Ref(other))),
            Run(Call(f.Put, Ref(h), 0, Ref(other))),
            Declare(heap, f.NewHolder(Ref(Parameter("p", f.Span)))),
            Run(Call(f.Look, Ref(heap), 0, Ref(st))),
            Return(Ref(heap)));

        Assert.Empty(f.Model.Analyze(new EscapeAnalyzer(), body));
    }

    [Fact]
    public void AValueThatIsNotALocationDoesNotHaveAReferentLifetime()
    {
        var body = HandBuiltModel.Block(Return(HandBuiltModel.Literal(f.Integer, 5L), isRef: true));

        Assert.Empty(f.Model.Analyze(new EscapeAnalyzer(), body));
    }

    [Theory]
    [InlineData("swapped")]
    [InlineData("replaced")]
    public void StackMemoryStoredByAnExchangeWhereItOutlivesTheFrameIsRefusedAtTheValue(string form)
    {
        var st = Local("st", f.Span);
        var p = Parameter("p", f.Span);
        Expression exchange = form == "swapped"
            ? new SwapExpression(HandBuiltModel.Node(), Ref(p), Ref(st, 37), f.Model.Type("Void"))
            : new ReplaceExpression(HandBuiltModel.Node(), Ref(p), Ref(st, 37), f.Span);

        AssertSite(f.Model.Analyze(new EscapeAnalyzer(), HandBuiltModel.Block(Declare(st, f.Stackalloc()), Run(exchange))), "MIST0266", "cannot be stored in parameter 'p':");
    }

    [Fact]
    public void TwoStackSpansOfOneFrameAreSwapped()
    {
        var st = Local("st", f.Span);
        var other = Local("other", f.Span);
        var body = HandBuiltModel.Block(Declare(st, f.Stackalloc()), Declare(other, f.Stackalloc()), Run(new SwapExpression(HandBuiltModel.Node(), Ref(st), Ref(other), f.Model.Type("Void"))));

        Assert.Empty(f.Model.Analyze(new EscapeAnalyzer(), body));
    }

    // A local function's or async block's body is a frame of its own and is judged where it is declared,
    // so stack memory it returns is refused there (stack-only-types Requirement 8.2) as a lambda's is.
    [Theory]
    [InlineData("local-function")]
    [InlineData("async-block")]
    public void StackMemoryANestedBodyReturnsIsRefusedInsideIt(string nested)
    {
        var st = Local("st", f.Span);
        var inner = HandBuiltModel.Block(Declare(st, f.Stackalloc()), Return(Ref(st, 37)));
        Statement declared = nested == "local-function"
            ? new LocalFunctionStatement(new Method("Make", f.Span, [], default) { Body = inner }, [])
            : Run(new AsyncBlockExpression(HandBuiltModel.Node(), inner, new ClassType("Task<>", "Standard", new Scope(null), null, null), isValueTask: false));

        AssertSite(f.Model.Analyze(new EscapeAnalyzer(), HandBuiltModel.Block(declared)), "MIST0265", "This 'Span");
    }

    // A ref-struct argument passed by writable reference is storage the callee can write the other
    // arguments into, as C#'s method-arguments-must-match rule treats it (Requirement 8.4).
    [Fact]
    public void StackMemoryLentBesideASpanPassedByReferenceIsRefusedAtTheArgument()
    {
        var st = Local("st", f.Span);
        var heap = Local("heap", f.Span);
        var fill = new Method("Fill", f.Model.Type("Void"), [Parameter("into", f.Span, byRef: true).Parameter!, new Parameter("from", f.Span)], new MemberModifiers { IsStatic = true });
        var body = HandBuiltModel.Block(Declare(st, f.Stackalloc()), Declare(heap, Ref(Parameter("p", f.Span))), Run(Call(fill, null, 0, Ref(heap), Ref(st, 37))));

        AssertSite(f.Model.Analyze(new EscapeAnalyzer(), body), "MIST0267", "passed to 'Fill' alongside local 'heap', which 'Fill' could store it in:");
    }

    // A readonly reference cannot be written through, so the callee has nowhere to store the span.
    [Fact]
    public void StackMemoryLentBesideASpanPassedByReadonlyReferenceIsAdmitted()
    {
        var st = Local("st", f.Span);
        var heap = Local("heap", f.Span);
        var into = new Parameter("into", f.Span, new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.In));
        var fill = new Method("Fill", f.Model.Type("Void"), [into, new Parameter("from", f.Span)], new MemberModifiers { IsStatic = true });
        var body = HandBuiltModel.Block(Declare(st, f.Stackalloc()), Declare(heap, Ref(Parameter("p", f.Span))), Run(Call(fill, null, 0, Ref(heap), Ref(st))));

        Assert.Empty(f.Model.Analyze(new EscapeAnalyzer(), body));
    }

    // A struct type that declares no constructor is built by its initializer alone; the fields it is given
    // still carry their frame into the value (Requirement 8.5).
    [Fact]
    public void AHolderInitializedFromStackMemoryWithoutAConstructorIsRefusedWhereItOutlivesTheFrame()
    {
        var st = Local("st", f.Span);
        var h = Local("h", f.Holder);
        var built = new NewExpression(
            HandBuiltModel.Node(37), f.Holder, [], null, [new ObjectInitializerAssignment(HandBuiltModel.Node(), "Data", Ref(st), f.Span, member: new FieldResult(f.Data, f.Holder, []))], null);
        var body = HandBuiltModel.Block(Declare(st, f.Stackalloc()), Declare(h, f.NewHolder(Ref(Parameter("p", f.Span)))), Run(Assign(Ref(h), built)));

        AssertSite(f.Model.Analyze(new EscapeAnalyzer(), body), "MIST0266", "This 'Holder' refers to stackalloc memory, so it cannot be stored in local 'h':");
    }

    // A getter's expression body is what the getter returns (Requirement 8.2).
    [Theory]
    [InlineData("property")]
    [InlineData("indexer")]
    public void AGetterBodyOverItsOwnStackMemoryIsRefused(string accessor)
    {
        var body = f.Stackalloc(37);
        var getter = new PropertyAccessor { ExpressionBody = body };
        object member = accessor == "property"
            ? new Property("Scratch", f.Span, default) { Getter = getter, DeclaringType = f.Holder }
            : new Indexer(f.Span, [new Parameter("i", f.Integer)], default) { Getter = getter, DeclaringType = f.Holder };

        AssertSite(f.Model.Analyze(new EscapeAnalyzer(), body, owner: f.Holder, member: member), "MIST0265", "refers to stackalloc memory, so it cannot be returned");
    }

    [Theory]
    [InlineData("field-of-this", "field 'X'", "the receiver 'this' of struct 'Point'")]
    [InlineData("this", "'this'", "the receiver 'this' of struct 'Point'")]
    [InlineData("element-of-a-held-span", "an element", "stackalloc memory")]
    [InlineData("result-of-a-call", "the result of 'Pick'", "local 'x'")]
    [InlineData("converted-local", "'x'", "local 'x'")]
    public void AReferenceReturnedToFrameStorageIsNamedByWhatIsReturned(string shape, string value, string origin)
    {
        var x = Local("x", f.Integer);
        var st = Local("st", f.Span);
        var h = Local("h", f.Holder);
        var pick = f.RefReturning("Pick", Parameter("a", f.Integer, byRef: true).Parameter!);
        Expression returned = shape switch
        {
            "field-of-this" => new FieldReferenceExpression(HandBuiltModel.Node(37), f.Point.FieldsList[0]),
            "this" => new ThisExpression(HandBuiltModel.Node(37), f.Point),
            "element-of-a-held-span" => f.Element(Member(Ref(h), f.Data), 37),
            "result-of-a-call" => Call(pick, null, 37, Ref(x)),
            _ => new ImplicitConversionExpression(HandBuiltModel.Node(37), Ref(x), f.Integer, []),
        };
        var body = HandBuiltModel.Block(
            Declare(x, HandBuiltModel.Literal(f.Integer, 1L)), Declare(st, f.Stackalloc()), Declare(h, f.NewHolder(Ref(st))), Return(returned, isRef: true));

        AssertSite(f.Model.Analyze(new EscapeAnalyzer(), body), "MIST0268", $"Cannot return {value} by reference: it refers to {origin}, which does not outlive the call.");
    }

    private Block LoopReturningItsVariable(bool stackBacked)
    {
        var matches = new StructType("Matches", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsRef = true } };
        var enumerate = new Method("Enumerate", matches, [new Parameter("s", f.Span)], new MemberModifiers { IsStatic = true });
        var st = Local("st", f.Span);
        var match = Local("match", f.Holder);
        var source = stackBacked ? Ref(st) : Ref(Parameter("p", f.Span));
        var loop = new ForEachStatement(match, Call(enumerate, null, 0, source), HandBuiltModel.Block(Return(Ref(match, 37))));

        return HandBuiltModel.Block(Declare(st, f.Stackalloc()), loop);
    }

    private static void AssertSite(IReadOnlyList<Diagnostic> diagnostics, string expected, string message)
    {
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(expected, diagnostic.Number.Value);
        Assert.Contains(message, diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(38, diagnostic.Position().Start.Column);
    }
}