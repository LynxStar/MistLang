using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private sealed class SuspendedOptionalPlan
    {
        private readonly HashSet<LocalVariable> boxed = [];
        private readonly Dictionary<LocalVariable, string> active = [];
        private readonly Dictionary<Block, List<(LocalVariable Local, bool Initialize)>> entries = [];
        private readonly Dictionary<Statement, List<StorageMove>> moves = [];

        public string? StorageName(LocalVariable local)
        {
            return boxed.Contains(local) ? LocalNames.Of(local) : active.GetValueOrDefault(local);
        }

        public void Add(LocalVariable local, OptionalCandidate entry, Block? home, bool parameter)
        {
            if(entry.Loans.Count == 0)
            {
                if(parameter)
                {
                    AddTo(entries, home!, (local, true));
                }
                else
                {
                    _ = boxed.Add(local);
                }

                return;
            }

            if(home is null || entry.HasAlias || entry.LastCallableUse > entry.Callable || DropInsertion.ReleasesInstalled(local.Type))
            {
                return;
            }

            var required = AtHome(entry.Required, home);
            var loans = AtHome(entry.Loans, home);
            if(required.Contains(null) || loans.Contains(null) || required.Overlaps(loans))
            {
                return;
            }

            AddTo(entries, home, (local, false));
            var storage = TemporaryName();
            var suspended = false;
            var created = false;
            // The native slot is authoritative while it is lent. Move only between statements, where no alias is live.
            foreach(var statement in home.Statements)
            {
                if(!suspended && required.Contains(statement))
                {
                    AddTo(moves, statement, new StorageMove(local, storage, Suspend: true, Declare: !created));
                    suspended = true;
                    created = true;
                }
                else if(suspended && loans.Contains(statement))
                {
                    AddTo(moves, statement, new StorageMove(local, storage, Suspend: false, Declare: false));
                    suspended = false;
                }
            }
        }

        public void EnterBlock(Block block, CSharpWriter writer)
        {
            if(!entries.TryGetValue(block, out var locals))
            {
                return;
            }

            foreach(var (local, initialize) in locals)
            {
                if(initialize)
                {
                    var name = TemporaryName();
                    writer.WriteLine($"var {name} = new {OptionalStorageType(local)}({LocalNames.Of(local)});");
                    active[local] = name;
                }
                else
                {
                    _ = active.Remove(local);
                }
            }
        }

        public void EmitMoves(Statement statement, CSharpWriter writer)
        {
            if(moves.TryGetValue(statement, out var changes))
            {
                foreach(var (local, storage, suspend, declare) in changes)
                {
                    var slot = LocalNames.Of(local);
                    if(declare)
                    {
                        writer.WriteLine($"var {storage} = new {OptionalStorageType(local)}({slot});");
                    }
                    else if(suspend)
                    {
                        writer.WriteLine($"{storage}.Optional = {slot};");
                    }
                    else
                    {
                        writer.WriteLine($"{slot} = {storage}.Optional;");
                    }

                    if(suspend)
                    {
                        active[local] = storage;
                    }
                    else
                    {
                        _ = active.Remove(local);
                    }
                }
            }
        }

        private static HashSet<Statement?> AtHome(IEnumerable<OptionalFrame?> sites, Block home)
        {
            return sites.Select(site =>
            {
                while(site is not null && !ReferenceEquals(site.Block, home))
                {
                    site = site.Parent;
                }

                return site?.Statement;
            }).ToHashSet();
        }

        private static void AddTo<TKey, TValue>(Dictionary<TKey, List<TValue>> plan, TKey key, TValue value) where TKey : notnull
        {
            if(!plan.TryGetValue(key, out var values))
            {
                values = [];
                plan.Add(key, values);
            }

            values.Add(value);
        }

        private sealed record StorageMove(LocalVariable Local, string Storage, bool Suspend, bool Declare);
    }
}