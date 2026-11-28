using Mist.Generated;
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
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// <see cref="LocationLimitAnalyzer"/> refuses, once and where it is written, a context value of a <c>linear</c> or
/// <c>affine</c> struct the C# backend cannot hold by location, and a ref struct local or parameter async code would hold
/// across an await; code the backend completes synchronously holds no ref struct across one.
/// </summary>
[Trait("Tier", "2")]
public sealed class LocationLimitAnalyzerTests
{
    private static readonly IMistType Void = HandBuiltModel.Struct("Void");

    private static readonly LifetimeFragments Tasks = new();

    [Theory]
    [InlineData("an async member", new[] { "MIST0581" })]
    [InlineData("a synchronous member", new string[0])]
    [InlineData("an async lambda in a synchronous member", new[] { "MIST0581" })]
    [InlineData("a synchronous lambda in an async member", new string[0])]
    [InlineData("an async local function in a synchronous member", new[] { "MIST0581" })]
    [InlineData("a synchronous local function in an async member", new string[0])]
    [InlineData("an async block in a synchronous member", new[] { "MIST0581" })]
    [InlineData("an async member using it only before the await", new[] { "MIST0581" })]
    [InlineData("an async member holding a task it awaits after the last use", new[] { "MIST0581" })]
    [InlineData("an async member enclosing it in braces that end before the await", new string[0])]
    [InlineData("an async member declaring it in a for loop that awaits", new[] { "MIST0581" })]
    [InlineData("an async member declaring it in a for loop that does not await", new string[0])]
    public void ARefStructLocalWhoseScopeReachesAnAwaitIsRefusedInAsyncCode(string site, string[] expected)
    {
        var lease = Disciplined(HandBuiltModel.Struct("Lease"), isRef: true);
        var l = Local("l", lease);
        var look = Static("Look", Void, Parameter("l", lease, OwnershipKind.Unrestricted));
        var t = Local("t", Tasks.Task);
        Statement[] held = site switch
        {
            "an async member using it only before the await" => [Declare(l, New(lease)), Run(Call(look, Ref(l))), Run(Awaited(Produced()))],
            "an async member enclosing it in braces that end before the await" => [HandBuiltModel.Block(Declare(l, New(lease)), Run(Call(look, Ref(l)))), Run(Awaited(Produced()))],
            "an async member declaring it in a for loop that awaits" => [new ForStatement(Declare(l, New(lease)), null, null, HandBuiltModel.Block(Run(Awaited(Produced())), Run(Call(look, Ref(l)))))],
            "an async member declaring it in a for loop that does not await" => [new ForStatement(Declare(l, New(lease)), null, null, HandBuiltModel.Block(Run(Call(look, Ref(l))))), Run(Awaited(Produced()))],
            "an async member holding a task it awaits after the last use" => [Declare(l, New(lease)), Declare(t, Produced()), Run(Call(look, Ref(l))), Run(Awaited(Ref(t)))],
            _ => [Declare(l, New(lease)), Run(Awaited(Produced())), Run(Call(look, Ref(l)))],
        };
        var inner = HandBuiltModel.Block(held);
        var asynchronous = site.StartsWith("an async member", StringComparison.Ordinal) || site.EndsWith("in an async member", StringComparison.Ordinal);
        var body = site switch
        {
            _ when site.Contains("lambda", StringComparison.Ordinal)
                => HandBuiltModel.Block(Run(new LambdaExpression(HandBuiltModel.Node(), [], null, inner, false, Void) { IsAsync = site.StartsWith("an async", StringComparison.Ordinal) })),
            _ when site.Contains("local function", StringComparison.Ordinal)
                => HandBuiltModel.Block(new LocalFunctionStatement(
                    new Method("K", Void, [], new MemberModifiers { IsAsync = site.StartsWith("an async", StringComparison.Ordinal) }) { Body = inner }, [])),
            _ when site.Contains("block", StringComparison.Ordinal) => HandBuiltModel.Block(Run(new AsyncBlockExpression(HandBuiltModel.Node(), inner, Tasks.Task, isValueTask: false))),
            _ => inner,
        };
        var member = new Method("Run", Void, [], DeclarationFragments.Public with { IsStatic = true, IsAsync = asynchronous }) { Body = body };

        Assert.Equal(expected, Numbers(new HandBuiltModel().Analyze(new LocationLimitAnalyzer(), body, member: member)));
    }

    [Theory]
    [InlineData("read after the await", new[] { "MIST0581" })]
    [InlineData("read in the statement that awaits", new[] { "MIST0581" })]
    [InlineData("read in a loop that awaits", new[] { "MIST0581" })]
    [InlineData("read only before the await", new string[0])]
    [InlineData("declared in a for loop read after an await in its body", new[] { "MIST0581" })]
    [InlineData("declared in a for loop that awaits after it", new string[0])]
    public void ARefStructLocalThatIsNeitherLinearNorAffineIsRefusedOnlyWhereItIsReadAcrossAnAwait(string shape, string[] expected)
    {
        var view = HandBuiltModel.Struct("View");
        view.Modifiers = new MemberModifiers { IsRef = true };
        var v = Local("v", view);
        var look = Static("Look", Void, Parameter("v", view, OwnershipKind.Unrestricted));
        var both = Static("Both", Void, Parameter("v", view, OwnershipKind.Unrestricted), Parameter("t", Void, OwnershipKind.Unrestricted));
        var condition = Local("c", HandBuiltModel.Struct("Boolean"));
        Statement[] statements = shape switch
        {
            "read after the await" => [Declare(v, New(view)), Run(Awaited(Produced())), Run(Call(look, Ref(v)))],
            "read in the statement that awaits" => [Declare(v, New(view)), Run(Call(both, Ref(v), Awaited(Produced())))],
            "read in a loop that awaits" => [Declare(v, New(view)), new WhileStatement(Ref(condition), HandBuiltModel.Block(Run(Call(look, Ref(v))), Run(Awaited(Produced()))))],
            "read only before the await" => [Declare(v, New(view)), Run(Call(look, Ref(v))), Run(Awaited(Produced()))],
            "declared in a for loop read after an await in its body" => [new ForStatement(Declare(v, New(view)), null, null, HandBuiltModel.Block(Run(Awaited(Produced())), Run(Call(look, Ref(v)))))],
            _ => [new ForStatement(Declare(v, New(view)), null, null, HandBuiltModel.Block(Run(Call(look, Ref(v))))), Run(Awaited(Produced()))],
        };
        var body = HandBuiltModel.Block(statements);
        var member = new Method("Run", Void, [], DeclarationFragments.Public with { IsStatic = true, IsAsync = true }) { Body = body };

        Assert.Equal(expected, Numbers(new HandBuiltModel().Analyze(new LocationLimitAnalyzer(), body, member: member)));
    }

    [Theory]
    [InlineData(true, true, new[] { "MIST0581" })]
    [InlineData(true, false, new string[0])]
    [InlineData(false, true, new string[0])]
    public void AnAsyncMemberCannotTakeARefStructParameter(bool isRef, bool asynchronous, string[] expected)
    {
        var holder = Class("Program", new MemberModifiers { Accessibility = Accessibility.Public });
        var lease = Disciplined(HandBuiltModel.Struct("Lease"), isRef);
        var burn = new Method("Burn", Void, [Parameter("l", lease, OwnershipKind.Owned)], DeclarationFragments.Public with { IsStatic = true, IsAsync = asynchronous })
        {
            DeclaringType = holder,
            Body = HandBuiltModel.Block(),
            DeclarationNode = HandBuiltModel.Node(),
        };
        holder.MethodsList.Add(burn);

        Assert.Equal(expected, Numbers(new HandBuiltModel().Analyze(new LocationLimitAnalyzer(), types: [holder])));
    }

    [Theory]
    [InlineData("a construction", "linear struct", new string[0])]
    [InlineData("a local", "linear struct", new[] { "MIST0582" })]
    [InlineData("a local", "owned struct", new string[0])]
    [InlineData("a local", "owned struct holding an owned class", new[] { "MIST0582" })]
    [InlineData("a construction", "owned struct holding an owned class", new string[0])]
    [InlineData("a construction", "linear ref struct", new[] { "MIST0582" })]
    public void AWithIsRefusedWhereTheBackendCannotInstallItsValueByLocation(string value, string type, string[] expected)
    {
        var installed = type switch
        {
            "linear struct" => Disciplined(HandBuiltModel.Struct("Grip"), isRef: false),
            "linear ref struct" => Disciplined(HandBuiltModel.Struct("Lease"), isRef: true),
            "owned struct holding an owned class" => Holding(new StructType("Car", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
            {
                Modifiers = DeclarationFragments.Public with { IsOwned = true },
            }),
            _ => HandBuiltModel.OwnedStruct("Gauge"),
        };
        var q = Local("q", installed);
        var body = value == "a local"
            ? HandBuiltModel.Block(Declare(q, New(installed)), new WithBlockStatement(Ref(q), HandBuiltModel.Block()))
            : HandBuiltModel.Block(new WithBlockStatement(New(installed), HandBuiltModel.Block()));

        Assert.Equal(expected, Numbers(new HandBuiltModel().Analyze(new LocationLimitAnalyzer(), body)));
    }

    [Theory]
    [InlineData(true, new[] { "MIST0582" })]
    [InlineData(false, new string[0])]
    public void AContextClauseOfALinearRefStructIsRefusedWhereItIsDeclared(bool isRef, string[] expected)
    {
        var holder = Class("Program", new MemberModifiers { Accessibility = Accessibility.Public });
        var read = new Method("Read", Void, [], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = holder, Body = HandBuiltModel.Block(), DeclarationNode = HandBuiltModel.Node() };
        read.ContextBindingsList.Add(new ContextBinding(Disciplined(HandBuiltModel.Struct("Lease"), isRef), "g"));
        holder.MethodsList.Add(read);

        Assert.Equal(expected, Numbers(new HandBuiltModel().Analyze(new LocationLimitAnalyzer(), types: [holder])));
    }

    [Theory]
    [InlineData(false, new[] { "MIST0582" })]
    [InlineData(true, new string[0])]
    public void AContextClauseOfALinearTypeParameterIsRefusedUnlessItIsAClass(bool isClass, string[] expected)
    {
        var holder = Class("Program", new MemberModifiers { Accessibility = Accessibility.Public });
        var read = new Method("Read", Void, [], DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = holder, Body = HandBuiltModel.Block(), DeclarationNode = HandBuiltModel.Node() };
        var open = new TypeParameter("T", 0, new Scope(null), null) { DeclaringMethod = read };
        open.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Linear));
        if(isClass)
        {
            open.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Class));
        }

        read.ContextBindingsList.Add(new ContextBinding(open, "g"));
        holder.MethodsList.Add(read);

        Assert.Equal(expected, Numbers(new HandBuiltModel().Analyze(new LocationLimitAnalyzer(), types: [holder])));
    }

    private static InvocationExpression Produced()
    {
        var work = Tasks.Producing(Tasks.Task);
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), work), [], work.ReturnType, work, []);
    }

    private static InvocationExpression Awaited(Expression task)
    {
        var drop = ((ClassType)((ConstructedType)task.Type).Definition).MethodsList.Single(method => method.Name == "Drop");
        return new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), task, "Drop", drop.ReturnType), [], drop.ReturnType, drop, []);
    }

    private static StructType Holding(StructType holder)
    {
        var engine = Class("Engine", new MemberModifiers { IsOwned = true });
        _ = Hold(engine, "Rpm", Void);
        _ = Hold(holder, "E", engine);
        return holder;
    }

    private static StructType Disciplined(StructType type, bool isRef)
    {
        type.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear, IsRef = isRef };
        return type;
    }

    private static string[] Numbers(IReadOnlyList<Mist.Common.Diagnostics.Diagnostic> found)
    {
        return [.. found.Select(diagnostic => diagnostic.Number.Value)];
    }
}