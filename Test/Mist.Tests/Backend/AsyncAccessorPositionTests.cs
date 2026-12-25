using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class AsyncAccessorPositionTests
{
    [Theory]
    [InlineData("conditional", "conditional or read-modify-write")]
    [InlineData("compound", "read-modify-write accessor")]
    [InlineData("coalescing", "coalescing accessor assignment")]
    [InlineData("from-end read", "counted index or slice")]
    [InlineData("from-end write", "counted index assignment")]
    [InlineData("property pattern", "property pattern")]
    [InlineData("list pattern", "list pattern")]
    [InlineData("enumeration", "synchronous enumeration")]
    [InlineData("object initializer", "object initializer")]
    [InlineData("collection initializer", "collection initializer")]
    [InlineData("method reference", "synchronous method reference")]
    [InlineData("swap", "swap of an accessor location")]
    [InlineData("replace", "replacement of an accessor location")]
    public void AccessorUseRequiringSynchronousStorageOrDispatchReportsAtTheUse(string form, string reason)
    {
        var f = new LifetimeFragments();
        var table = HandBuiltModel.Class("Table");
        var node = HandBuiltModel.Node(35);
        var get = new PropertyAccessor { ExpressionBody = f.Call(f.Risky) };
        var set = new PropertyAccessor { Body = HandBuiltModel.Block(LifetimeFragments.Run(f.Call(f.Risky))) };
        var property = new Property("Value", f.Int32, default) { Getter = get, Setter = set, DeclaringType = table };
        table.PropertiesList.Add(property);
        var indexer = new Indexer(f.Int32, [new Parameter("i", f.Int32)], default)
        {
            DeclaringType = table,
            Getter = new PropertyAccessor { ExpressionBody = f.Call(f.Risky) },
            Setter = new PropertyAccessor { Body = HandBuiltModel.Block(LifetimeFragments.Run(f.Call(f.Risky))) },
        };
        table.IndexersList.Add(indexer);
        var receiver = new LocalReferenceExpression(node, new LocalVariable("t", table));
        var value = HandBuiltModel.Literal(f.Int32, 1);
        var result = new PropertyResult(property, table, []);
        var access = new MemberAccessExpression(node, receiver, property.Name, f.Int32, isConditional: form == "conditional", member: result);
        var counted = new IndexExpression(node, receiver, value, f.Int32) { FromEnd = new CountedIndexer(indexer, f.Int32, property) };
        var add = new Method("Add", f.Void, [new Parameter("value", f.Int32)], default)
        {
            DeclaringType = table,
            Body = HandBuiltModel.Block(LifetimeFragments.Run(access)),
        };
        var subpattern = new PropertySubpattern(node, property.Name, new CatchAllPattern(node, f.Int32, null), f.Int32, result);
        var statement = form == "enumeration"
            ? (Statement)new ForEachStatement(f.Local("item", f.Int32), receiver, HandBuiltModel.Block()) { Current = property }
            : LifetimeFragments.Run(form switch
            {
                "conditional" => access,
                "compound" => new CompoundAssignmentExpression(node, access, BinaryOperatorKind.Add, value, f.Int32, null, IncrementForm.None),
                "coalescing" => new AssignmentExpression(node, access, value, f.Int32, isCoalescing: true),
                "from-end read" => counted,
                "from-end write" => new AssignmentExpression(node, counted, value, f.Int32),
                "property pattern" => new IsPatternExpression(node, receiver, new PropertyPattern(node, table, [subpattern]), f.Boolean),
                "list pattern" => new IsPatternExpression(node, receiver, new ListPattern(node, [], table) { CountMember = result }, f.Boolean),
                "object initializer" => new NewExpression(node, table, [], null, [new ObjectInitializerAssignment(node, property.Name, value, f.Int32, member: result)], null),
                "collection initializer" => new NewExpression(node, table, [], null, [new ObjectInitializerAssignment(node, null, value, f.Int32, add)], null),
                "method reference" => new FunctionReferenceExpression(node, receiver, add, new FunctionType([f.Int32], f.Void)),
                "swap" => new SwapExpression(node, access, LifetimeFragments.Ref(f.Local("n", f.Int32)), f.Int32),
                "replace" => new ReplaceExpression(node, access, value, f.Int32),
                _ => throw new ArgumentOutOfRangeException(nameof(form)),
            });
        table.MethodsList.AddRange([add, new Method("Use", f.Void, [], default) { DeclaringType = table, Body = HandBuiltModel.Block(statement) }]);
        var unit = new CompilationUnit { SourcePath = "table.mist" };
        unit.Types.Add(table);
        f.Model.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        f.Model.Model.TaskDrops.RecordDrop(f.Risky);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        var diagnostics = new DiagnosticBag();

        if(form == "conditional")
        {
            BodyEmitter.EmitExpression(access, new CSharpWriter(), diagnostics);
        }
        else
        {
            Assert.True(AsyncMemberUses.Refused(f.Model.Model, diagnostics));
        }

        var diagnostic = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal(BackendDiagnostics.AsyncMemberPosition.Number, diagnostic.Number);
        Assert.Contains(reason, diagnostic.Message);
        Assert.Equal(35, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }
}