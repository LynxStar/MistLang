using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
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

namespace Mist.Tests.Backend;

/// <summary>
/// <c>Vault</c> absorbs a body that writes what is private to <c>Account</c> with an operand read from <c>this</c>,
/// which no C# lambda inside a struct may name (specs/struct-inheritance 3.4).
/// </summary>
[Trait("Tier", "2")]
public sealed class AbsorbedWriteReachTests
{
    private readonly HandBuiltModel model = new();
    private readonly StructType account = HandBuiltModel.Struct("Account");
    private readonly StructType vault = HandBuiltModel.Struct("Vault");
    private readonly Field open;

    public AbsorbedWriteReachTests()
    {
        vault.BaseType = account;
        open = new Field("Open", Integer, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = account };
        account.FieldsList.Add(open);
    }

    private ClassType Integer => model.Type("Int32");

    [Theory]
    [InlineData("assignment", "return other.Level = this.Open;", "__Absorbed_Probe_Account_set_Level(__t, __v), (int)(this.Open))")]
    [InlineData("compound", "return other.Level += this.Open;", "+ (this.Open)) : default!)")]
    [InlineData("postfix", "return other.Level++;", "__Absorbed_Probe_Account_get_Level(other)")]
    [InlineData("coalescing", "return other.Spare ??= this.Open;", "__Absorbed_Probe_Account_get_Spare(other) ??")]
    [InlineData("initializer", "Level = this.Open", "__Absorbed_Probe_Account_set_Level(__t, __v), (int)(this.Open))")]
    [InlineData("conditional", "[0].Tell(this.Open);", "if (MistOwnership.PresentPayload(ref maybe) is { IsEmpty: false } ")]
    public void AnAbsorbedWrite_KeepsAnOperandReadFromThisOutsideEveryLambda(string form, string written, string expected)
    {
        var write = Write(form);
        account.MethodsList.Add(new Method("Run", form == "conditional" ? model.Type("Void") : write.Type, [], DeclarationFragments.Public)
        {
            DeclaringType = account,
            Body = HandBuiltModel.Block(form == "conditional" ? new ExpressionStatement(write) : new ReturnStatement(write, write.Type)),
        });

        Assert.Contains(written, Emit(account), StringComparison.Ordinal);
        var text = Emit(vault);
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.DoesNotMatch(new Regex(@"=> (\{[^}]*|\w+\([^)]*)\bthis\b"), text);
    }

    [Theory]
    [InlineData("property", "set_Spare(__t, __v), (int?)(null))")]
    [InlineData("static property", "set_Spare(__t, __v), (int?)(null))")]
    [InlineData("switch", "set_Spare(__t, __v), (int?)(this.Open switch { 5 => null, var _ => 3 }))")]
    [InlineData("initializer", "set_Spare(__t, __v), (int?)(null))")]
    [InlineData("indexer", "__Absorbed_Stored(other, (int?)(null), (in __t, __k, __v) => ")]
    [InlineData("indexer", "set_Item(__t, __k, __v), (int?)(null))")]
    [InlineData("compound", "((int?)(null) is var ")]
    [InlineData("postfix", "((int?)(null) is var ")]
    [InlineData("coalescing", "((int?)(null) is var ")]
    public void AnAbsorbedWrite_TypesAValueAndAKeyThatHaveNoTypeInCSharp(string form, string expected)
    {
        var write = Untyped(form);
        account.MethodsList.Add(new Method("Run", write.Type, [], DeclarationFragments.Public)
        {
            DeclaringType = account,
            Body = HandBuiltModel.Block(new ReturnStatement(write, write.Type)),
        });

        Assert.Contains(expected, Emit(vault), StringComparison.Ordinal);
    }

    [Fact]
    public void AnAbsorbedIndexerWrite_AdmitsARefStructKey()
    {
        account.MethodsList.Add(new Method("Run", Optional(Integer), [], DeclarationFragments.Public)
        {
            DeclaringType = account,
            Body = HandBuiltModel.Block(new ReturnStatement(Untyped("postfix"), Optional(Integer))),
        });

        var helpers = Emit(vault).Split('\n').Where(line => line.Contains("<__TTarget, __TKey, __T>(in __TTarget target", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, helpers.Count);
        Assert.All(helpers, line => Assert.Contains("where __TKey : allows ref struct", line, StringComparison.Ordinal));
    }

    private Expression Untyped(string form)
    {
        var node = HandBuiltModel.Node();
        var optional = Optional(Integer);
        var absent = new VoidLiteralExpression(node, VoidReading.Absence, optional);
        switch(form)
        {
            case "property":
                return StoreFragments.Assign(On(Declare("Spare", optional)), absent);

            case "static property":
                return StoreFragments.Assign(new PropertyReferenceExpression(node, Declare("Spare", optional, isStatic: true)), absent);

            case "switch":
                var selected = new SwitchExpression(node, new FieldReferenceExpression(node, open),
                [
                    new SwitchArm(node, new ComparisonPattern(node, Integer, ComparisonKind.Equal, HandBuiltModel.Literal(Integer, 5L)), null, absent),
                    new SwitchArm(node, new CatchAllPattern(node, Integer, null), null, HandBuiltModel.Literal(Integer, 3L)),
                ], optional);
                return StoreFragments.Assign(On(Declare("Spare", optional)), selected);

            case "initializer":
                var spare = Declare("Spare", optional);
                return new NewExpression(node, account, [], null, [new ObjectInitializerAssignment(node, "Spare", absent, optional, member: new PropertyResult(spare, account, []))], []);
        }

        var indexer = new Indexer(optional, [new Parameter("at", optional)], new MemberModifiers { Accessibility = Accessibility.Private })
        {
            DeclaringType = account,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(Integer, 4L), optional)) },
            Setter = new PropertyAccessor { Body = HandBuiltModel.Block() },
        };
        account.IndexersList.Add(indexer);
        var element = new IndexExpression(node, new LocalReferenceExpression(node, new LocalVariable("other", account)), absent, optional) { Indexer = indexer, ParameterType = optional };
        return form switch
        {
            "compound" => StoreFragments.Compound(element, HandBuiltModel.Literal(Integer, 1L)),
            "postfix" => new CompoundAssignmentExpression(node, element, BinaryOperatorKind.Add, HandBuiltModel.Literal(Integer, 1L), optional, null, IncrementForm.Postfix),
            _ => StoreFragments.Assign(element, form == "coalescing" ? HandBuiltModel.Literal(Integer, 1L) : absent, form == "coalescing"),
        };
    }

    private Expression Write(string form)
    {
        var level = Declare("Level", Integer);
        var node = HandBuiltModel.Node();
        var value = new FieldReferenceExpression(node, open);
        switch(form)
        {
            case "assignment":
                return StoreFragments.Assign(On(level), value);

            case "compound":
                return StoreFragments.Compound(On(level), value);

            case "postfix":
                return new CompoundAssignmentExpression(node, On(level), BinaryOperatorKind.Add, HandBuiltModel.Literal(Integer, 1L), Integer, null, IncrementForm.Postfix);

            case "coalescing":
                return StoreFragments.Assign(On(Declare("Spare", Optional(Integer))), value, isCoalescing: true);

            case "initializer":
                return new NewExpression(node, account, [], null, [new ObjectInitializerAssignment(node, "Level", value, Integer, member: new PropertyResult(level, account, []))], []);

            default:
                var tell = new Method("Tell", model.Type("Void"), [new Parameter("amount", Integer)], new MemberModifiers { Accessibility = Accessibility.Private })
                {
                    DeclaringType = account,
                    Body = HandBuiltModel.Block(),
                };
                account.MethodsList.Add(tell);
                var access = new MemberAccessExpression(node, new LocalReferenceExpression(node, new LocalVariable("maybe", Optional(account))), "Tell", tell.ReturnType, isConditional: true);
                return new InvocationExpression(node, access, [value], tell.ReturnType, tell, [Integer]);
        }
    }

    private MemberAccessExpression On(Property property)
    {
        var other = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("other", account));
        return new MemberAccessExpression(HandBuiltModel.Node(), other, property.Name, property.Type, member: new PropertyResult(property, account, []));
    }

    private Property Declare(string name, IMistType type, bool isStatic = false)
    {
        var property = new Property(name, type, new MemberModifiers { Accessibility = Accessibility.Private, IsStatic = isStatic })
        {
            DeclaringType = account,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(Integer, 4L), type)) },
            Setter = new PropertyAccessor { Body = HandBuiltModel.Block() },
        };
        account.PropertiesList.Add(property);
        return property;
    }

    private UnionType Optional(IMistType held)
    {
        return new UnionType([held, model.Type("Void")]);
    }

    private string Emit(StructType type)
    {
        var (writer, diagnostics, anyEmitted) = (new CSharpWriter(), new DiagnosticBag(), false);
        TypeEmitter.Emit(type, ConstraintClosureMap.Build(model.Model, diagnostics), model.Model.VariadicUses, writer, diagnostics, ref anyEmitted);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}