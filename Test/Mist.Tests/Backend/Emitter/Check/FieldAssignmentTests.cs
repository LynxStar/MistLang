using Mist.Backends.CSharpTranspiler.Emitter.Check;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Check;

[Trait("Tier", "2")]
public sealed class FieldAssignmentTests
{
    private readonly LifetimeFragments f = new();
    private readonly LoweredLocal local;
    private readonly MemberPlace first;
    private readonly MemberPlace second;
    private readonly LoweredLocal condition;

    public FieldAssignmentTests()
    {
        var point = HandBuiltModel.Struct("Point");
        var x = new Field("X", f.Int32, default, default) { DeclaringType = point };
        var y = new Field("Y", f.Int32, default, default) { DeclaringType = point };
        var storage = new Storage([x, y], new() { [x] = new Storage([x]), [y] = new Storage([y]) });
        local = new LoweredLocal("p", point, LoweredLocalKind.Declared, null) { Assignment = storage };
        first = new MemberPlace(null, new LocalPlace(null, local), x, f.Int32);
        second = new MemberPlace(null, new LocalPlace(null, local), y, f.Int32);
        condition = new LoweredLocal("condition", f.Boolean, LoweredLocalKind.Parameter, null);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AWholeReadAfterAJoinRequiresEveryLoweredStore(bool complete)
    {
        var whole = new Store(null, new LocalPlace(null, local), new Constant(null, null, local.Type));
        var byField = Steps(Write(first), Write(complete ? second : first));
        var branch = new Branch(null, new LocalValue(null, condition), Steps(whole), byField);
        var findings = Check(new Declare(null, local, null), branch, new Return(null, new LocalValue(null, local)));

        if(complete)
        {
            Assert.Empty(findings);
        }
        else
        {
            Assert.Equal(BodyRule.DefinedBeforeUse, Assert.Single(findings).Rule);
        }
    }

    [Fact]
    public void AReadRequiresOnlyItsOwnField()
    {
        var declaration = new Declare(null, local, null);
        Assert.Empty(Check(declaration, Write(first), new Evaluate(null, new Read(null, first))));
        var missing = Check(declaration, Write(first), new Evaluate(null, new Read(null, second)));
        Assert.Equal(BodyRule.DefinedBeforeUse, Assert.Single(missing).Rule);
    }

    [Fact]
    public void ACompletedSubtreeCanBeReadWhileItsSiblingIsUnset()
    {
        var box = HandBuiltModel.Struct("Box");
        var inner = new Field("Inner", local.Type, default, default) { DeclaringType = box };
        var storage = new Storage([first.Member, second.Member, new object()], new() { [inner] = local.Assignment! });
        var outer = new LoweredLocal("box", box, LoweredLocalKind.Declared, null) { Assignment = storage };
        var subtree = new MemberPlace(null, new LocalPlace(null, outer), inner, local.Type);
        var x = new MemberPlace(null, subtree, first.Member, first.Type);
        var y = new MemberPlace(null, subtree, second.Member, second.Type);
        var declaration = new Declare(null, outer, null);

        Assert.Empty(Check(declaration, Write(x), Write(y), new Evaluate(null, new Read(null, subtree))));
        var findings = Check(declaration, Write(x), Write(y), new Return(null, new LocalValue(null, outer)));
        Assert.Equal(BodyRule.DefinedBeforeUse, Assert.Single(findings).Rule);
    }

    [Fact]
    public void FieldStoresRequireDeclaredStorage()
    {
        var findings = Check(Write(first), new Declare(null, local, null));

        Assert.Contains("stored before it is declared", Assert.Single(findings).Detail);
    }

    [Fact]
    public void AValueHolderStillRequiresTheLocal()
    {
        var target = new MemberPlace(null, new LocalValue(null, local), first.Member, first.Type);
        var findings = Check(new Declare(null, local, null), Write(target));

        Assert.Equal(BodyRule.DefinedBeforeUse, Assert.Single(findings).Rule);
    }

    [Fact]
    public void AnOutputFieldIsAssignedOnlyAfterTheCall()
    {
        var output = new LoweredArgument(second, ArgumentPassing.Output, null);
        var call = new Evaluate(null, new Call(null, MethodKey.Plain(f.Risky), null, [output], f.Int32));
        var read = new Evaluate(null, new Read(null, second));
        var declaration = new Declare(null, local, null);

        Assert.Empty(Check(declaration, Write(first), call, new Return(null, new LocalValue(null, local))));
        var findings = Check(declaration, new OnExit(local, Steps(call), Steps(read)));
        Assert.Equal(BodyRule.DefinedBeforeUse, Assert.Single(findings).Rule);
    }

    private Store Write(Place target)
    {
        return new Store(null, target, new Constant(null, 1, f.Int32));
    }

    private static LoweredBlock Steps(params LoweredStatement[] steps)
    {
        var block = new LoweredBlock(null);
        block.Statements.AddRange(steps);
        return block;
    }

    private List<BodyFinding> Check(params LoweredStatement[] steps)
    {
        var method = f.Function("Probe", HandBuiltModel.Block());
        var request = TestRequests.Create(method, method.Body!, TypeSubstitution.Empty, LifetimePlan.Empty, new([]), f.Boolean, f.Int32);
        var body = new LoweredBody(request.Body, [condition], null, Steps(steps), new BodyReferences([], [], []));
        var findings = new List<BodyFinding>();
        new BodyPaths(request, body, (rule, detail) => findings.Add(new BodyFinding(rule, detail))).Check();
        return findings;
    }

    private sealed record Storage(object[] Slots, Dictionary<Field, IAssignmentStorage>? Children = null) : IAssignmentStorage
    {
        public IEnumerable<object> Leaves()
        {
            return Slots;
        }

        public IAssignmentStorage? Project(Field field)
        {
            return Children?.GetValueOrDefault(field);
        }
    }
}