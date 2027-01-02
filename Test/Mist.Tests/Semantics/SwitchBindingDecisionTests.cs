using System.Reflection;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class SwitchBindingDecisionTests
{
    private static readonly ResultModel Shapes = new();

    private static readonly IMistType Wide = Shapes.Built.Type("Int64");

    [Fact]
    [Trait("Tier", "1")]
    public void OnlyTheSelectedAssemblySuppliesSwitchBinding()
    {
        var target = typeof(SwitchBindingDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(PostfixBinder).Assembly;

        Assert.All([typeof(SwitchBinding), typeof(ISwitchSteps), typeof(IArmPattern), typeof(BoundArm), typeof(ArmTarget)], type =>
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        });
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("", "empty error:none")]
    [InlineData("1 => a", "map project enter pattern:Int32 result:a:Int64 leave convert:a switch:1:Int64")]
    [InlineData("1 when g => a, 2 => b",
        "map project enter pattern:Int32 guard:none condition result:a:Int64 leave enter pattern:Int32 result:b:Int64 leave convert:a convert:b switch:2:Int64")]
    [InlineData("1 => a, unbound => b, 3 => c", "map project enter pattern:Int32 result:a:Int64 leave enter pattern:Int32 leave unresolved")]
    [InlineData("1 => failed, 2 => b", "map project enter pattern:Int32 result:failed:Int64 leave enter pattern:Int32 result:b:Int64 leave convert:failed convert:b switch:2:Int64")]
    [InlineData("1 => failed", "map project enter pattern:Int32 result:failed:Int64 leave switch:1:Int64 error:switch")]
    public void ATargetedSwitchBindsEachArmInItsOwnScopeThenConverts(string arms, string events)
    {
        var steps = new Steps { Target = new ArmTarget(Wide, true, [new TypeResolution(Wide)]) };

        _ = Bind(arms, Shapes.Integer, steps);

        Assert.Equal(events, string.Join(" ", steps.Events));
        Assert.All(steps.ResultTargets, target => Assert.Equal(steps.Target, target));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("1 => a, 2 => b", "agree convert:a convert:b switch:2:Int32")]
    [InlineData("1 => a, 2 => text", "agree types:Int32:String switch:2:Error error:switch")]
    [InlineData("1 => a, 2 => failed", "agree convert:a convert:failed switch:2:Int32")]
    [InlineData("1 => failed", "agree switch:1:Error error:switch")]
    public void AnUntargetedSwitchAgreesBeforeItConverts(string arms, string events)
    {
        var steps = new Steps();

        _ = Bind(arms, Shapes.Integer, steps);

        Assert.Equal(events, string.Join(" ", steps.Events.SkipWhile(step => step != "agree")));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void OnlyAPayloadArmOfAMixedSwitchTestsThePayloadThroughValue()
    {
        var result = Shapes.Result(Shapes.Integer, Shapes.Text);
        var steps = new Steps { Target = new ArmTarget(Wide, false, null), Map = [true, false] };

        _ = Bind("1 => a, 2 => b", result, steps);

        Assert.Equal(
            $"map enter payload pattern:Int64 through result:a:Int64 leave enter matched pattern:{result.Name} result:b:Int64 leave convert:a convert:b switch:2:Int64",
            string.Join(" ", steps.Events));
        Assert.Same(result, steps.Contexts[0]!.Value.Type);
        Assert.Null(steps.Contexts[1]);
    }

    private static IFailureValue Bind(string arms, IMistType tested, Steps steps)
    {
        var suffix = Assert.IsType<SwitchExpressionSuffixPostfixSuffixNode>(Assert.Single(ParsedSyntax.Postfix($"n switch {{ {arms} }}").Suffix));
        return SwitchBinding.Bind(suffix, HandBuiltModel.Literal(tested), steps, TypeReading.Instance);
    }

    private sealed class ArmPattern(IMistType type) : IArmPattern
    {
        public IMistType NarrowedType { get; } = type;
    }

    private sealed class Steps : ISwitchSteps
    {
        public List<string> Events { get; } = [];
        public List<ArmTarget> ResultTargets { get; } = [];
        public List<ResultShape?> Contexts { get; } = [];
        public IReadOnlyList<bool>? Map { get; init; }
        public ArmTarget Target { get; init; }
        public IMistType ErrorType => ProgramModel.Model.Types.ErrorType.Instance;

        public void RefuseEmpty()
        {
            Events.Add("empty");
        }

        public void RefuseTypes(CommonTypeDisagreement? found)
        {
            Events.Add($"types:{found!.Value.First.Name}:{found.Value.Other.Name}");
        }

        public IReadOnlyList<bool>? PayloadArms(IFailureValue scrutinee, IReadOnlyList<PatternNode> patterns)
        {
            Events.Add("map");
            return Map;
        }

        public IFailureValue Projected(IFailureValue scrutinee, IReadOnlyList<PatternNode> patterns)
        {
            Events.Add("project");
            return scrutinee;
        }

        public IMistType PayloadType(ResultShape result)
        {
            Events.Add("payload");
            return Wide;
        }

        public ResultShape? Matched(IFailureValue scrutinee)
        {
            if(Map is not null)
            {
                Events.Add("matched");
            }

            return null;
        }

        public bool IsReported(IFailureValue value)
        {
            return value is ErrorExpression;
        }

        public void EnterArm()
        {
            Events.Add("enter");
        }

        public void LeaveArm()
        {
            Events.Add("leave");
        }

        public IArmPattern? BindPattern(PatternNode node, IMistType tested, bool isScrutineeFailed, ResultShape? matched)
        {
            Events.Add($"pattern:{tested.Name}");
            Contexts.Add(matched);
            return Written(node) == "unbound" ? null : new ArmPattern(tested);
        }

        public IArmPattern ThroughValue(PatternNode node, IArmPattern pattern, ResultShape result)
        {
            Events.Add("through");
            return pattern;
        }

        public IFailureValue BindGuard(VoidCoalescingNode node, ArmTarget target)
        {
            Events.Add($"guard:{target.Type?.Name ?? "none"}");
            Assert.Equal(default, target);
            return HandBuiltModel.Literal(Shapes.Boolean);
        }

        public IFailureValue Condition(IFailureValue guard)
        {
            Events.Add("condition");
            return guard;
        }

        public IFailureValue BindResult(ExpressionNode node, ArmTarget target)
        {
            var name = Written(node);
            Events.Add($"result:{name}:{target.Type?.Name}");
            ResultTargets.Add(target);
            return name == "failed" ? new ErrorExpression(node) : new LiteralExpression(node, null, name == "text" ? Shapes.Text : Shapes.Integer);
        }

        public ICommonTypeContext Agreement(IReadOnlyList<BoundArm> arms)
        {
            Events.Add("agree");
            return new CommonTypeContext([.. arms.Select(arm => (Expression)arm.Result)], known => Shapes.Built.Type(known.Name), null);
        }

        public IFailureValue Convert(IFailureValue value, IMistType target)
        {
            Events.Add($"convert:{Written(((Expression)value).Node)}");
            return value;
        }

        public IFailureValue Switch(IFailureValue scrutinee, IReadOnlyList<BoundArm> arms, IMistType result)
        {
            Events.Add($"switch:{arms.Count}:{(result == ErrorType ? "Error" : result.Name)}");
            return scrutinee;
        }

        public IFailureValue Error(IFailureValue? retained)
        {
            Events.Add(retained is null ? "error:none" : "error:switch");
            return new ErrorExpression(HandBuiltModel.Node());
        }

        public IFailureValue Unresolved()
        {
            Events.Add("unresolved");
            return new UnresolvedExpression(HandBuiltModel.Node());
        }

        private static string Written(Storm.Runtime.SyntaxNode node)
        {
            return Assert.IsType<ParsedOrigin>(node.Origin).Source.Contents.Substring(node.Span.Start, node.Span.Length);
        }
    }
}