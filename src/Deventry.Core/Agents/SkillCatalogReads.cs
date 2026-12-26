namespace Deventry.Core.Agents;

/// <summary>Only concurrent previews share a read. Native writes recheck their targets directly with the provider.</summary>
public sealed class SkillCatalogReads
{
    private sealed class Read
    {
        public Read(IAgentSkills provider, SkillQuery query)
        {
            var token = Stop.Token;
            Result = Task.Run(() => provider.ListAsync(query, token), token);
        }

        public CancellationTokenSource Stop { get; } = new();
        public Task<SkillCatalog> Result { get; }
        public List<CancellationToken> Readers { get; } = [];
    }

    private readonly Lock _lock = new();
    private readonly Dictionary<(IAgentSkills Provider, SkillQuery Query), Read> _pending = [];

    public async Task<SkillCatalog> ReadAsync(IAgentSkills provider, SkillQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var key = (provider, query);
        Read read;
        lock (_lock)
        {
            // A refresh can follow Cancel before the previous await has run its finally.
            if (!_pending.TryGetValue(key, out var found) || found.Result.IsCompleted || found.Readers.All(t => t.IsCancellationRequested))
            {
                _pending[key] = found = new Read(provider, query);
            }
            read = found;
            read.Readers.Add(cancellationToken);
        }
        try
        {
            return await read.Result.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            bool last;
            lock (_lock)
            {
                read.Readers.Remove(cancellationToken);
                last = read.Readers.Count == 0;
                if (last && _pending.GetValueOrDefault(key) == read)
                {
                    _pending.Remove(key);
                }
            }
            if (last)
            {
                if (!read.Result.IsCompleted)
                {
                    read.Stop.Cancel();
                }
                read.Stop.Dispose();
            }
        }
    }

    public void Forget(IAgentSkills provider)
    {
        lock (_lock)
        {
            foreach (var key in _pending.Keys.Where(k => k.Provider == provider).ToArray())
            {
                _pending.Remove(key);
            }
        }
    }
}
