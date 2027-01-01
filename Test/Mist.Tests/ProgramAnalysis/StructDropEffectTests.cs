using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class StructDropEffectTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ADeclaredDropJudgesInheritedStorage(bool property, bool pure)
    {
        var parent = HandBuiltModel.Struct("Parent");
        var child = HandBuiltModel.Struct("Child");
        child.BaseType = parent;
        parent.Modifiers = child.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        if(property)
        {
            parent.PropertiesList.Add(new Property("Kept", f.Shared, default)
            {
                DeclaringType = parent,
                Getter = new PropertyAccessor { IsAuto = true },
                Setter = new PropertyAccessor { IsAuto = true },
            });
        }
        else
        {
            parent.FieldsList.Add(new Field("Kept", f.Shared, default, default) { DeclaringType = parent });
        }

        var drop = DeclareDrop(child);
        CheckPurity(drop.Body!, drop, f.Shared.MethodsList.Single(), pure);
    }

    [Fact]
    public void AnInheritedFieldUsesThePayloadOfTheConstructedBase()
    {
        var parent = HandBuiltModel.Struct("Parent<>");
        var parameter = new TypeParameter("T", 0, parent.Scope, parent);
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Relevant));
        parent.TypeParametersList.Add(parameter);
        parent.FieldsList.Add(new Field("Kept", parameter, default, default) { DeclaringType = parent });
        var child = HandBuiltModel.Struct("Child");
        child.BaseType = new ConstructedType(parent, [f.Shared]);
        parent.Modifiers = child.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        var drop = DeclareDrop(child);

        Assert.Same(f.Shared.MethodsList.Single(), Assert.Single(LocalLifetimes.Releases(new FlowGraphs(), drop.Body!, drop)).Drop);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnExplicitInheritedDropJudgesTheReceiversAdditionalStorage(bool pure)
    {
        CheckPurity(HandBuiltModel.Block(Run(InheritedCall())), null, f.Token.MethodsList.Single(), pure);
    }

    [Fact]
    public void AnExplicitInheritedDropUsesTheContextHeldAtTheCall()
    {
        var call = InheritedCall();
        var scope = With(HandBuiltModel.Literal(f.Int32, 1L), HandBuiltModel.Block(Run(call)));
        var body = HandBuiltModel.Block(scope);
        var program = new AnalysisScope([], [new SourceRoot(body, null, MistAssembly.Synthetic, null)], [], []);

        var sites = new ContextCalls(new FlowGraphs(), program, f.Model.Interner).Sites;

        var release = Assert.Single(sites, site => ReferenceEquals(site.Callee, f.Token.MethodsList.Single()));
        Assert.Same(call, release.About);
        Assert.True(release.Holds(f.Int32));
    }

    private Method DeclareDrop(StructType child)
    {
        var drop = new Method("Drop", f.Void, [], new MemberModifiers { IsPure = true })
        {
            DeclaringType = child,
            Body = HandBuiltModel.Block(),
            DeclarationNode = HandBuiltModel.Node(),
        };
        child.MethodsList.Add(drop);

        return drop;
    }

    private InvocationExpression InheritedCall()
    {
        var child = (StructType)f.Inheriting(isStruct: true);
        child.FieldsList.Add(new Field("Added", f.Token, default, default) { DeclaringType = child });
        var method = ((StructType)child.BaseType!).MethodsList.Single();
        var access = new MemberAccessExpression(HandBuiltModel.Node(), Ref(f.Local("b", child)), "Drop", f.Void);
        return new InvocationExpression(HandBuiltModel.Node(), access, [], f.Void, method, []);
    }

    private static void CheckPurity(object body, Method? method, Method payloadDrop, bool pure)
    {
        var origins = new Origins(new FlowGraphs(), body, method, ScopeKind.Pure);
        var findings = PurityJudge.Judge(body, ScopeKind.Pure, ScopeDescription.Of(ScopeKind.Pure, method), origins,
            member => !pure && ReferenceEquals(member, payloadDrop) ? Promise.None : Promise.Declared(new MemberModifiers { IsPure = true }));

        Assert.Equal(pure ? [] : new[] { "MIST0139" }, findings.Select(finding => finding.Descriptor.Number.Value));
    }
}