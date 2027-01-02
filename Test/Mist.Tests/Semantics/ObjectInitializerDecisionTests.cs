using System.Reflection;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ObjectInitializerDecisionTests
{
    private static readonly ClassType Owner = HandBuiltModel.Class("Owner");
    private static readonly ClassType Stored = HandBuiltModel.Class("Stored");

    // The two targets disagree on whether the entry base class can be derived from, and no other stand-in is of neither form.
    private static readonly PropertyAssignmentNode NeitherForm = null!;

    [Fact]
    public void TheSelectedTargetHoldsTheRules()
    {
        var target = typeof(ObjectInitializerDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(ObjectInitializerBinder).Assembly;

        Assert.All([typeof(ObjectInitializers), typeof(IInitializerSteps), typeof(IInitializerChoice), typeof(InitializerStorage)], type =>
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        });
    }

    [Fact]
    public void AnAbsentBlockAndAnEmptyOneHaveNoEntries()
    {
        var entries = new PropertyAssignmentListNode { PropertyAssignment = Named("field") };

        Assert.Null(ObjectInitializers.Entries(null));
        Assert.Null(ObjectInitializers.Entries(new PropertyInitializerBlockNode()));
        Assert.Same(entries, ObjectInitializers.Entries(new PropertyInitializerBlockNode { Assignments = entries }));
    }

    [Theory]
    [InlineData("field", "find failed? value:Stored:False admit:Stored convert:Stored own assign:Stored:False")]
    [InlineData("property", "find failed? value:Stored:False admit:Stored convert:Stored own assign:Stored:False")]
    [InlineData("failed", "find failed? value:Stored:True admit:Stored convert:Stored own assign:Stored:False")]
    [InlineData("reported", "find failed? value:Stored:False admit:Stored convert:Stored own assign:Stored:True")]
    [InlineData("static", "find refuse:Static value::False admit: convert: own assign::True")]
    [InlineData("reported static", "find value::False admit: convert: own assign::True")]
    [InlineData("method", "find refuse:NotStorage value::False admit: convert: own assign::True")]
    [InlineData("missing", "find value::False admit: convert: own assign::True")]
    [InlineData("silent", "find value::False admit: convert: own assign::False")]
    public void ANamedEntryFindsItsTargetBeforeItsValueAndIsRefusedOnce(string name, string events)
    {
        Assert.Equal(events, Bound(Named(name)));
    }

    [Theory]
    [InlineData("method", "", "value find choose close:T record:T close:Stored convert append:selected:Stored:False")]
    [InlineData("refusing", "", "value find choose retain append:none::False")]
    [InlineData("no methods", "", "value find append:none::True")]
    [InlineData("field", "", "value find call:Stored append:none::True")]
    [InlineData("property", "", "value find call:Stored append:none::True")]
    [InlineData("field", "reported", "value find append:none::True")]
    [InlineData("missing", "reported", "value find append:none::True")]
    [InlineData("missing", "", "value find append:none::True")]
    public void AnElementIsBoundBeforeItsAddIsFoundAndChosen(string add, string reported, string events)
    {
        Assert.Equal(events, Bound(new Steps { Add = add, AddIsReported = reported.Length > 0 }, Element()));
    }

    [Fact]
    public void EntriesOfEveryFormAreBoundInWrittenOrderAndAnUnsupportedOneRecordsNothing()
    {
        var steps = new Steps { Add = "missing" };
        PropertyAssignmentNode[] written = [Element(), NeitherForm, Named("silent"), Element()];

        Assert.Equal(
            "value find append:none::True form find value::False admit: convert: own assign::False value find append:none::True",
            Bound(steps, written));
        Assert.Equal([written[0], written[2], written[3]], steps.Recorded);
    }

    [Theory]
    [InlineData("static field", InitializerRefusal.Static)]
    [InlineData("static property", InitializerRefusal.Static)]
    [InlineData("method", InitializerRefusal.NotStorage)]
    [InlineData("no methods", InitializerRefusal.NotStorage)]
    [InlineData("type", InitializerRefusal.NotStorage)]
    [InlineData("variant", InitializerRefusal.NotStorage)]
    [InlineData("field", InitializerRefusal.None)]
    [InlineData("property", InitializerRefusal.None)]
    [InlineData("missing", InitializerRefusal.None)]
    [InlineData("ambiguous", InitializerRefusal.None)]
    public void ANameIsRefusedByWhatItNames(string named, object expected)
    {
        Assert.Equal(expected, ObjectInitializers.RefusalOf(Found(named), new Steps()));
    }

    private static string Bound(params PropertyAssignmentNode[] entries)
    {
        return Bound(new Steps(), entries);
    }

    private static string Bound(Steps steps, params PropertyAssignmentNode[] entries)
    {
        ObjectInitializers.Bind(new PropertyAssignmentListNode { PropertyAssignment = entries[0], PropertyAssignments = [.. entries.Skip(1)] }, steps);
        return string.Join(" ", steps.Events);
    }

    private static NamedPropertyAssignmentPropertyAssignmentNode Named(string name)
    {
        return new() { Name = BindingFragments.Token(name), Value = new AssignmentFormExpressionNode() };
    }

    private static CollectionElementAssignmentPropertyAssignmentNode Element()
    {
        return new() { Value = new AssignmentFormExpressionNode() };
    }

    private static LookupResult Found(string named)
    {
        var modifiers = new MemberModifiers { IsStatic = named.Contains("static") };
        return named switch
        {
            "property" or "static property" => new PropertyResult(new Property("Value", Stored, modifiers), Owner, []),
            "method" or "refusing" => new MethodGroupResult([Add()]),
            "no methods" => new MethodGroupResult([]),
            "type" => new TypeResult(Stored),
            "variant" => new EnumMemberResult(new EnumMember("Value", false, null), Owner),
            "ambiguous" => new AmbiguousResult([], 0),
            "missing" or "silent" => new NotFoundResult(),
            _ => new FieldResult(new Field("Value", Stored, OwnershipKind.Unrestricted, modifiers), Owner, []),
        };
    }

    private static Method Add()
    {
        var add = new Method("Add", Stored, [new Parameter("item", Stored)], new MemberModifiers());
        add.TypeParametersList.Add(new TypeParameter("T", 0, new Scope(null), null));
        return add;
    }

    private sealed class Value : IFailureValue
    {
        public IMistType Type => Stored;
    }

    private sealed class Choice(Steps steps, IMethod? selected) : IInitializerChoice
    {
        public IMethod? Selected { get; } = selected;

        public IMistType Close(IMistType declared)
        {
            steps.Events.Add($"close:{declared.Name}");
            return declared;
        }

        public void Record(IReadOnlyList<IMistType> arguments)
        {
            steps.Events.Add($"record:{string.Join(",", arguments.Select(argument => argument.Name))}");
        }

        public IFailureValue Convert()
        {
            return steps.Next("convert");
        }

        public IFailureValue Retain()
        {
            return steps.Next("retain");
        }
    }

    private sealed class Steps : IInitializerSteps
    {
        private IFailureValue? latest;
        private bool failing;

        public string Add { get; init; } = "missing";

        public bool AddIsReported { get; init; }

        public List<string> Events { get; } = [];

        public List<PropertyAssignmentNode> Recorded { get; } = [];

        public IFailureValue Next(string step)
        {
            Events.Add(step);
            return latest = new Value();
        }

        public InitializerStorage Storage(NamedPropertyAssignmentPropertyAssignmentNode entry)
        {
            Events.Add("find");
            var name = entry.Name.Lexeme;
            failing = name == "failed";
            return new InitializerStorage(
                name is "field" or "property" or "failed" or "reported" ? Stored : null, Found(name), name.StartsWith("reported") || name == "missing");
        }

        public IReadOnlyList<IMethod>? Methods(LookupResult found)
        {
            return (found as MethodGroupResult)?.Methods;
        }

        public bool IsEnumMember(LookupResult found)
        {
            return found is EnumMemberResult;
        }

        public bool IsTypeFailed(LookupResult found)
        {
            Events.Add("failed?");
            return failing;
        }

        public void Refuse(NamedPropertyAssignmentPropertyAssignmentNode entry, InitializerRefusal refusal)
        {
            Events.Add($"refuse:{refusal}");
        }

        public void RefuseForm(PropertyAssignmentNode entry)
        {
            Events.Add("form");
        }

        public void RefuseCall(PropertyAssignmentNode entry, IMistType stored)
        {
            Events.Add($"call:{stored.Name}");
        }

        IFailureValue IInitializerSteps.Value(ExpressionNode written)
        {
            return Next("value");
        }

        public IFailureValue ValueFor(ExpressionNode written, IMistType? target, bool isFailed)
        {
            return Next($"value:{target?.Name}:{isFailed}");
        }

        public IFailureValue Admit(IFailureValue value, IMistType? target)
        {
            return After(value, $"admit:{target?.Name}");
        }

        public IFailureValue Convert(IFailureValue value, IMistType? target)
        {
            return After(value, $"convert:{target?.Name}");
        }

        public IFailureValue Own(IFailureValue value, LookupResult found)
        {
            return After(value, "own");
        }

        public InitializerMember FindAdd(PropertyAssignmentNode entry)
        {
            Events.Add("find");
            return new InitializerMember(Found(Add), null, AddIsReported);
        }

        public IInitializerChoice Choose(PropertyAssignmentNode entry, InitializerMember add, IFailureValue value)
        {
            Assert.Same(latest, value);
            Events.Add("choose");
            return new Choice(this, Add == "refusing" ? null : Methods(add.Found)![0]);
        }

        public void Assign(
            NamedPropertyAssignmentPropertyAssignmentNode entry, IFailureValue value, IMistType? target, LookupResult found, bool isTargetFailed)
        {
            Record(entry, value, $"assign:{target?.Name}:{isTargetFailed}");
        }

        public void Append(
            PropertyAssignmentNode entry, IFailureValue value, IInitializerChoice? selected, IReadOnlyList<IMistType>? parameterTypes, bool isTargetFailed)
        {
            var types = string.Join(",", (parameterTypes ?? []).Select(type => type.Name));
            Record(entry, value, $"append:{(selected is null ? "none" : "selected")}:{types}:{isTargetFailed}");
        }

        private IFailureValue After(IFailureValue value, string step)
        {
            Assert.Same(latest, value);
            return Next(step);
        }

        private void Record(PropertyAssignmentNode entry, IFailureValue value, string step)
        {
            Assert.Same(latest, value);
            Events.Add(step);
            Recorded.Add(entry);
        }
    }
}