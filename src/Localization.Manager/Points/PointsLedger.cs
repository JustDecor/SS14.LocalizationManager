using System.Text.Json;

namespace Localization.Manager.Points;

/// <summary>Рахунок одного учасника: бали, голоси й затверджені пропозиції.</summary>
public sealed record PointsEntry(string UserId, int Points, int Votes, int ApprovedProposals);

/// <summary>
/// Журнал балів за активність: участь у голосуваннях і затверджені пропозиції.
/// Потокобезпечний. Якщо задано шлях до файлу — зберігає стан у JSON і переживає перезапуск.
/// </summary>
public sealed class PointsLedger
{
    public const int VotePoints = 1;
    public const int ApprovedProposalPoints = 5;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string? _filePath;
    private readonly object _gate = new();
    private readonly Dictionary<string, Account> _accounts = new(StringComparer.Ordinal);

    public PointsLedger(string? filePath = null)
    {
        _filePath = string.IsNullOrWhiteSpace(filePath) ? null : filePath;
        if (_filePath is not null)
        {
            Load(_filePath);
        }
    }

    public int AwardVote(string userId, int points = VotePoints) => Award(userId, points, vote: true, proposal: false);

    public int AwardApprovedProposal(string userId, int points = ApprovedProposalPoints) =>
        Award(userId, points, vote: false, proposal: true);

    public PointsEntry? Get(string userId)
    {
        lock (_gate)
        {
            return _accounts.TryGetValue(userId, out Account? a)
                ? new PointsEntry(userId, a.Points, a.Votes, a.ApprovedProposals)
                : null;
        }
    }

    /// <summary>Топ учасників за балами; при рівності — за кількістю голосів, далі за ID.</summary>
    public IReadOnlyList<PointsEntry> Top(int limit = 10)
    {
        int bounded = Math.Clamp(limit, 1, 25);
        lock (_gate)
        {
            return _accounts
                .Select(p => new PointsEntry(p.Key, p.Value.Points, p.Value.Votes, p.Value.ApprovedProposals))
                .OrderByDescending(e => e.Points)
                .ThenByDescending(e => e.Votes)
                .ThenBy(e => e.UserId, StringComparer.Ordinal)
                .Take(bounded)
                .ToList();
        }
    }

    private int Award(string userId, int points, bool vote, bool proposal)
    {
        if (string.IsNullOrWhiteSpace(userId) || points <= 0)
            return 0;

        int total;
        lock (_gate)
        {
            if (!_accounts.TryGetValue(userId, out Account? account))
            {
                account = new Account();
                _accounts[userId] = account;
            }

            account.Points += points;
            if (vote) account.Votes++;
            if (proposal) account.ApprovedProposals++;
            total = account.Points;
            Save();
        }

        return total;
    }

    private void Load(string path)
    {
        if (!File.Exists(path))
            return;

        try
        {
            List<PointsEntry>? entries = JsonSerializer.Deserialize<List<PointsEntry>>(File.ReadAllText(path));
            if (entries is null)
                return;

            lock (_gate)
            {
                foreach (PointsEntry e in entries.Where(e => !string.IsNullOrWhiteSpace(e.UserId)))
                {
                    _accounts[e.UserId] = new Account
                    {
                        Points = e.Points,
                        Votes = e.Votes,
                        ApprovedProposals = e.ApprovedProposals,
                    };
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Пошкоджений файл не має валити старт бота: починаємо з порожнього журналу.
            Console.Error.WriteLine($"[points] не вдалося прочитати {path}: {ex.Message}");
        }
    }

    // Викликати під _gate.
    private void Save()
    {
        if (_filePath is null)
            return;

        try
        {
            string? directory = Path.GetDirectoryName(Path.GetFullPath(_filePath));
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            PointsEntry[] entries = _accounts
                .Select(p => new PointsEntry(p.Key, p.Value.Points, p.Value.Votes, p.Value.ApprovedProposals))
                .OrderByDescending(e => e.Points)
                .ThenBy(e => e.UserId, StringComparer.Ordinal)
                .ToArray();

            string temp = _filePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(entries, Json));
            File.Move(temp, _filePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[points] не вдалося зберегти {_filePath}: {ex.Message}");
        }
    }

    private sealed class Account
    {
        public int Points { get; set; }
        public int Votes { get; set; }
        public int ApprovedProposals { get; set; }
    }
}
