using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class RunCodeSequencingTests
{
    private static readonly MemberModifiers Supplied = new() { IsIntrinsic = true, IsReadonly = true };

    private readonly ClassType owner = Class("Program");
    private readonly ClassType box = OwnedClass("Box");
    private readonly StructType number = new("Int32", "Standard", new Scope(null), null, null) { Modifiers = Supplied };
    private readonly ClassType text = new("String", "Standard", new Scope(null), null, null) { Modifiers = Supplied };
    private readonly StructType boolean = new("Boolean", "Standard", new Scope(null), null, null) { Modifiers = Supplied };

    [Theory]
    [InlineData("conversion", true)]
    [InlineData("interpolation", true)]
    [InlineData("concatenation", true)]
    [InlineData("getter in a pattern", true)]
    [InlineData("list pattern", true)]
    [InlineData("storage in a pattern", false)]
    [InlineData("text of a number", false)]
    public void ALocalThatOtherCodeCanReachIsReadBeforeALaterOperandThatRunsCode(string later, bool copied)
    {
        var reached = new LocalReferenceExpression(Node(), new LocalVariable("n", number) { IsRef = true });

        Assert.Equal(copied, UnitHoisting.ChangesLater(reached, [Later(later)]));
    }

    [Theory]
    [InlineData("getter in a pattern", true)]
    [InlineData("storage in a pattern", false)]
    public void ThePlanEvaluatesAGetterRunByAPatternBeforeTheInsertedClone(string tested, bool sequenced)
    {
        var test = Later(tested);
        var keep = Call("Keep", number, new CloneExpression(Node(), Local(box)), test);

        using var plan = UnitHoisting.Plan(keep);

        Assert.Equal(sequenced, plan.Steps.Any(step => ReferenceEquals(step.Expression, test)));
        Assert.Equal(!sequenced, plan.IsEmpty);
    }

    [Fact]
    public void ThePlanBuildsADefaultThatRunsCodeBeforeTheCallWrittenAfterIt()
    {
        var built = new DefaultExpression(Node(), new TypeParameter("T", 0, new Scope(null), null));
        var plain = new DefaultExpression(Node(), number);
        var bump = Call("Bump", number);
        var keep = Call("Keep", number, built, plain, new CloneExpression(Node(), Local(box)), bump);

        using var plan = UnitHoisting.Plan(keep);

        Assert.Collection(plan.Steps,
            step => Assert.Same(built, step.Expression),
            step => Assert.Same(bump, step.Expression));
    }

    private Expression Later(string shape)
    {
        var unseen = new TypeParameter("T", 0, new Scope(null), null);
        return shape switch
        {
            "conversion" => new CastExpression(Node(), Local(box), number, [new ConversionFunction(Conversion(box, box, number, isImplicit: false), box, number)], number),
            "interpolation" => new InterpolatedStringExpression(Node(), [new InterpolatedStringHole(Local(unseen))], text),
            "text of a number" => new InterpolatedStringExpression(Node(), [new InterpolatedStringHole(Local(number))], text),
            "concatenation" => new BinaryExpression(Node(), Literal(text, ""), BinaryOperatorKind.Add, Local(unseen), text),
            "list pattern" => new IsPatternExpression(Node(), Local(box), new ListPattern(Node(), [new ListPatternElement(Equal(7L), false, number)], box)
            {
                Reads = new CountedIndexer(
                    new Indexer(number, [new Parameter("at", number)], default) { DeclaringType = box, Getter = new PropertyAccessor { Body = Block() } },
                    number, Next(new PropertyAccessor { Body = Block() })),
            }, boolean),
            "getter in a pattern" => Tested(Next(new PropertyAccessor { Body = Block() })),
            _ => Tested(Next(new PropertyAccessor { IsAuto = true })),
        };
    }

    private IsPatternExpression Tested(Property property)
    {
        var read = new PropertySubpattern(Node(), property.Name, Equal(1L), number, new PropertyResult(property, box, []));
        return new IsPatternExpression(Node(), Local(box), new PropertyPattern(Node(), box, [read]), boolean);
    }

    private Property Next(PropertyAccessor getter)
    {
        return new Property("Next", number, default) { DeclaringType = box, Getter = getter };
    }

    private ComparisonPattern Equal(long value)
    {
        return new ComparisonPattern(Node(), number, ComparisonKind.Equal, Literal(number, value));
    }

    private static LocalReferenceExpression Local(IMistType type)
    {
        return new LocalReferenceExpression(Node(), new LocalVariable("source", type));
    }

    private InvocationExpression Call(string name, IMistType result, params Expression[] arguments)
    {
        var types = arguments.Select(argument => argument.Type).ToArray();
        var parameters = types.Select((type, index) => new Parameter($"arg{index}", type)).ToList();
        var method = new Method(name, result, parameters, new MemberModifiers { IsStatic = true }) { DeclaringType = owner };
        return new InvocationExpression(Node(), new MethodReferenceExpression(Node(), method), arguments, result, method, types);
    }
}