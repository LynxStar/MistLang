using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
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
using static Mist.Tests.Helpers.DeclarationTierFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class DeclarationTierSiteTests
{
    private static readonly MemberModifiers Static = DeclarationFragments.Public with { IsStatic = true };

    private readonly DeclarationTierFragments f = new();

    [Theory]
    [InlineData("untiered parameter", "MIST0555", "Parameter 'e' of 'Inspect' has the owned value type 'Engine' but no tier.")]
    [InlineData("ref frozen parameter", "MIST0555", "Parameter 'e' of 'Peek' has the owned value type 'Engine' but 'ref' with 'frozen', which is not a tier.")]
    [InlineData("bare ref parameter", "MIST0555", "Parameter 'e' of 'Swap' has the owned value type 'Engine' but only 'ref', which is not a tier.")]
    [InlineData("abstract slot parameter", "MIST0554", "Parameter 'xs' is written 'frozen', but its type 'Counter' is an ordinary type")]
    [InlineData("untiered result", "MIST0556", "'Make' returns the owned value type 'Token' without 'owned'")]
    [InlineData("with borrowed on an ordinary class", "MIST0554", "The receiver 'this' of 'Set' is written 'borrowed'")]
    [InlineData("static with borrowed", "MIST0554", "The receiver 'this' of 'Reset' is written 'borrowed'")]
    [InlineData("extension with borrowed", "MIST0554", "The receiver 'this' of 'Bump' is written 'borrowed'")]
    [InlineData("extension property", "MIST0557", "Property 'Spare'")]
    [InlineData("property", "MIST0557", "Property 'Main' takes or gives the owned value type 'Engine'")]
    [InlineData("indexer parameter", "MIST0557", "Indexer parameter 'k'")]
    [InlineData("operator result", "MIST0557", "The result of 'operator +'")]
    [InlineData("cast result", "MIST0557", "The result of 'explicit operator Engine'")]
    [InlineData("owned constructor of an ordinary class", "MIST0554", "The construction of 'Counter' is written 'owned'")]
    [InlineData("borrowed field", "MIST0558", "Field 'Main' is written 'borrowed'")]
    [InlineData("owned base", "MIST0553", "Owned type 'Turbo' names the ordinary base class 'Counter'")]
    public void EachDeclarationSiteIsRefusedOnceAtItsDeclaration(string site, string number, string message)
    {
        var (types, extensions) = Members(site);

        var diagnostic = Assert.Single(f.Model.Analyze(new DeclarationTierAnalyzer(), types: types, extensions: extensions));

        Assert.Equal(number, diagnostic.Number.Value);
        Assert.Contains(message, diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("local function result", "MIST0557")]
    [InlineData("async local function result", "MIST0557")]
    [InlineData("untargeted lambda parameter", "MIST0557")]
    [InlineData("targeted lambda parameter", "MIST0557")]
    [InlineData("typed owned local", "MIST0554")]
    [InlineData("uninitialized frozen local", "MIST0554")]
    [InlineData("moving type pattern", "MIST0554")]
    public void EachBodySiteIsRefusedOnceAtItsDeclaration(string site, string number)
    {
        var body = Body(site);
        var diagnostic = Assert.Single(f.Model.Analyze(new DeclarationTierAnalyzer(), body));

        Assert.Equal(number, diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Theory]
    [InlineData("untargeted lambda result")]
    [InlineData("promoted local")]
    [InlineData("owned local of an owned type")]
    [InlineData("readonly ref local of an ordinary type")]
    [InlineData("moving type pattern of an owned type")]
    public void ABodySiteWithNothingToRefuseIsSilent(string site)
    {
        Assert.Empty(f.Model.Analyze(new DeclarationTierAnalyzer(), Body(site)));
    }

    [Theory]
    [InlineData("clone type")]
    [InlineData("copyable owned property")]
    [InlineData("tiered parameters of an owned type")]
    [InlineData("readonly ref on an ordinary type")]
    public void AMemberWithNothingToRefuseIsSilent(string site)
    {
        var (types, extensions) = Members(site);

        Assert.Empty(f.Model.Analyze(new DeclarationTierAnalyzer(), types: types, extensions: extensions));
    }

    [Theory]
    [InlineData(false, false, "replace it with '=:'")]
    [InlineData(true, false, "remove 'readonly' from field 'Main' and replace it with '=:'.")]
    [InlineData(true, true, "so copy it with 'Clone()'.")]
    public void ARefReturnOfAnOwnedValueAdvisesWhatItsReturnedStorageAllows(bool isReadonly, bool clonable, string advice)
    {
        var holder = Declared("Garage", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        var type = clonable ? f.Engine : f.Token;
        var field = new Field("Main", type, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = isReadonly })
        {
            DeclaringType = holder,
        };
        holder.FieldsList.Add(field);

        var returned = new FieldReferenceExpression(HandBuiltModel.Node(51), field);
        var body = HandBuiltModel.Block(new ReturnStatement(returned, type, isRef: true));
        var method = new Method("Get", type, [], DeclarationFragments.Public with { IsRef = true })
        {
            Body = body,
            DeclaringType = holder,
            DeclarationNode = HandBuiltModel.Node(37),
        };
        holder.MethodsList.Add(method);

        var diagnostic = Assert.Single(f.Model.Analyze(new DeclarationTierAnalyzer(), body, [holder, type], holder, method));

        Assert.Equal("MIST0585", diagnostic.Number.Value);
        Assert.Contains(advice, diagnostic.Message, StringComparison.OrdinalIgnoreCase);
    }

    private (IReadOnlyList<MistType> Types, IReadOnlyList<ExtensionBlock> Extensions) Members(string site)
    {
        var host = Declared("Host", default);
        ExtensionBlock? block = null;

        switch(site)
        {
            case "untiered parameter":
                Add(host, Method("Inspect", f.Void, Static, Parameter("e", f.Engine, false, false, OwnershipKind.Unrestricted)));
                break;
            case "bare ref parameter":
                Add(host, Method("Swap", f.Void, Static, Parameter("e", f.Engine, false, true, OwnershipKind.Unrestricted)));
                break;
            case "ref frozen parameter":
                Add(host, Method("Peek", f.Void, Static, Parameter("e", f.Engine, false, true, OwnershipKind.Frozen, refFirst: true)));
                break;
            case "abstract slot parameter":
                f.Reader.MethodsList.Add(Method("Read", f.Int32, DeclarationFragments.Public, Parameter("xs", f.Counter, false, false, OwnershipKind.Frozen)));
                return ([f.Reader], []);
            case "untiered result":
                Add(host, Method("Make", f.Token, Static));
                break;
            case "with borrowed on an ordinary class":
                Add(f.Counter, Method("Set", f.Void, DeclarationFragments.Public, tier: ThisTier.Borrowed));
                return ([f.Counter], []);
            case "static with borrowed":
                Add(f.Counter, Method("Reset", f.Void, Static, tier: ThisTier.Borrowed));
                return ([f.Counter], []);
            case "extension with borrowed":
                block = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = f.Counter };
                block.MethodsList.Add(Method("Bump", f.Void, DeclarationFragments.Public, tier: ThisTier.Borrowed));
                break;
            case "extension property":
                block = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = f.Counter };
                block.PropertiesList.Add(new Property("Spare", f.Engine, DeclarationFragments.Public) { DeclarationNode = HandBuiltModel.Node(37) });
                break;
            case "property":
                var garage = Declared("Garage", new MemberModifiers { IsOwned = true });
                garage.PropertiesList.Add(new Property("Main", f.Engine, DeclarationFragments.Public) { DeclaringType = garage, DeclarationNode = HandBuiltModel.Node(37) });
                return ([garage], []);
            case "copyable owned property":
                var account = Declared("Account", new MemberModifiers { IsOwned = true });
                account.PropertiesList.Add(new Property("Balance", f.Int32, DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = account, DeclarationNode = HandBuiltModel.Node(37) });
                return ([account], []);
            case "indexer parameter":
                var shelf = Declared("Shelf", new MemberModifiers { IsOwned = true });
                shelf.IndexersList.Add(new Indexer(f.Int32, [Parameter("k", f.Engine, false, false, OwnershipKind.Owned)], DeclarationFragments.Public) { DeclaringType = shelf });
                return ([shelf], []);
            case "operator result":
                var gear = Declared("Gear", new MemberModifiers { IsOwned = true });
                gear.OperatorsList.Add(new Operator(OperatorKind.Plus, f.Engine, [Parameter("a", gear, false, false, OwnershipKind.Borrowed), Parameter("b", gear, false, false, OwnershipKind.Borrowed)], Static)
                {
                    DeclaringType = gear,
                    DeclarationNode = HandBuiltModel.Node(37),
                });
                return ([gear], []);
            case "cast result":
                f.Engine.CastOperatorsList.Add(new CastOperator(f.Engine, Parameter("n", f.Int32, false, false, OwnershipKind.Unrestricted), isImplicit: false, Static)
                {
                    DeclaringType = f.Engine,
                    DeclarationNode = HandBuiltModel.Node(37),
                });
                return ([f.Engine], []);
            case "owned constructor of an ordinary class":
                f.Counter.ConstructorsList.Add(new Constructor("Counter", f.Counter, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = f.Counter, DeclarationNode = HandBuiltModel.Node(37) });
                return ([f.Counter], []);
            case "borrowed field":
                var car = Declared("Car", new MemberModifiers { IsOwned = true });
                car.FieldsList.Add(new Field("Main", f.Engine, OwnershipKind.Borrowed, DeclarationFragments.Public) { DeclaringType = car, DeclarationNode = HandBuiltModel.Node(37) });
                return ([car], []);
            case "owned base":
                var turbo = Declared("Turbo", new MemberModifiers { IsOwned = true });
                turbo.BaseType = f.Counter;
                return ([turbo], []);
            case "clone type":
                var clone = Declared("Clone", default);
                clone.CloneSource = f.Counter;
                Add(clone, Method("Inspect", f.Void, Static, Parameter("e", f.Engine, false, false, OwnershipKind.Unrestricted)));
                return ([clone], []);
            case "tiered parameters of an owned type":
                Add(f.Engine, Method("Lend", f.Void, Static,
                    Parameter("a", f.Engine, false, false, OwnershipKind.Borrowed), Parameter("b", f.Engine, false, true, OwnershipKind.Borrowed),
                    Parameter("c", f.Engine, true, true, OwnershipKind.Unrestricted), Parameter("d", f.Token, false, false, OwnershipKind.Owned)));
                return ([f.Engine], []);
            default:
                Add(host, Method("View", f.Void, Static, Parameter("c", f.Counter, true, true, OwnershipKind.Unrestricted), Parameter("d", f.Counter, false, true, OwnershipKind.Unrestricted)));
                break;
        }

        return ([host], block is null ? [] : [block]);
    }

    private Block Body(string site)
    {
        switch(site)
        {
            case "local function result":
            case "async local function result":
                var isAsync = site.StartsWith("async", StringComparison.Ordinal);
                var make = Method("Make", isAsync ? f.Model.Interner.GetOrCreateConstructedType(f.Model.Type("Task<>"), [f.Engine]) : f.Engine, DeclarationFragments.Public with { IsAsync = isAsync });
                return HandBuiltModel.Block(new LocalFunctionStatement(make, []));
            case "untargeted lambda parameter":
            case "targeted lambda parameter":
                var e = new LocalVariable("e", f.Engine);
                var takes = f.Model.Interner.GetOrCreateFunctionType([f.Engine], f.Int32, false);
                var lambda = new LambdaExpression(HandBuiltModel.Node(37), [e], HandBuiltModel.Literal(f.Int32, 0L), null, false, takes) { IsTargetTyped = site.StartsWith("targeted", StringComparison.Ordinal) };
                return HandBuiltModel.Block(new ExpressionStatement(lambda));
            case "untargeted lambda result":
                var gives = f.Model.Interner.GetOrCreateFunctionType([], f.Engine, false);
                return HandBuiltModel.Block(new ExpressionStatement(new LambdaExpression(HandBuiltModel.Node(37), [], new NewExpression(HandBuiltModel.Node(), f.Engine, [], null, [], []), null, false, gives)));
            case "typed owned local":
                return HandBuiltModel.Block(Declare(Local("c", f.Counter, OwnershipKind.Owned, written: true), new NewExpression(HandBuiltModel.Node(), f.Counter, [], null, [], [])));
            case "uninitialized frozen local":
                return HandBuiltModel.Block(Declare(Local("c", f.Counter, OwnershipKind.Frozen, written: true), null));
            case "promoted local":
                return HandBuiltModel.Block(Declare(Local("r", f.Counter, OwnershipKind.Owned, written: false), new NewExpression(HandBuiltModel.Node(), f.Counter, [], null, [], [])));
            case "owned local of an owned type":
                return HandBuiltModel.Block(Declare(Local("e", f.Engine, OwnershipKind.Owned, written: true), new NewExpression(HandBuiltModel.Node(), f.Engine, [], null, [], [])));
            case "readonly ref local of an ordinary type":
                var plain = Local("p", f.Counter, OwnershipKind.Unrestricted, written: false);
                var alias = new LocalVariable("a", f.Counter) { IsRef = true, IsReadonly = true, DeclarationNode = HandBuiltModel.Node(37) };
                return HandBuiltModel.Block(Declare(plain, new NewExpression(HandBuiltModel.Node(), f.Counter, [], null, [], [])), Declare(alias, new LocalReferenceExpression(HandBuiltModel.Node(), plain)));
            default:
                var tested = site == "moving type pattern" ? f.Counter : (IMistType)f.Engine;
                var pattern = new TypeTestPattern(HandBuiltModel.Node(37), tested, new LocalVariable("l", tested)) { MovesScrutinee = true };
                var test = new IsPatternExpression(HandBuiltModel.Node(), new NewExpression(HandBuiltModel.Node(), tested, [], null, [], []), pattern, f.Model.Type("Boolean"));
                return HandBuiltModel.Block(new ExpressionStatement(test));
        }
    }

    private static LocalVariable Local(string name, IMistType type, OwnershipKind ownership, bool written)
    {
        return new LocalVariable(name, type)
        {
            Ownership = ownership,
            WrittenOwnership = written ? ownership : OwnershipKind.Unrestricted,
            DeclarationNode = HandBuiltModel.Node(37),
        };
    }

    private static LocalDeclarationStatement Declare(LocalVariable local, Expression? initializer)
    {
        return new LocalDeclarationStatement(local, initializer);
    }

    private static Method Method(string name, IMistType returns, MemberModifiers modifiers, params Parameter[] parameters)
    {
        return Method(name, returns, modifiers, null, parameters);
    }

    private static Method Method(string name, IMistType returns, MemberModifiers modifiers, ThisTier? tier, params Parameter[] parameters)
    {
        return new Method(name, returns, [.. parameters], modifiers) { DeclarationNode = HandBuiltModel.Node(37), DeclaredThisTier = tier };
    }

    private static void Add(ConcreteType owner, Method method)
    {
        owner.MethodsList.Add(new Method(method.Name, method.ReturnType, method.ParametersList, method.Modifiers)
        {
            DeclaringType = owner,
            DeclarationNode = method.DeclarationNode,
            DeclaredThisTier = method.DeclaredThisTier,
        });
    }
}