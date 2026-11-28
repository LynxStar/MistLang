using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.Helpers;

internal sealed class FieldLeaseFragments
{
    public FieldLeaseFragments()
    {
        F.Engine.MethodsList.Add(new Method("Clone", F.Engine, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = F.Engine });
        Spare = Hold(Car, "Spare", F.Engine);
        Main = Hold(Car, "Main", F.Engine);
        Count = Hold(Car, "Count", F.Int32);
        In = Hold(Car, "In", Inner);
        Nested = Hold(Inner, "Spare", F.Engine);
        Get = F.Method(F.Engine, "Get", ThisTier.ReadonlyRef);
        Direct = F.Body(Car, "Direct", null, Run(Assign(Access(This(Car), Spare), New(F.Engine))));
        Bump = F.Body(Car, "Bump", null, Run(Assign(Access(This(Car), Count), HandBuiltModel.Literal(F.Int32, 1L))));
        Peek = F.Body(Car, "Peek", null, Run(Access(This(Car), Count)));
        Deep = F.Body(Car, "Deep", null, Run(Assign(Access(Access(This(Car), In), Nested), New(F.Engine))));
        SetsSpare = Settable("SetsSpare", Assign(Access(This(Car), Spare), New(F.Engine)));
        SetsCount = Settable("SetsCount", Assign(Access(This(Car), Count), HandBuiltModel.Literal(F.Int32, 2L)));
        CountsSpare = Settable("CountsSpare", Assign(Access(This(Car), Count), Access(Access(This(Car), Spare), F.Rpm)));
        SetsThroughProperty = F.Body(Car, "SetsThroughProperty", null, Run(Set(This(Car), SetsSpare)));
        Look = Static("Look", F.Void, Tiered("e", F.Engine, OwnershipKind.Unrestricted, isRef: true, isReadonly: true));
        Keep = Static("Keep", F.Void, Tiered("e", F.Engine, OwnershipKind.Owned));
        Lend = Static("Lend", F.Void, Tiered("c", Car, OwnershipKind.Borrowed));
        Give = Static("Give", F.Void, Tiered("c", Car, OwnershipKind.Owned));
        Built = new Constructor("Garage", Garage, [Tiered("c", Car, OwnershipKind.Borrowed)], DeclarationFragments.Public) { DeclaringType = Garage };
    }

    public OwnedSlotFragments F { get; } = new();

    public ClassType Car { get; } = Class("Car", new MemberModifiers { IsOwned = true });

    public ClassType Inner { get; } = Class("Inner", new MemberModifiers { IsOwned = true });

    public ClassType Garage { get; } = Class("Garage", new MemberModifiers { IsOwned = true });

    public Field Spare { get; }

    public Field Main { get; }

    public Field Count { get; }

    public Field In { get; }

    public Field Nested { get; }

    public Method Get { get; }

    public Method Direct { get; }

    public Method Bump { get; }

    public Method Peek { get; }

    public Method Deep { get; }

    public Property SetsSpare { get; }

    public Property SetsCount { get; }

    public Property CountsSpare { get; }

    public Method SetsThroughProperty { get; }

    public Method Look { get; }

    public Method Keep { get; }

    public Method Lend { get; }

    public Method Give { get; }

    public Constructor Built { get; }

    public IReadOnlyList<Diagnostic> Diagnose(Block body, object? member)
    {
        return
        [
            .. F.Model.Analyze(new OwnershipAnalyzer(), body, member: member), .. F.Model.Analyze(new TierAnalyzer(), body, member: member),
            .. F.Model.Analyze(new TierInferenceAnalyzer(), body, member: member),
        ];
    }

    public IDisposable Entered(params ExtensionBlock[] blocks)
    {
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.AddRange([Car, Inner, Garage, F.Engine]);
        unit.Extensions.AddRange(blocks);
        F.Model.Model.AddSelfAssembly("Probe", isLibrary: true).CompilationUnits.Add(unit);
        return FlowGraphs.Enter(F.Model.Model);
    }

    public static AssignmentExpression Set(Expression holder, Property property, int offset = 0)
    {
        var target = new MemberAccessExpression(HandBuiltModel.Node(offset), holder, property.Name, property.Type, member: new PropertyResult(property, holder.Type, []));
        return Assign(target, HandBuiltModel.Literal(property.Type, 7L));
    }

    public static Parameter Tiered(string name, IMistType type, OwnershipKind ownership, bool isRef = false, bool isReadonly = false)
    {
        return new Parameter(name, type, new ParameterModifier(isReadonly, isRef, ownership)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(37) };
    }

    public static CloneExpression Into(LocalVariable into, Expression source, LocalVariable? from = null)
    {
        return new CloneExpression(source.Node, source) { PendingInto = into, PendingFrom = from };
    }

    public static InvocationExpression Pass(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }

    public NewExpression Build(params Expression[] arguments)
    {
        return new NewExpression(HandBuiltModel.Node(), Garage, arguments, Built, [], [.. Built.ParametersList.Select(parameter => parameter.Type)]);
    }

    private Property Settable(string name, Expression write)
    {
        var property = new Property(name, F.Int32, DeclarationFragments.Public)
        {
            DeclaringType = Car,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(F.Int32, 1L), F.Int32)) },
            Setter = new PropertyAccessor { Body = HandBuiltModel.Block(Run(write)) },
        };
        Car.PropertiesList.Add(property);
        return property;
    }
}