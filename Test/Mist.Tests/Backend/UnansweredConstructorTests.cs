using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

// class Tw<X> { public Tw(<first> k) {} public Tw(<second> k) {} } closes `Y : new(A)` at both of its constructors.
[Trait("Tier", "1")]
public sealed class UnansweredConstructorTests
{
    private readonly GenericDefaultShapes shapes = new();
    private readonly ProgramModel.Model.ProgramModel model = new HandBuiltModel().Model;

    [Theory]
    [InlineData("X", "int", true)]
    [InlineData("Box<X>", "Box<int>", true)]
    [InlineData("Box<X>", "int", false)]
    [InlineData("string", "int", false)]
    public void AConstraintIsUnansweredWhereAClosingMakesTwoInterfacesOfOneTypeTheSame(string first, string second, bool unanswered)
    {
        var assembly = model.AddSelfAssembly("Probe");
        var maker = shapes.Type("Maker<,>");
        var made = Parameter(maker, "Y", 0);
        made.ConstraintsList.Add(new ConstructorConstraint([Parameter(maker, "A", 1)]));
        var box = shapes.Type("Box<>");
        _ = Parameter(box, "B", 0);
        var two = shapes.Type("Tw<>");
        var open = Parameter(two, "X", 0);
        box.Assembly = maker.Assembly = two.Assembly = assembly;
        var closed = new ConstructedType(two, [shapes.String]);

        foreach(var written in new[] { first, second })
        {
            two.ConstructorsList.Add(new Constructor("Tw", two, [new Parameter("k", input(written, open))], DeclarationFragments.Public) { DeclaringType = two });
            model.ConstructorConstraintClosures.RecordType(maker, [closed, input(written, shapes.String)], HandBuiltModel.Node());
        }

        var closures = ConstraintClosureMap.Build(model, new DiagnosticBag());
        var found = closures.Unanswered().Distinct().ToList();

        Assert.Equal(unanswered ? [made] : [], found);
        Assert.Equal(2, closures.For(two).Count);
        using var witnesses = ClosingWitnesses.Enter([], unansweredParameters: found);
        Assert.Equal(unanswered ? 0 : 2, closures.For(two).Count);

        IMistType input(string spelled, IMistType parameter)
        {
            return spelled switch
            {
                "X" => parameter,
                "Box<X>" => new ConstructedType(box, [parameter]),
                "Box<int>" => new ConstructedType(box, [shapes.Integer]),
                "string" => shapes.String,
                _ => shapes.Integer,
            };
        }
    }

    private static TypeParameter Parameter(ConcreteType owner, string name, int ordinal)
    {
        var parameter = new TypeParameter(name, ordinal, owner.Scope, owner);
        owner.TypeParametersList.Add(parameter);
        return parameter;
    }
}