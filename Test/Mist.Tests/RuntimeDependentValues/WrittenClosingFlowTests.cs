using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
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

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "2")]
public sealed class WrittenClosingFlowTests
{
    private readonly HandBuiltSlots slots = new();

    [Theory]
    [InlineData(2, null)]
    [InlineData(1, "MIST0278")]
    public void AForwardedSlotsOwnRefinementCanProveABoundOnAConstant(int floor, string? diagnostic)
    {
        var caller = HandBuiltModel.Class("Caller<>");
        var capacity = Slot(caller, "N");
        Where(capacity, Compare(ComparisonKind.GreaterThanOrEqual, floor));
        var scope = new TypeScope(null, caller);
        var call = ConstantClosing(capacity, scope);

        Expect(Analyze(HandBuiltModel.Block(call)), diagnostic);
    }

    [Theory]
    [InlineData(2, true, null)]
    [InlineData(1, true, "MIST0278")]
    [InlineData(2, false, "MIST0278")]
    public void AGuardProvesAConstantClosingOnlyOnItsPath(int floor, bool inside, string? diagnostic)
    {
        var caller = HandBuiltSlots.Generic(HandBuiltModel.Class("Caller<>"), "N", slots.ZeroOrPositive);
        var capacity = caller.TypeParametersList[0];
        var call = ConstantClosing(capacity, new TypeScope(null, caller));
        var test = slots.Refinements.Binary(Read(capacity), BinaryOperatorKind.GreaterThanOrEqual, slots.Refinements.Literal(floor));
        var branch = new IfStatement(test, inside ? HandBuiltModel.Block(call) : HandBuiltModel.Block(), null);

        Expect(Analyze(inside ? HandBuiltModel.Block(branch) : HandBuiltModel.Block(branch, call)), diagnostic);
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(-1, "MIST0279")]
    public void AGuardCanProveTheOwnContractOfAForwardedSlotInALocalType(int floor, string? diagnostic)
    {
        var caller = HandBuiltModel.Class("Caller<>");
        var length = Slot(caller, "N");
        var target = HandBuiltSlots.Generic(HandBuiltModel.Class("Nonnegative<>"), "Length", slots.ZeroOrPositive);
        var statement = ParsedSyntax.Parse("Nonnegative<N> value;", MistParser.WithPositions.ParseUninitializedVariableDeclaration, "hand-built.mist");
        statement.SetParentLinks();
        var written = statement.Type.First;
        var local = new LocalVariable("value", slots.Closed(target, length)) { DeclarationNode = statement };
        slots.Refinements.Built.Model.ConstructorConstraintClosures.RecordType(target, [length], written, boundIn: new TypeScope(null, caller));
        var guard = slots.Refinements.Binary(Read(length), BinaryOperatorKind.GreaterThanOrEqual, slots.Refinements.Literal(floor));
        var body = HandBuiltModel.Block(new IfStatement(guard, HandBuiltModel.Block(new LocalDeclarationStatement(local, null)), null));

        Expect(Analyze(body), diagnostic);
    }

    [Theory]
    [InlineData(0, false, null)]
    [InlineData(-1, false, "MIST0279")]
    [InlineData(0, true, null)]
    [InlineData(-1, true, "MIST0279")]
    public void ALocalFunctionSignatureUsesTheEnclosingGuardAndWhere(int floor, bool returnsClosing, string? diagnostic)
    {
        var caller = HandBuiltModel.Class("Caller<>");
        var minimum = Slot(caller, "A");
        var length = Slot(caller, "N");
        Where(minimum, Compare(ComparisonKind.LessThanOrEqual, Read(length)));
        var target = HandBuiltSlots.Generic(HandBuiltModel.Class("Nonnegative<>"), "Length", slots.ZeroOrPositive);
        var closed = slots.Closed(target, length);
        var node = ParsedSyntax.Parse(returnsClosing ? "Nonnegative<N> Use() {}" : "int Use(Nonnegative<N> x) {}",
            MistParser.WithPositions.ParseLocalFunctionDeclaration, "hand-built.mist");
        node.SetParentLinks();
        var written = returnsClosing ? node.ReturnType.First : node.Parameters!.Parameter.Type.First;
        var scope = new MemberScope(new TypeScope(null, caller));
        var function = new Method("Use", returnsClosing ? closed : slots.Int,
            returnsClosing ? [] : [new Parameter("x", closed, default)], new MemberModifiers())
        {
            DeclarationNode = node,
            Body = HandBuiltModel.Block(),
            Scope = scope,
        };
        slots.Refinements.Built.Model.ConstructorConstraintClosures.RecordType(target, [length], written, boundIn: scope);
        var guard = slots.Refinements.Binary(Read(minimum), BinaryOperatorKind.GreaterThanOrEqual, slots.Refinements.Literal(floor));
        var declaration = new LocalFunctionStatement(function, returnsClosing ? [] : [new LocalVariable("x", closed)]);

        Expect(Analyze(HandBuiltModel.Block(new IfStatement(guard, HandBuiltModel.Block(declaration), null))), diagnostic);
    }

    [Theory]
    [InlineData(-1, false, false, false, "MIST0279")]
    [InlineData(-1, true, false, false, "MIST0279")]
    [InlineData(0, false, false, false, "MIST0640")]
    [InlineData(0, true, false, false, "MIST0640")]
    [InlineData(0, true, false, true, null)]
    [InlineData(0, true, true, true, null)]
    public void AHoistedCallChecksFitAfterTheWrittenSignature(int floor, bool returnsBeforeDeclaration, bool useRelation, bool matchingArgument, string? diagnostic)
    {
        var caller = HandBuiltModel.Class("Caller<>");
        var length = Slot(caller, "N");
        var minimum = useRelation ? Slot(caller, "Minimum") : length;
        if(useRelation)
        {
            Where(minimum, Compare(ComparisonKind.LessThanOrEqual, Read(length)));
        }

        var target = HandBuiltSlots.Generic(HandBuiltModel.Class("Nonnegative<>"), "Length", slots.ZeroOrPositive);
        var closed = slots.Closed(target, length);
        var node = ParsedSyntax.Parse("int Use(Nonnegative<N> value) {}", MistParser.WithPositions.ParseLocalFunctionDeclaration, "hand-built.mist");
        node.SetParentLinks();
        var parameter = node.Parameters!.Parameter;
        var written = parameter.Type.First;
        var scope = new MemberScope(new TypeScope(null, caller));
        var guard = slots.Refinements.Binary(Read(minimum), BinaryOperatorKind.GreaterThanOrEqual, slots.Refinements.Literal(floor));
        var functionBody = HandBuiltModel.Block();
        if(matchingArgument)
        {
            var creation = new NewExpression(HandBuiltModel.Node(8), closed, [], null, [], null);
            slots.Refinements.Built.Model.ConstructorConstraintClosures.RecordType(target, [length], creation.Node, boundIn: scope);
            var innerGuard = slots.Refinements.Binary(Read(minimum), BinaryOperatorKind.GreaterThanOrEqual, slots.Refinements.Literal(floor));
            functionBody = HandBuiltModel.Block(new IfStatement(innerGuard, HandBuiltModel.Block(HandBuiltRefinements.Evaluate(creation)), null));
        }

        var function = new Method("Use", slots.Int, [new Parameter("value", closed) { DeclarationNode = parameter }], new MemberModifiers())
        {
            DeclarationNode = node,
            Body = functionBody,
            Scope = scope,
        };
        slots.Refinements.Built.Model.ConstructorConstraintClosures.RecordType(target, [length], written, boundIn: scope);
        var declaration = new LocalFunctionStatement(function, [new LocalVariable("value", closed)]);
        var argument = new NewExpression(HandBuiltModel.Node(4), slots.Closed(target, matchingArgument ? length : slots.Literal(0)), [], null, [], null);
        var reference = new MethodReferenceExpression(HandBuiltModel.Node(), function, []);
        var call = new InvocationExpression(HandBuiltModel.Node(), reference, [argument], slots.Int, function, [closed]);
        var branch = returnsBeforeDeclaration ? (Statement)new ReturnStatement(call, slots.Int) : HandBuiltRefinements.Evaluate(call);

        Expect(Analyze(HandBuiltModel.Block(new IfStatement(guard, HandBuiltModel.Block(branch, declaration), null))), diagnostic);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ACallResultRetainsOnlyItsRefusedReturnSlot(bool callBeforeDeclaration, bool otherSlotDiffers)
    {
        var caller = HandBuiltModel.Class("Caller<>");
        var length = Slot(caller, "N");
        var pair = HandBuiltModel.Class("Pair<,>");
        Where(Slot(pair, "First"), Compare(ComparisonKind.Equal, 0));
        _ = Slot(pair, "Second");
        var zero = slots.Literal(0);
        var closed = slots.Closed(pair, length, otherSlotDiffers ? Slot(caller, "M") : zero);
        var node = ParsedSyntax.Parse(otherSlotDiffers ? "Pair<N, M> Make() {}" : "Pair<N, 0> Make() {}",
            MistParser.WithPositions.ParseLocalFunctionDeclaration, "hand-built.mist");
        node.SetParentLinks();
        var written = node.ReturnType.First;
        var scope = new MemberScope(new TypeScope(null, caller));
        var function = new Method("Make", closed, [], new MemberModifiers())
        {
            DeclarationNode = node,
            Body = HandBuiltModel.Block(),
            Scope = scope,
        };
        slots.Refinements.Built.Model.ConstructorConstraintClosures.RecordType(pair, closed.TypeArguments, written, boundIn: scope);
        var declaration = new LocalFunctionStatement(function, []);
        var reference = new MethodReferenceExpression(HandBuiltModel.Node(), function, []);
        var call = new InvocationExpression(HandBuiltModel.Node(4), reference, [], closed, function, []);
        var local = new LocalVariable("value", slots.Closed(pair, zero, zero));
        var store = new LocalDeclarationStatement(local, call);
        var body = callBeforeDeclaration ? HandBuiltModel.Block(store, declaration) : HandBuiltModel.Block(declaration, store);

        var findings = Analyze(body);

        if(otherSlotDiffers)
        {
            Assert.Collection(findings,
                refusal => Assert.Equal("MIST0279", refusal.Number.Value),
                fit =>
                {
                    Assert.Equal("MIST0640", fit.Number.Value);
                    Assert.Contains("'M' and '0'", fit.Message, StringComparison.Ordinal);
                });
        }
        else
        {
            Expect(findings, "MIST0279");
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ASubstitutedCallResultRetainsOnlyItsRefusedReturnSlot(bool nested, bool otherSlotDiffers)
    {
        var destination = Slot(HandBuiltModel.Class("Caller<>"), "M");
        var owner = HandBuiltModel.Class("Owner");
        var scope = new MethodScope(new TypeScope(null, owner));
        var length = new TypeParameter("N", 0, scope, owner) { IsDependent = true, Domain = (MistType)slots.Int };
        scope.DeclareType(length.Name, length);
        var one = slots.Literal(1);
        var target = HandBuiltModel.Class("Nonnegative<>");
        Where(Slot(target, "Length"), Compare(ComparisonKind.GreaterThanOrEqual, 0));
        var open = slots.Closed(target, length);
        var closed = slots.Closed(target, one);
        var wanted = slots.Closed(target, destination);
        var pair = HandBuiltModel.Class("Pair<,>");
        pair.TypeParametersList.Add(new TypeParameter("First", 0, pair.Scope, pair));
        pair.TypeParametersList.Add(new TypeParameter("Second", 1, pair.Scope, pair));
        var node = ParsedSyntax.Parse(nested ? "Pair<Nonnegative<N>, Nonnegative<1>> Make<N: int>() {}" : "Nonnegative<N> Make<N: int>() {}",
            MistParser.WithPositions.ParseMethodDeclaration, "hand-built.mist");
        node.SetParentLinks();
        var returned = (NamedSingleTypeRefSingleTypeRefNode)node.ReturnType.First;
        var written = nested ? ((TypeReferenceTypeArgumentTypeArgumentNode)returned.TypeArgs!.TypeArgument).Type.First : returned;
        var method = new Method("Make", nested ? slots.Closed(pair, open, closed) : open, [], new MemberModifiers())
        {
            DeclarationNode = node,
            Scope = scope,
            DeclaringType = owner,
        };
        length.DeclaringMethod = method;
        method.TypeParametersList.Add(length);
        slots.Refinements.Built.Model.ConstructorConstraintClosures.RecordType(target, [length], written, boundIn: scope);
        var reference = new MethodReferenceExpression(HandBuiltModel.Node(), method, [one]);
        var call = new InvocationExpression(HandBuiltModel.Node(4), reference, [], nested ? slots.Closed(pair, closed, closed) : closed, method, []);
        var local = new LocalVariable("value", nested ? slots.Closed(pair, wanted, otherSlotDiffers ? wanted : closed) : wanted);

        var findings = Analyze(HandBuiltModel.Block(new LocalDeclarationStatement(local, call)));

        if(otherSlotDiffers)
        {
            Assert.Collection(findings,
                refusal => Assert.Equal("MIST0279", refusal.Number.Value),
                fit =>
                {
                    Assert.Equal("MIST0640", fit.Number.Value);
                    Assert.Contains("'1' and 'M'", fit.Message, StringComparison.Ordinal);
                });
        }
        else
        {
            Expect(findings, "MIST0279");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARefusedWrittenClosingDoesNotAlsoOweAFit(bool refusedSource)
    {
        var caller = HandBuiltModel.Class("Caller<>");
        var length = Slot(caller, "N");
        var exact = HandBuiltSlots.Generic(HandBuiltModel.Class("ExactZero<>"), "Length", slots.Int);
        Where(exact.TypeParametersList[0], Compare(ComparisonKind.Equal, 0));
        var declared = HandBuiltModel.Node();
        var written = HandBuiltModel.Node();
        var zero = slots.Literal(0);
        var initializer = new NewExpression(written, slots.Closed(exact, refusedSource ? length : zero), [], null, [], null);
        var local = new LocalVariable("value", slots.Closed(exact, refusedSource ? zero : length)) { DeclarationNode = declared };
        slots.Refinements.Built.Model.ConstructorConstraintClosures.RecordType(exact, [length], refusedSource ? written : declared, boundIn: new TypeScope(null, caller));

        Expect(Analyze(HandBuiltModel.Block(new LocalDeclarationStatement(local, initializer))), "MIST0279");
    }

    [Fact]
    public void RefusingOneWrittenClosingKeepsTheFitCheckAtAProvenClosing()
    {
        var caller = HandBuiltModel.Class("Caller<>");
        var length = Slot(caller, "N");
        var target = HandBuiltSlots.Generic(HandBuiltModel.Class("Nonnegative<>"), "Length", slots.ZeroOrPositive);
        var scope = new TypeScope(null, caller);
        var refused = declaration("first", 4);
        var proven = declaration("second", 8);
        var guard = slots.Refinements.Binary(Read(length), BinaryOperatorKind.GreaterThanOrEqual, slots.Refinements.Literal(0));
        var body = HandBuiltModel.Block(refused, new IfStatement(guard, HandBuiltModel.Block(proven), null));

        Assert.Equal(new[] { "MIST0279", "MIST0640" }, Analyze(body).Select(finding => finding.Number.Value));

        LocalDeclarationStatement declaration(string name, int offset)
        {
            var node = HandBuiltModel.Node(offset);
            var local = new LocalVariable(name, slots.Closed(target, length)) { DeclarationNode = node };
            var initializer = new NewExpression(HandBuiltModel.Node(offset + 1), slots.Closed(target, slots.Literal(0)), [], null, [], null);
            slots.Refinements.Built.Model.ConstructorConstraintClosures.RecordType(target, [length], node, boundIn: scope);
            return new LocalDeclarationStatement(local, initializer);
        }
    }

    [Fact]
    public void RefusingOneWrittenSlotKeepsAnIndependentFitCheck()
    {
        var caller = HandBuiltModel.Class("Caller<>");
        var length = Slot(caller, "N");
        var other = Slot(caller, "M");
        var target = HandBuiltModel.Class("Pair<,>");
        Where(Slot(target, "First"), Compare(ComparisonKind.Equal, 0));
        _ = Slot(target, "Second");
        var zero = slots.Literal(0);
        var node = HandBuiltModel.Node();
        var local = new LocalVariable("value", slots.Closed(target, length, other)) { DeclarationNode = node };
        var initializer = new NewExpression(HandBuiltModel.Node(4), slots.Closed(target, zero, zero), [], null, [], null);
        slots.Refinements.Built.Model.ConstructorConstraintClosures.RecordType(target, [length, other], node, boundIn: new TypeScope(null, caller));

        var findings = Analyze(HandBuiltModel.Block(new LocalDeclarationStatement(local, initializer)));

        Assert.Collection(findings,
            refusal => Assert.Equal("MIST0279", refusal.Number.Value),
            fit =>
            {
                Assert.Equal("MIST0640", fit.Number.Value);
                Assert.Contains("'0' and 'M'", fit.Message, StringComparison.Ordinal);
            });
    }

    [Fact]
    public void ARefusedReturnTypeDoesNotAlsoOweAFit()
    {
        var caller = HandBuiltModel.Class("Caller<>");
        var length = Slot(caller, "N");
        var target = HandBuiltSlots.Generic(HandBuiltModel.Class("ExactZero<>"), "Length", slots.Int);
        Where(target.TypeParametersList[0], Compare(ComparisonKind.Equal, 0));
        var closed = slots.Closed(target, length);
        var declaration = ParsedSyntax.Parse("ExactZero<N> Make() {}", MistParser.WithPositions.ParseMethodDeclaration, "hand-built.mist");
        declaration.SetParentLinks();
        var written = declaration.ReturnType.First;
        var value = new NewExpression(HandBuiltModel.Node(4), slots.Closed(target, slots.Literal(0)), [], null, [], null);
        var method = new Method("Make", closed, [], new MemberModifiers())
        {
            DeclarationNode = declaration,
            Body = HandBuiltModel.Block(new ReturnStatement(value, closed)),
        };
        slots.Refinements.Built.Model.ConstructorConstraintClosures.RecordType(target, [length], written, boundIn: new TypeScope(null, caller));

        Expect(slots.Refinements.Built.Analyze(new RefinementAnalyzer(), method.Body, member: method), "MIST0279");
    }

    [Theory]
    [InlineData(2, false, 0, null)]
    [InlineData(2, true, 0, "MIST0279")]
    [InlineData(3, false, 0, null)]
    [InlineData(3, false, 1, "MIST0279")]
    public void ForwardingUsesEveryEnclosingSlotRelation(int arity, bool swapped, int slack, string? diagnostic)
    {
        var pair = HandBuiltModel.Class("Pair");
        var a = Slot(pair, "A");
        var b = Slot(pair, "B");
        Where(a, new ConjunctionPattern(HandBuiltModel.Node(), slots.Int,
            [Compare(ComparisonKind.GreaterThanOrEqual, 0), Compare(ComparisonKind.LessThanOrEqual, Read(b))]));
        var last = b;
        if(arity == 3)
        {
            last = Slot(pair, "C");
            var limit = slack == 0 ? Read(last)
                : slots.Refinements.Binary(Read(last), BinaryOperatorKind.Add, slots.Refinements.Literal(slack), slots.Int);
            Where(b, Compare(ComparisonKind.LessThanOrEqual, limit));
        }

        var arguments = pair.TypeParametersList.Select(parameter => (IMistType)(swapped && ReferenceEquals(parameter, b) ? a : last)).ToArray();
        var closing = new NewExpression(HandBuiltModel.Node(), slots.Closed(pair, arguments), [], null, [], null);
        slots.Refinements.Built.Model.ConstructorConstraintClosures.RecordType(pair, arguments, closing.Node, boundIn: new TypeScope(null, pair));

        var findings = Analyze(HandBuiltModel.Block(HandBuiltRefinements.Evaluate(closing)));
        Expect(findings, diagnostic);
        if(swapped)
        {
            Assert.Contains("<= B", findings[0].Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(-1, "MIST0279")]
    public void AMethodsWhereCanProveTheOwnersForwardedSlot(int floor, string? diagnostic)
    {
        var owner = HandBuiltModel.Class("Owner<>");
        var outer = Slot(owner, "A");
        var scope = new MethodScope(new TypeScope(null, owner));
        var method = new Method("Read", slots.Int, [], new MemberModifiers()) { Scope = scope, DeclaringType = owner };
        var inner = new TypeParameter("B", 0, scope, owner) { IsDependent = true, Domain = (MistType)slots.Int, DeclaringMethod = method };
        scope.DeclareType(inner.Name, inner);
        method.TypeParametersList.Add(inner);
        Where(inner, new ConjunctionPattern(HandBuiltModel.Node(), slots.Int,
            [Compare(ComparisonKind.GreaterThanOrEqual, floor), Compare(ComparisonKind.LessThanOrEqual, Read(outer))]));
        var target = HandBuiltSlots.Generic(HandBuiltModel.Class("Nonnegative<>"), "Length", slots.ZeroOrPositive);
        var written = new TypeReferenceExpression(HandBuiltModel.Node(), slots.Closed(target, outer));
        slots.Refinements.Built.Model.ConstructorConstraintClosures.RecordType(target, [outer], written.Node, boundIn: scope);

        Expect(Analyze(HandBuiltModel.Block(HandBuiltRefinements.Evaluate(written))), diagnostic);
    }

    [Theory]
    [InlineData(0, false, null)]
    [InlineData(-1, false, "MIST0279")]
    [InlineData(0, true, null)]
    [InlineData(-1, true, "MIST0279")]
    public void AnOrdinaryParameterWhereProvesForwardingInTheSignatureOrNestedBody(int floor, bool nested, string? diagnostic)
    {
        var owner = HandBuiltModel.Class("Owner<>");
        var length = Slot(owner, "N");
        var predicate = new ConjunctionPattern(HandBuiltModel.Node(), slots.Int,
            [Compare(ComparisonKind.GreaterThanOrEqual, floor), Compare(ComparisonKind.LessThanOrEqual, Read(length))]);
        var minimum = new Parameter("minimum", HandBuiltRefinements.RefinePattern(slots.Int, predicate, name: null));
        var scope = new MethodScope(new TypeScope(null, owner)) { Parameters = [minimum] };
        var target = HandBuiltSlots.Generic(HandBuiltModel.Class("Nonnegative<>"), "Length", slots.ZeroOrPositive);
        var closed = slots.Closed(target, length);
        var node = ParsedSyntax.Parse(nested ? "int Read(int minimum) {}" : "Nonnegative<N> Read(int minimum) {}",
            MistParser.WithPositions.ParseMethodDeclaration, "hand-built.mist");
        node.SetParentLinks();
        var written = nested ? HandBuiltModel.Node() : node.ReturnType.First;
        Scope closingScope = scope;
        var body = HandBuiltModel.Block();

        if(nested)
        {
            closingScope = new MemberScope(new BodyScope(scope));
            var creation = new NewExpression(written, closed, [], null, [], null);
            var local = new Method("Use", slots.Int, [], new MemberModifiers())
            {
                Scope = closingScope,
                Body = HandBuiltModel.Block(HandBuiltRefinements.Evaluate(creation)),
            };
            body = HandBuiltModel.Block(new LocalFunctionStatement(local, []));
        }

        var method = new Method("Read", nested ? slots.Int : closed, [minimum], new MemberModifiers())
        {
            Scope = scope,
            DeclaringType = owner,
            DeclarationNode = node,
            Body = body,
        };
        slots.Refinements.Built.Model.ConstructorConstraintClosures.RecordType(target, [length], written, boundIn: closingScope);

        Expect(slots.Refinements.Built.Analyze(new RefinementAnalyzer(), body, owner: owner, member: method), diagnostic);
    }

    [Theory]
    [InlineData(0, false, null)]
    [InlineData(-1, false, "MIST0279")]
    [InlineData(0, true, null)]
    [InlineData(-1, true, "MIST0279")]
    public void NestedBodiesKeepTheGuardOnAForwardedSlot(int floor, bool lambda, string? diagnostic)
    {
        var owner = HandBuiltModel.Class("Owner<>");
        var length = Slot(owner, "N");
        var scope = new TypeScope(null, owner);
        var creation = ForwardedClosing(length, scope);
        var guard = slots.Refinements.Binary(Read(length), BinaryOperatorKind.GreaterThanOrEqual, slots.Refinements.Literal(floor));
        var nested = HandBuiltModel.Block(new ReturnStatement(creation, creation.Type));
        var function = new Method("Read", creation.Type, [], new MemberModifiers()) { Body = nested };
        var inside = lambda
            ? HandBuiltModel.Block(HandBuiltRefinements.Evaluate(new LambdaExpression(HandBuiltModel.Node(), [], null, nested, false, new FunctionType([], creation.Type))))
            : HandBuiltModel.Block(new LocalFunctionStatement(function, []), HandBuiltRefinements.Evaluate(Call(function)));

        Expect(Analyze(HandBuiltModel.Block(new IfStatement(guard, inside, null))), diagnostic);
    }

    [Theory]
    [InlineData(2, null)]
    [InlineData(1, "MIST0278")]
    public void AHoistedConstantClosingCombinesTheGuardAndSiblingWhere(int floor, string? diagnostic)
    {
        var owner = HandBuiltModel.Class("Owner<>");
        var minimum = Slot(owner, "A");
        var capacity = Slot(owner, "B");
        Where(minimum, Compare(ComparisonKind.LessThanOrEqual, Read(capacity)));
        var closing = ConstantClosing(capacity, new TypeScope(null, owner));
        var guard = slots.Refinements.Binary(Read(minimum), BinaryOperatorKind.GreaterThanOrEqual, slots.Refinements.Literal(floor));
        var function = new Method("Read", slots.Int, [], new MemberModifiers()) { Body = HandBuiltModel.Block(closing) };
        var inside = HandBuiltModel.Block(new ReturnStatement(Call(function), slots.Int), new LocalFunctionStatement(function, []));

        Expect(Analyze(HandBuiltModel.Block(new IfStatement(guard, inside, null))), diagnostic);
    }

    [Theory]
    [InlineData(false, false, null)]
    [InlineData(false, true, null)]
    [InlineData(true, false, "MIST0279")]
    [InlineData(true, true, "MIST0279")]
    public void AHoistedBodyRequiresTheGuardAtEveryEntry(bool early, bool viaSibling, string? diagnostic)
    {
        var owner = HandBuiltModel.Class("Owner<>");
        var length = Slot(owner, "N");
        var creation = ForwardedClosing(length, new TypeScope(null, owner));
        var function = new Method("Read", creation.Type, [], new MemberModifiers()) { Body = HandBuiltModel.Block(new ReturnStatement(creation, creation.Type)) };
        var sibling = new Method("Sibling", creation.Type, [], new MemberModifiers()) { Body = HandBuiltModel.Block(new ReturnStatement(Call(function), creation.Type)) };
        var negative = slots.Refinements.Binary(Read(length), BinaryOperatorKind.LessThan, slots.Refinements.Literal(0));
        var guard = new IfStatement(negative, HandBuiltModel.Block(new ReturnStatement(slots.Refinements.Literal(-1), slots.Int)), null);
        var call = HandBuiltRefinements.Evaluate(Call(viaSibling ? sibling : function));
        var after = HandBuiltRefinements.Evaluate(Call(function));
        var body = HandBuiltModel.Block(early ? call : guard, early ? guard : call, after,
            new LocalFunctionStatement(sibling, []), new LocalFunctionStatement(function, []));

        Expect(Analyze(body), diagnostic);
    }

    [Theory]
    [InlineData(false, RelayEntry.AfterReturn, null)]
    [InlineData(false, RelayEntry.DeadDelegate, null)]
    [InlineData(false, RelayEntry.UncalledChild, null)]
    [InlineData(false, RelayEntry.DirectCall, "MIST0279")]
    [InlineData(false, RelayEntry.LiveDelegate, "MIST0279")]
    [InlineData(false, RelayEntry.CalledChild, "MIST0279")]
    [InlineData(true, RelayEntry.AfterReturn, null)]
    [InlineData(true, RelayEntry.DeadDelegate, null)]
    [InlineData(true, RelayEntry.UncalledChild, null)]
    [InlineData(true, RelayEntry.DirectCall, "MIST0278")]
    [InlineData(true, RelayEntry.LiveDelegate, "MIST0278")]
    [InlineData(true, RelayEntry.CalledChild, "MIST0278")]
    public void AHoistedBodyOnlyUsesReachableTransitiveEntries(bool constant, RelayEntry entry, string? diagnostic)
    {
        var owner = HandBuiltModel.Class("Owner<>");
        var minimum = Slot(owner, "A");
        var capacity = Slot(owner, "B");
        Where(minimum, Compare(ComparisonKind.LessThanOrEqual, Read(capacity)));
        var scope = new TypeScope(null, owner);
        var closing = constant ? ConstantClosing(capacity, scope) : HandBuiltRefinements.Evaluate(ForwardedClosing(capacity, scope));
        var read = new Method("Read", slots.Int, [], new MemberModifiers()) { Body = HandBuiltModel.Block(closing) };
        var finish = new ReturnStatement(slots.Refinements.Literal(0), slots.Int);
        var reference = HandBuiltRefinements.Evaluate(new FunctionReferenceExpression(HandBuiltModel.Node(), null, read, new FunctionType([], slots.Int)));
        var call = new ReturnStatement(Call(read), slots.Int);
        var child = new Method("Child", slots.Int, [], new MemberModifiers()) { Body = HandBuiltModel.Block(call) };
        var declareChild = new LocalFunctionStatement(child, []);
        var relayBody = entry switch
        {
            RelayEntry.AfterReturn => HandBuiltModel.Block(finish, call),
            RelayEntry.DeadDelegate => HandBuiltModel.Block(finish, reference),
            RelayEntry.UncalledChild => HandBuiltModel.Block(declareChild, finish),
            RelayEntry.DirectCall => HandBuiltModel.Block(call),
            RelayEntry.LiveDelegate => HandBuiltModel.Block(reference, finish),
            RelayEntry.CalledChild => HandBuiltModel.Block(declareChild, new ReturnStatement(Call(child), slots.Int)),
            _ => throw new ArgumentOutOfRangeException(nameof(entry)),
        };
        var relay = new Method("Relay", slots.Int, [], new MemberModifiers()) { Body = relayBody };
        var guard = slots.Refinements.Binary(Read(minimum), BinaryOperatorKind.GreaterThanOrEqual, slots.Refinements.Literal(2));
        var body = HandBuiltModel.Block(new LocalFunctionStatement(relay, []), HandBuiltRefinements.Evaluate(Call(relay)),
            new IfStatement(guard, HandBuiltModel.Block(new ReturnStatement(Call(read), slots.Int), new LocalFunctionStatement(read, [])), null));

        Expect(Analyze(body), diagnostic);
    }

    public enum RelayEntry
    {
        AfterReturn,
        DeadDelegate,
        UncalledChild,
        DirectCall,
        LiveDelegate,
        CalledChild,
    }

    [Theory]
    [InlineData(0, true, false, null)]
    [InlineData(-1, true, false, "MIST0279")]
    [InlineData(0, false, false, "MIST0279")]
    [InlineData(0, true, true, "MIST0279")]
    public void AnEnclosingWhereSharesOnlyReadonlyValueParametersAcrossDeclarations(int floor, bool readOnly, bool byRef, string? diagnostic)
    {
        var owner = HandBuiltModel.Class("Owner<>");
        var length = Slot(owner, "N");
        var bound = new Parameter("b", slots.Int, new ParameterModifier(readOnly, byRef, OwnershipKind.Unrestricted, byRef ? ByRefDirection.In : ByRefDirection.None));
        var predicateLocal = new LocalVariable(bound.Name, bound.Type) { Parameter = bound };
        var entryContract = new ConjunctionPattern(HandBuiltModel.Node(), slots.Int,
            [Compare(ComparisonKind.GreaterThanOrEqual, floor), Compare(ComparisonKind.LessThanOrEqual, HandBuiltRefinements.Read(predicateLocal))]);
        var minimum = new Parameter("a", HandBuiltRefinements.RefinePattern(slots.Int, entryContract, name: null));
        var outer = new MethodScope(new TypeScope(null, owner)) { Parameters = [minimum, bound] };
        var captured = new LocalVariable(bound.Name, bound.Type) { Parameter = bound };
        var nestedContract = new ConjunctionPattern(HandBuiltModel.Node(), slots.Int,
            [Compare(ComparisonKind.GreaterThanOrEqual, HandBuiltRefinements.Read(captured)), Compare(ComparisonKind.LessThanOrEqual, Read(length))]);
        var input = new Parameter("c", HandBuiltRefinements.RefinePattern(slots.Int, nestedContract, name: null));
        var inner = new MemberScope(new BodyScope(outer)) { Parameters = [input] };
        var creation = ForwardedClosing(length, inner);
        var local = new Method("Use", slots.Int, [input], new MemberModifiers())
        {
            Body = HandBuiltModel.Block(HandBuiltRefinements.Evaluate(creation)),
            Scope = inner,
        };
        var declaration = new LocalFunctionStatement(local, [new LocalVariable(input.Name, input.Type) { Parameter = input }]);
        var body = readOnly ? HandBuiltModel.Block(declaration) : HandBuiltModel.Block(
            HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(HandBuiltRefinements.Read(captured), slots.Refinements.Literal(-5))), declaration);

        Expect(Analyze(body), diagnostic);
    }

    private NewExpression ForwardedClosing(TypeParameter argument, Scope scope)
    {
        var target = HandBuiltSlots.Generic(HandBuiltModel.Class("Nonnegative<>"), "Length", slots.ZeroOrPositive);
        var creation = new NewExpression(HandBuiltModel.Node(), slots.Closed(target, argument), [], null, [], null);
        slots.Refinements.Built.Model.ConstructorConstraintClosures.RecordType(target, [argument], creation.Node, boundIn: scope);
        return creation;
    }

    private static InvocationExpression Call(Method function)
    {
        var reference = new MethodReferenceExpression(HandBuiltModel.Node(), function, []);
        return new InvocationExpression(HandBuiltModel.Node(), reference, [], function.ReturnType, function, []);
    }

    private ExpressionStatement ConstantClosing(TypeParameter capacity, Scope scope)
    {
        var buffer = HandBuiltModel.Class("Buffer<>");
        var limit = Slot(buffer, "Capacity");
        var methodScope = new MethodScope(new TypeScope(null, buffer)) { IsStatic = true };
        var method = new Method("FromSource", slots.Int, [], new MemberModifiers { IsStatic = true }) { Scope = methodScope, DeclaringType = buffer };
        var size = new TypeParameter("SourceSize", 0, methodScope, buffer) { IsDependent = true, Domain = (MistType)slots.Int, DeclaringMethod = method };
        method.TypeParametersList.Add(size);
        Where(size, Compare(ComparisonKind.LessThanOrEqual, Read(limit)));
        var argument = slots.Literal(2);
        var reference = new MethodReferenceExpression(HandBuiltModel.Node(), method, [argument]);
        var written = new InvocationExpression(HandBuiltModel.Node(), reference, [], slots.Int, method, []);
        var closing = TypeSubstitution.Empty.With(limit, capacity).With(size, argument);
        slots.Refinements.Built.Model.ConstructorConstraintClosures.RecordMethod(method, [argument], closing, written.Node, scope);
        return HandBuiltRefinements.Evaluate(written);
    }

    private TypeParameter Slot(MemberType owner, string name)
    {
        var slot = new TypeParameter(name, owner.TypeParametersList.Count, owner.Scope, owner) { IsDependent = true, Domain = (MistType)slots.Int };
        owner.TypeParametersList.Add(slot);
        return slot;
    }

    private ComparisonPattern Compare(ComparisonKind kind, object bound)
    {
        return slots.Refinements.Compare(slots.Int, kind, bound);
    }

    private static void Where(TypeParameter slot, Pattern refinement)
    {
        slot.Refinement = refinement;
        slot.RefinementNode = refinement.Node;
    }

    private static TypeReferenceExpression Read(TypeParameter slot)
    {
        return new TypeReferenceExpression(HandBuiltModel.Node(), slot);
    }

    private IReadOnlyList<Diagnostic> Analyze(Block body)
    {
        return slots.Refinements.Built.Analyze(new RefinementAnalyzer(), body);
    }

    private static void Expect(IReadOnlyList<Diagnostic> findings, string? diagnostic)
    {
        if(diagnostic is null)
        {
            Assert.Empty(findings);
        }
        else
        {
            Assert.Equal(diagnostic, Assert.Single(findings).Number.Value);
        }
    }
}