using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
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
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

public sealed partial class PatternOwnerEmissionTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ARepeatedGetterSharesOneCellAcrossMissesAndRejectedGuards(bool held, bool propagates)
    {
        var node = HandBuiltModel.Node();
        var type = held ? f.Token : f.Box;
        var next = new Property("Next", f.Int32, default) { DeclaringType = type, Getter = new PropertyAccessor() };
        Expression subject = held ? f.Call(f.Make) : Ref(f.Local("source", type));
        var result = new ResultModel();
        var allowed = result.Result(f.Boolean, result.Text);
        var guard = propagates ? result.Propagate(Ref(f.Local("allowed", allowed)), result.Result(f.Int32, result.Text)) : null;
        var fallback = new SwitchArm(node, new CatchAllPattern(node, type, null), null, HandBuiltModel.Literal(f.Int32, 0));
        var last = propagates ? 1 : 3;
        var choice = new SwitchExpression(node, subject, [test(2), test(1, guard), test(last), fallback], f.Int32);
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());
        if(held)
        {
            plan.HoldSwitch(choice);
        }

        using var active = LifetimeLowering.Enter(plan);
        var code = Emitted(HandBuiltModel.Block(Return(choice)));
        var demands = Regex.Matches(code, @"(?<seen>__e\d+) \|\| \(\((?<value>__e\d+) = __e\d+\.Next\) is var _ && \(\k<seen> = true\)");
        Assert.Equal(3, demands.Count);
        Assert.All(demands, demand => Assert.Equal(demands[0].Value, demand.Value));
        var first = demands[0];
        var value = first.Groups["value"].Value;
        var seen = first.Groups["seen"].Value;
        var declaration = held || propagates ? $"bool {seen} = false;" : $"default(bool) is var {seen}";
        _ = Assert.Single(Regex.Matches(code, Regex.Escape(declaration)));
        InOrder(code, declaration, first.Value, $"{value} is 2", first.Value, $"{value} is 1", first.Value, $"{value} is {last}");
        if(propagates)
        {
            InOrder(code, $"{value} is 1", ".IsSuccess", ".Failure(", first.Value, $"{value} is 1");
        }

        if(held)
        {
            InOrder(code, "Make()", declaration, first.Value, "finally", ".Drop()");
        }

        SwitchArm test(int expected, Expression? condition = null)
        {
            var number = HandBuiltModel.Literal(f.Int32, expected);
            var compare = new ComparisonPattern(node, f.Int32, ComparisonKind.Equal, number);
            var member = new PropertySubpattern(node, next.Name, compare, f.Int32, new PropertyResult(next, type, []));
            return new SwitchArm(node, new PropertyPattern(node, type, [member]), condition, number);
        }
    }

    [Fact]
    public void SequentialArmsReuseAnObservationAfterAMiss()
    {
        var node = HandBuiltModel.Node();
        var resource = f.Shared;
        var field = new Field("Read", f.Int32, OwnershipKind.Unrestricted, new MemberModifiers());
        var subject = f.Call(new Method("Make", resource, [], new MemberModifiers { IsStatic = true }));
        var named = new TypeTestPattern(node, resource, f.Local("resource", resource));
        var first = new SwitchArm(node, named, f.Condition(), HandBuiltModel.Literal(f.Int32, 0));
        var choice = new SwitchExpression(node, subject, [first, compare(8), compare(7)], f.Int32);
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Bind(new RelevantPatternLifetime(new MovingPatternSite(named, named.Binding!, subject, first, first)));

        using var active = LifetimeLowering.Enter(plan);
        using var patterns = LocalNames.EnterPatterns();
        var writer = new CSharpWriter();
        BodyEmitter.EmitSequentialArms(choice, (_, _) => writer.WriteLine("_ = 0;"), writer, new DiagnosticBag());

        var emitted = writer.ToString();
        var reads = Regex.Matches(emitted, @"(?<seen>__e\d+) \|\| \(\((?<value>__e\d+) = __e\d+\.Read\)");
        Assert.Equal(2, reads.Count);
        Assert.Equal(reads[0].Value, reads[1].Value);
        var value = reads[0].Groups["value"].Value;
        InOrder(emitted, reads[0].Value, $"{value} is 8", reads[1].Value, $"{value} is 7");

        SwitchArm compare(int expected)
        {
            var value = HandBuiltModel.Literal(f.Int32, expected);
            var comparison = new ComparisonPattern(node, f.Int32, ComparisonKind.Equal, value);
            var member = new PropertySubpattern(node, field.Name, comparison, field.Type, new FieldResult(field, resource, []));
            var pattern = new PropertyPattern(node, resource, [member]);
            return new SwitchArm(node, pattern, null, value);
        }
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    public void TaskGuardCleanupPreservesTheObservedReceiver(bool readNestedBeforeGuard, bool readsStackBinding, bool bindContinuationReceiver)
    {
        var node = HandBuiltModel.Node();
        var resource = f.DisciplinedValue("ref-struct", bindContinuationReceiver ? SubstructuralDiscipline.None : SubstructuralDiscipline.Relevant);
        var info = HandBuiltModel.Class("Info");
        var infoField = new Field("Info", info, OwnershipKind.Unrestricted, default);
        var nextField = new Field("Next", f.Int32, OwnershipKind.Unrestricted, default);
        var additional = new Property("Additional", f.Int32, default);
        var subject = f.Call(new Method("Make", resource, [], new MemberModifiers { IsStatic = true }));
        var task = new ConstructedType(f.Model.Type("Task<>"), [f.Int32]);
        var call = f.Call(new Method("MakeTask", task, [], new MemberModifiers { IsStatic = true }));
        var binding = f.Local("task", task);
        var named = new TypeTestPattern(node, task, binding);
        var matched = new IsPatternExpression(node, call, named, f.Boolean);
        var guard = new BinaryExpression(node, matched, BinaryOperatorKind.LogicalAnd, f.Condition(), f.Boolean);
        var first = new SwitchArm(node, observe(8, readNestedBeforeGuard), null, number(8));
        var stackBinding = readsStackBinding ? f.Local("receiver", resource) : null;
        var middle = new SwitchArm(node, new CatchAllPattern(node, resource, stackBinding), guard, stackBinding is null
            ? f.Call(f.Risky)
            : f.Call(new Method("Select", f.Int32, [new Parameter("receiver", resource)], new MemberModifiers { IsStatic = true }), Ref(stackBinding)));
        var last = new SwitchArm(node, observe(7, nested: true, bindsUnused: bindContinuationReceiver), null, number(7));
        var fallback = new SwitchArm(node, new CatchAllPattern(node, resource, null), null, number(0));
        var choice = new SwitchExpression(node, subject, [first, middle, last, fallback], f.Int32);
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Bind(new RelevantPatternLifetime(new MovingPatternSite(named, binding, call, matched, middle)));

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(Return(choice)));

        var read = Regex.Match(emitted, @"(?<seen>__e\d+) \|\| \(\((?<receiver>__e\d+) = __e\d+\.Info\)");
        Assert.True(read.Success, emitted);
        var afterAwait = emitted.IndexOf("await task;", StringComparison.Ordinal);
        Assert.True(afterAwait >= 0, emitted);
        var continuation = emitted[afterAwait..];
        if(readsStackBinding)
        {
            var jump = Regex.Match(continuation, @"await task;\s*}\s*}\s*goto (?<label>__e\d+);");
            Assert.True(jump.Success, emitted);
            var label = continuation.IndexOf(jump.Groups["label"].Value + ":", StringComparison.Ordinal);
            Assert.True(label >= 0, emitted);
            continuation = continuation[label..];
        }

        Assert.DoesNotContain(".Info", continuation);
        var nestedRead = $@"(?<seen>__e\d+) \|\| \(\((?<value>__e\d+) = {read.Groups["receiver"].Value}\.Next\)";
        var laterRead = Assert.Single(Regex.Matches(continuation, nestedRead));
        InOrder(emitted, read.Value, "MakeTask()", readsStackBinding ? "Sink.Select(receiver)" : "Sink.Risky()",
            "await task;", laterRead.Value, $"{laterRead.Groups["value"].Value} is 7");
        if(bindContinuationReceiver)
        {
            Assert.DoesNotContain("unusedReceiver", emitted);
            Assert.DoesNotContain("unusedRead", emitted);
            var additionalRead = $"{read.Groups["receiver"].Value}.Additional";
            Assert.DoesNotContain(additionalRead, emitted[..afterAwait]);
            Assert.Contains(additionalRead, continuation);
        }

        if(readNestedBeforeGuard)
        {
            var firstRead = Assert.Single(Regex.Matches(emitted[..afterAwait], nestedRead));
            Assert.Equal(firstRead.Value, laterRead.Value);
            InOrder(emitted, firstRead.Value, $"{laterRead.Groups["value"].Value} is 8", "MakeTask()");
        }
        else
        {
            Assert.DoesNotContain(".Next", emitted[..afterAwait]);
        }

        LiteralExpression number(int value)
        {
            return HandBuiltModel.Literal(f.Int32, value);
        }

        PropertyPattern observe(int expected, bool nested, bool bindsUnused = false)
        {
            Pattern test = new NegatedPattern(node, info, new PropertyPattern(node, info, []));
            if(nested)
            {
                var compare = new ComparisonPattern(node, f.Int32, ComparisonKind.Equal, number(expected));
                var members = new List<PropertySubpattern> { new(node, nextField.Name, compare, f.Int32, new FieldResult(nextField, info, [])) };
                if(bindsUnused)
                {
                    var unused = new CatchAllPattern(node, f.Int32, f.Local("unusedRead", f.Int32));
                    members.Add(new PropertySubpattern(node, additional.Name, unused, f.Int32, new PropertyResult(additional, info, [])));
                }

                test = new PropertyPattern(node, info, members);
            }

            var receiver = bindsUnused ? f.Local("unusedReceiver", resource) : null;
            return new PropertyPattern(node, resource, [new PropertySubpattern(node, infoField.Name, test, info, new FieldResult(infoField, resource, []))], receiver);
        }
    }

    [Fact]
    public void TaskGuardCleanupCanContinueToAnUnusedCatchAllBinding()
    {
        var node = HandBuiltModel.Node();
        var resource = f.DisciplinedValue("ref-struct", SubstructuralDiscipline.None);
        var subject = f.Call(new Method("Make", resource, [], new MemberModifiers { IsStatic = true }));
        var task = new ConstructedType(f.Model.Type("Task<>"), [f.Int32]);
        var call = f.Call(new Method("MakeTask", task, [], new MemberModifiers { IsStatic = true }));
        var taskBinding = f.Local("task", task);
        var named = new TypeTestPattern(node, task, taskBinding);
        var matched = new IsPatternExpression(node, call, named, f.Boolean);
        var guard = new BinaryExpression(node, matched, BinaryOperatorKind.LogicalAnd, f.Condition(), f.Boolean);
        var first = new SwitchArm(node, new CatchAllPattern(node, resource, null), guard, HandBuiltModel.Literal(f.Int32, 1));
        var fallback = new SwitchArm(node, new CatchAllPattern(node, resource, f.Local("unused", resource)), null, HandBuiltModel.Literal(f.Int32, 7));
        var choice = new SwitchExpression(node, subject, [first, fallback], f.Int32);
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Bind(new RelevantPatternLifetime(new MovingPatternSite(named, taskBinding, call, matched, first)));

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(Return(choice)));

        InOrder(emitted, "Sink.Make()", "MakeTask()", "finally", "await task;", " = 7;");
        Assert.DoesNotContain("unused", emitted);
    }

    [Theory]
    [InlineData(false, ObservationShape.Direct)]
    [InlineData(true, ObservationShape.Direct)]
    [InlineData(true, ObservationShape.StackOnly)]
    [InlineData(false, ObservationShape.OptionalReference)]
    [InlineData(true, ObservationShape.OptionalReference)]
    [InlineData(true, ObservationShape.OptionalValue)]
    [InlineData(false, ObservationShape.List)]
    [InlineData(true, ObservationShape.List)]
    [InlineData(true, ObservationShape.ListLength)]
    [InlineData(true, ObservationShape.CountBeforeList)]
    [InlineData(true, ObservationShape.CountAfterList)]
    [InlineData(true, ObservationShape.ListElementProperty)]
    [InlineData(true, ObservationShape.Tuple)]
    public void FailedPatternObservationsSurviveTheNextGuard(bool readBeforeGuard, ObservationShape shape)
    {
        var node = HandBuiltModel.Node();
        var resource = f.DisciplinedValue("ref-struct", SubstructuralDiscipline.Relevant);
        var info = shape switch
        {
            ObservationShape.StackOnly => f.DisciplinedValue("ref-struct", SubstructuralDiscipline.Relevant),
            ObservationShape.OptionalValue => HandBuiltModel.Struct("Info"),
            _ => HandBuiltModel.Class("Info"),
        };
        var infoType = shape is ObservationShape.OptionalReference or ObservationShape.OptionalValue ? new UnionType([info, f.Void]) : info;
        var item = HandBuiltModel.Class("Item");
        var numberField = new Field("Number", f.Int32, OwnershipKind.Unrestricted, new MemberModifiers());
        var itemType = shape == ObservationShape.ListElementProperty ? item : f.Int32;
        var array = f.Model.Type("Array<,>");
        var length = new TypeParameter("Length", 1, array.Scope, array) { IsDependent = true };
        var customList = shape is ObservationShape.CountBeforeList or ObservationShape.CountAfterList;
        IMistType nextType = shape switch
        {
            ObservationShape.List or ObservationShape.ListLength or ObservationShape.ListElementProperty =>
                new ConstructedType(array, [itemType, f.Model.Interner.GetOrCreateUnknownValue(f.Int32)]),
            ObservationShape.CountBeforeList or ObservationShape.CountAfterList => HandBuiltModel.Class("ItemList"),
            ObservationShape.Tuple => new TupleType([f.Int32, f.Int32]),
            _ => f.Int32,
        };
        var count = new PropertyResult(new Property("Count", f.Int32, default), nextType, []);
        var indexer = new Indexer(itemType, [new Parameter("index", f.Int32)], default);
        var infoField = new Field("Info", infoType, OwnershipKind.Unrestricted, new MemberModifiers());
        var nextField = new Field("Next", nextType, OwnershipKind.Unrestricted, new MemberModifiers());
        var flagField = new Field("Flag", f.Boolean, OwnershipKind.Unrestricted, new MemberModifiers());
        var subject = f.Call(new Method("Make", resource, [], new MemberModifiers { IsStatic = true }));
        var binding = f.Local("resource", resource);
        var named = new TypeTestPattern(node, resource, binding);
        var first = new SwitchArm(node, named, f.Condition(), number(1));
        var before = new SwitchArm(node, new PropertyPattern(node, resource, [member(infoField, resource, nested(8))]),
            null, number(8));
        var flag = member(flagField, resource, new ComparisonPattern(node, f.Boolean, ComparisonKind.Equal,
            HandBuiltModel.Literal(f.Boolean, true)));
        var infoCapture = f.Local("observation", infoType);
        var observe = new PropertyPattern(node, resource,
            [member(infoField, resource, new CatchAllPattern(node, infoType, infoCapture)), flag]);
        var middle = new SwitchArm(node, observe, awaited("FirstGuard"), number(2));
        var repeat = new PropertyPattern(node, resource, [member(infoField, resource, nested(7)), flag]);
        var later = new SwitchArm(node, new ConjunctionPattern(node, resource, [new TypeTestPattern(node, resource, null), repeat]),
            awaited("SecondGuard"), number(7));
        var fallback = new SwitchArm(node, new CatchAllPattern(node, resource, null), null, number(0));
        var choice = new SwitchExpression(node, subject, readBeforeGuard ? [first, before, middle, later, fallback]
            : [first, middle, later, fallback], f.Int32);

        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Bind(new RelevantPatternLifetime(new MovingPatternSite(named, binding, subject, first, first)));
        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(Return(choice)));

        var firstGuard = emitted.IndexOf("await Sink.FirstGuard(", StringComparison.Ordinal);
        Assert.True(firstGuard >= 0, emitted);
        var awaitRegion = emitted[firstGuard..];
        Assert.DoesNotContain(".Info", awaitRegion);
        Assert.DoesNotContain(".Flag", awaitRegion);
        if(shape == ObservationShape.StackOnly)
        {
            var projected = Regex.Match(emitted, @"(?<value>__e\d+) = __e\d+\.Next\)");
            Assert.True(projected.Success, emitted);
            var saved = projected.Groups["value"].Value;
            Assert.DoesNotContain(".Next", awaitRegion);
            InOrder(emitted, projected.Value, $"{saved} is 8", "finally", ".Drop();",
                "await Sink.FirstGuard(", $"{saved} is 7", "await Sink.SecondGuard(");
            return;
        }

        if(customList)
        {
            var counts = Regex.Matches(emitted, @"(?<seen>__e\d+) \|\| \(\((?<value>__e\d+) = __e\d+\.Count\)");
            Assert.True(counts.Count >= 2, emitted);
            Assert.All(counts, read => Assert.Equal(counts[0].Value, read.Value));
            var element = Regex.Match(emitted, @"(?<seen>__e\d+) \|\| \(\((?<value>__e\d+) = __e\d+\[0\]\)");
            Assert.True(element.Success, emitted);
            var compared = shape == ObservationShape.CountBeforeList ? $"{counts[0].Groups["value"].Value} is 8" : $"{element.Groups["value"].Value} is 8";
            InOrder(emitted, counts[0].Value, compared, "finally", ".Drop();", "await Sink.FirstGuard(", counts[1].Value);
            if(shape == ObservationShape.CountBeforeList)
            {
                InOrder(emitted, compared, element.Value);
                InOrder(awaitRegion, "await Sink.FirstGuard(", counts[1].Value, element.Value);
            }

            return;
        }

        var observedMember = shape switch
        {
            ObservationShape.List or ObservationShape.ListLength => @"\[0\]",
            ObservationShape.ListElementProperty => @"\.Number",
            ObservationShape.Tuple => @"\.Item1",
            _ => @"\.Next",
        };
        var laterRead = Regex.Match(awaitRegion, $@"(?<seen>__e\d+) \|\| \(\((?<value>__e\d+) = __e\d+(?:\.GetValueOrDefault\(\))?{observedMember}\)");
        Assert.True(laterRead.Success, emitted);
        var seen = laterRead.Groups["seen"].Value;
        var value = laterRead.Groups["value"].Value;
        if(shape == ObservationShape.ListLength)
        {
            var lengthReads = Regex.Matches(emitted, @"(?<seen>__e\d+) \|\| \(\((?<value>__e\d+) = __e\d+\.Length\)");
            Assert.True(lengthReads.Count >= 3, emitted);
            Assert.All(lengthReads, read => Assert.Equal(lengthReads[0].Value, read.Value));
        }

        if(readBeforeGuard)
        {
            InOrder(emitted, $"{seen} || (({value} =", $"{value} is 8", "finally", ".Drop();",
                "await Sink.FirstGuard(", laterRead.Value, $"{value} is 7", "await Sink.SecondGuard(");
        }
        else
        {
            Assert.DoesNotContain($"{value} is 8", emitted);
            InOrder(emitted, "finally", ".Drop();", "await Sink.FirstGuard(", laterRead.Value, $"{value} is 7", "await Sink.SecondGuard(");
        }

        LiteralExpression number(int value)
        {
            return HandBuiltModel.Literal(f.Int32, value);
        }

        PropertyPattern nested(int value)
        {
            var compare = new ComparisonPattern(node, f.Int32, ComparisonKind.Equal, number(value));
            Pattern test = shape switch
            {
                ObservationShape.List => list(compare),
                ObservationShape.ListLength when value == 8 => new ConjunctionPattern(node, nextType,
                    [size("Length", new TypeResult(length), 1), list(compare)]),
                ObservationShape.ListLength => list(compare),
                ObservationShape.CountBeforeList when value == 8 => size(count.Property.Name, count, 8),
                ObservationShape.CountAfterList when value == 7 => size(count.Property.Name, count, 1),
                ObservationShape.CountBeforeList or ObservationShape.CountAfterList => list(compare),
                ObservationShape.ListElementProperty => new ListPattern(node,
                    [new ListPatternElement(new PropertyPattern(node, item, [member(numberField, item, compare)]), false, itemType)], nextType),
                ObservationShape.Tuple when value == 8 => new TuplePattern(node,
                    [compare, new CatchAllPattern(node, f.Int32, null)], nextType, null, null),
                ObservationShape.Tuple => new PropertyPattern(node, nextType,
                    [member(((TupleType)nextType).PositionalFields[0], nextType, compare)]),
                _ => compare,
            };
            return new PropertyPattern(node, info, [member(nextField, info, test)]);
        }

        ListPattern list(Pattern test)
        {
            return new ListPattern(node, [new ListPatternElement(test, false, itemType)], nextType)
            {
                CountMember = customList ? count : null,
                Reads = customList ? new CountedIndexer(indexer, f.Int32, count.Property) : null,
                Indexer = customList ? indexer : null,
            };
        }

        PropertyPattern size(string name, LookupResult resolved, int value)
        {
            var comparison = new ComparisonPattern(node, f.Int32, ComparisonKind.Equal, number(value));
            return new PropertyPattern(node, nextType, [new PropertySubpattern(node, name, comparison, f.Int32, resolved)]);
        }

        PropertySubpattern member(Field field, IMistType receiver, Pattern test)
        {
            return new PropertySubpattern(node, field.Name, test, field.Type, new FieldResult(field, receiver, []));
        }

        InvocationExpression awaited(string name)
        {
            var definition = f.Model.Type("Task<>");
            var task = new ConstructedType(definition, [f.Boolean]);
            var method = new Method(name, task, [], new MemberModifiers { IsStatic = true });
            var drop = new Method("Drop", f.Boolean, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = definition };
            var access = new MemberAccessExpression(node, f.Call(method), "Drop", f.Boolean);
            return new InvocationExpression(node, access, [], f.Boolean, drop, []);
        }
    }

    public enum ObservationShape
    {
        Direct,
        StackOnly,
        OptionalReference,
        OptionalValue,
        List,
        ListElementProperty,
        ListLength,
        CountBeforeList,
        CountAfterList,
        Tuple,
    }
}