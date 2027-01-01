using System.Collections.Concurrent;
using System.Threading.Channels;
using TimStreamTools.Models;

namespace TimStreamTools.Services;

public static class RouletteKinds
{
    public const string Killer = "Рулетка DBD — убийца";
    public const string Survivor = "Рулетка DBD — выживший";
    public const string Viewer = "Рулетка зрителей";
    public const string Games = "Рулетка игр";
    public const string Fortune = "Колесо фортуны";
    public static bool IsRoulette(string? kind) => kind is Killer or Survivor or Viewer or Games or Fortune;
    public static bool IsGroupedRoulette(string? kind) => kind is Killer or Survivor or Viewer or Games;
}

public sealed record RouletteOption(string Name, string IconFile = "");
public sealed record RouletteCard(string Category, RouletteOption Winner, string Symbol, RouletteOption[] Options);
public sealed record RouletteSpin(
    string Id, string ProfileId, string Kind, string Title, string Viewer,
    string Trigger, string Accent, int ShowSeconds, RouletteCard[] Cards, long CreatedAt);

public sealed class RouletteService
{
    private readonly WidgetStore _store;
    private readonly DbdCatalogService _dbd;
    private readonly ConcurrentDictionary<Guid, Channel<RouletteSpin>> _clients = new();
    private readonly ConcurrentDictionary<string, FortuneEliminationState> _fortuneStates = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, FortuneEliminationState> _fortunePreviewStates = new(StringComparer.OrdinalIgnoreCase);
    public RouletteSpin? LastSpin { get; private set; }
    public event EventHandler<RouletteSpin>? Spun;

    public RouletteService(WidgetStore store, DbdCatalogService dbd) { _store = store; _dbd = dbd; }

    private sealed class FortuneEliminationState(string signature, IEnumerable<string> items)
    {
        public string Signature { get; set; } = signature;
        public List<string> Remaining { get; } = items.ToList();
    }

    public void ResetFortune(string profileId)
    {
        _fortuneStates.TryRemove(profileId, out _);
        _fortunePreviewStates.TryRemove(profileId, out _);
    }

    public (int Remaining, int Total) GetFortuneProgress(string profileId)
    {
        var profile = _store.Find(profileId);
        var total = profile is null ? 0 : Lines(profile.RouletteItems).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        if (total == 0) return (0, 0);
        if (!_fortuneStates.TryGetValue(profileId, out var state)) return (total, total);
        lock (state) return (state.Remaining.Count, total);
    }

    public (Guid Id, ChannelReader<RouletteSpin> Reader) Subscribe()
    {
        var id = Guid.NewGuid();
        var channel = Channel.CreateBounded<RouletteSpin>(new BoundedChannelOptions(24)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });
        _clients[id] = channel;
        var recent = LastSpin;
        if (recent is not null && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - recent.CreatedAt <= Math.Max(5000, (recent.ShowSeconds + 3) * 1000L))
            channel.Writer.TryWrite(recent);
        return (id, channel.Reader);
    }

    public void Unsubscribe(Guid id)
    {
        if (_clients.TryRemove(id, out var channel)) channel.Writer.TryComplete();
    }

    public RouletteSpin? Spin(string profileId, string? viewer = null, string? trigger = null)
    {
        var profile = _store.Find(profileId);
        if (profile is null || !RouletteKinds.IsRoulette(profile.Kind)) return null;
        return Spin(profile, viewer, trigger);
    }

    public RouletteSpin Spin(WidgetDefinition profile, string? viewer = null, string? trigger = null)
    {
        var spin = CreateSpin(profile, viewer, trigger);
        LastSpin = spin;
        foreach (var channel in _clients.Values) channel.Writer.TryWrite(spin);
        Spun?.Invoke(this, spin);
        return spin;
    }

    public async Task PrepareIconsAsync(RouletteSpin spin)
    {
        var files = spin.Cards.SelectMany(x => x.Options.Append(x.Winner)).Select(x => x.IconFile)
            .Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase);
        await Task.WhenAll(files.Select(_dbd.GetIconAsync));
    }

    public async Task<RouletteSpin?> SpinAsync(string profileId, string? viewer = null, string? trigger = null)
    {
        var profile = _store.Find(profileId);
        if (profile is null || !RouletteKinds.IsRoulette(profile.Kind)) return null;
        return await SpinAsync(profile, viewer, trigger);
    }

    public async Task<RouletteSpin> SpinAsync(WidgetDefinition profile, string? viewer = null, string? trigger = null)
    {
        var spin = CreateSpin(profile, viewer, trigger);
        await PrepareIconsAsync(spin);
        LastSpin = spin;
        foreach (var channel in _clients.Values) channel.Writer.TryWrite(spin);
        Spun?.Invoke(this, spin);
        return spin;
    }

    public RouletteSpin CreateSpin(WidgetDefinition profile, string? viewer = null, string? trigger = null)
        => CreateSpinCore(profile, viewer, trigger, false);

    public RouletteSpin CreatePreviewSpin(WidgetDefinition profile, string? viewer = null, string? trigger = null, bool advanceFortune = false)
        => CreateSpinCore(profile, viewer, trigger, true, advanceFortune);

    private RouletteSpin CreateSpinCore(WidgetDefinition profile, string? viewer, string? trigger, bool preview, bool advanceFortune = false)
    {
        return new RouletteSpin(
            Guid.NewGuid().ToString("N"), profile.Id, profile.Kind,
            string.IsNullOrWhiteSpace(profile.Header) ? profile.Name : profile.Header,
            string.IsNullOrWhiteSpace(viewer) ? "Тестовый зритель" : viewer.Trim(),
            string.IsNullOrWhiteSpace(trigger) ? "Тест из Tim Stream Tools" : trigger.Trim(),
            profile.AccentColor, Math.Clamp(profile.RouletteShowSeconds, 7, 30),
            BuildCards(profile, preview, advanceFortune), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    private RouletteCard[] BuildCards(WidgetDefinition profile, bool preview, bool advanceFortune)
    {
        var catalog = _dbd.Current;
        if (profile.Kind == RouletteKinds.Killer)
        {
            var perkWinners = PickDistinct(catalog.KillerPerks, KillerPerks, 4);
            return
            [
                Card("МАНЬЯК", "☠", catalog.Killers, Killers),
                Card("ПЕРК I", "Ⅰ", catalog.KillerPerks, KillerPerks, perkWinners[0]), Card("ПЕРК II", "Ⅱ", catalog.KillerPerks, KillerPerks, perkWinners[1]),
                Card("ПЕРК III", "Ⅲ", catalog.KillerPerks, KillerPerks, perkWinners[2]), Card("ПЕРК IV", "Ⅳ", catalog.KillerPerks, KillerPerks, perkWinners[3])
            ];
        }
        if (profile.Kind == RouletteKinds.Survivor)
        {
            var perkWinners = PickDistinct(catalog.SurvivorPerks, SurvivorPerks, 4);
            return
            [
                Card("ВЫЖИВШИЙ", "♟", catalog.Survivors, Survivors),
                Card("ПЕРК I", "Ⅰ", catalog.SurvivorPerks, SurvivorPerks, perkWinners[0]), Card("ПЕРК II", "Ⅱ", catalog.SurvivorPerks, SurvivorPerks, perkWinners[1]),
                Card("ПЕРК III", "Ⅲ", catalog.SurvivorPerks, SurvivorPerks, perkWinners[2]), Card("ПЕРК IV", "Ⅳ", catalog.SurvivorPerks, SurvivorPerks, perkWinners[3])
            ];
        }

        var options = Lines(profile.RouletteItems);
        if (profile.Kind == RouletteKinds.Games)
        {
            if (options.Length < 2) options = ["Любая игра до 1 000 ₽", "Любая игра до 3 000 ₽", "Любая игра до 5 000 ₽"];
            var entries = options.Select(x => new DbdCatalogEntry(x, "")).ToList();
            var sixThousand = entries.Where(x => IsPrizeAmount(x.Name, 6000)).ToArray();
            var threeThousand = entries.Where(x => IsPrizeAmount(x.Name, 3000)).ToArray();
            var regular = entries.Where(x => !IsPrizeAmount(x.Name, 6000) && !IsPrizeAmount(x.Name, 3000)).ToArray();
            var buckets = new List<(DbdCatalogEntry[] Items, double Weight)>();
            if (sixThousand.Length > 0) buckets.Add((sixThousand, .05));
            if (threeThousand.Length > 0) buckets.Add((threeThousand, .10));
            if (regular.Length > 0) buckets.Add((regular, .85));
            var roll = Random.Shared.NextDouble() * buckets.Sum(x => x.Weight);
            var pool = buckets[^1].Items;
            foreach (var bucket in buckets)
            {
                roll -= bucket.Weight;
                if (roll <= 0) { pool = bucket.Items; break; }
            }
            var winner = pool[Random.Shared.Next(pool.Length)];
            return [Card("ПРИЗ ЗРИТЕЛЯ", "🎮", entries, options, winner)];
        }
        if (profile.Kind == RouletteKinds.Fortune)
        {
            if (options.Length < 2) options = ["Игра до 500 ₽", "Игра до 1 000 ₽", "Бонус", "Повторная прокрутка"];
            var signature = string.Join('\n', options.Order(StringComparer.OrdinalIgnoreCase));
            var states = preview ? _fortunePreviewStates : _fortuneStates;
            if (preview && !advanceFortune)
            {
                var current = states.TryGetValue(profile.Id, out var previewState) && previewState.Signature == signature
                    ? previewState.Remaining.ToArray()
                    : options;
                var previewWinner = current[Random.Shared.Next(current.Length)];
                var previewSectors = current.OrderBy(_ => Random.Shared.Next()).Select(x => new RouletteOption(x)).ToArray();
                return [new RouletteCard("ТЕСТ ВЫБЫВАНИЯ", new RouletteOption(previewWinner), "🔥", previewSectors)];
            }
            var state = states.GetOrAdd(profile.Id, _ => new FortuneEliminationState(signature, options));
            lock (state)
            {
                if (state.Signature != signature || state.Remaining.Count < 2)
                {
                    state.Signature = signature;
                    state.Remaining.Clear();
                    state.Remaining.AddRange(options);
                }
                var visible = state.Remaining.OrderBy(_ => Random.Shared.Next()).ToArray();
                if (state.Remaining.Count == 2)
                {
                    var champion = state.Remaining[Random.Shared.Next(state.Remaining.Count)];
                    states.TryRemove(profile.Id, out _);
                    return [new RouletteCard("ПОБЕДИТЕЛЬ", new RouletteOption(champion), "🏆", visible.Select(x => new RouletteOption(x)).ToArray())];
                }
                var eliminated = state.Remaining[Random.Shared.Next(state.Remaining.Count)];
                state.Remaining.Remove(eliminated);
                return [new RouletteCard("ВЫБЫВАЕТ", new RouletteOption(eliminated), "🔥", visible.Select(x => new RouletteOption(x)).ToArray())];
            }
        }
        if (options.Length < 2) options = ["Случайное испытание", "Выбор зрителя", "Повторить матч"];
        return [Card("РЕЗУЛЬТАТ", "★", options.Select(x => new DbdCatalogEntry(x, "")).ToList(), options)];
    }

    private static RouletteCard Card(string category, string symbol, IReadOnlyList<DbdCatalogEntry> source, string[] fallback, DbdCatalogEntry? forcedWinner = null)
    {
        var available = source.Count > 0 ? source : fallback.Select(x => new DbdCatalogEntry(x, "")).ToList();
        var selectedWinner = forcedWinner ?? available[Random.Shared.Next(available.Count)];
        var winner = new RouletteOption(selectedWinner.Name, selectedWinner.IconFile);
        var shuffled = available.Where(x => !x.Name.Equals(selectedWinner.Name, StringComparison.OrdinalIgnoreCase))
            .OrderBy(_ => Random.Shared.Next()).Take(Math.Min(Math.Max(0, available.Count - 1), 6))
            .Select(x => new RouletteOption(x.Name, x.IconFile)).ToList();
        while (shuffled.Count < 6)
        {
            var item = available[Random.Shared.Next(available.Count)];
            if (available.Count > 1 && item.Name.Equals(selectedWinner.Name, StringComparison.OrdinalIgnoreCase)) continue;
            shuffled.Add(new RouletteOption(item.Name, item.IconFile));
        }
        return new RouletteCard(category, winner, symbol, shuffled.ToArray());
    }

    private static DbdCatalogEntry[] PickDistinct(IReadOnlyList<DbdCatalogEntry> source, string[] fallback, int count)
    {
        var available = source.Count > 0 ? source : fallback.Select(x => new DbdCatalogEntry(x, "")).ToList();
        return available.OrderBy(_ => Random.Shared.Next()).Take(count).ToArray();
    }

    private static string[] Lines(string? text) => (text ?? "").Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private static bool IsPrizeAmount(string text, int amount)
    {
        var thousands = amount / 1000;
        return System.Text.RegularExpressions.Regex.IsMatch(text, $@"{thousands}\s*000", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    }

    private static readonly string[] Killers = ["Охотник", "Медсестра", "Дух", "Чума", "Легион", "Они", "Немезис", "Артистка", "Рыцарь", "Сингулярность", "Ксеноморф", "Неизвестный", "Лич", "Тёмный Лорд"];
    private static readonly string[] KillerPerks = ["Барбекю и чили", "Порча: погибель", "Выхода нет", "Нокаут", "Зов моря", "Танатофобия", "Небрежный мясник", "Безжалостный шторм", "Ищейка", "Чуткий слух", "Пугающее присутствие", "Тлетворное касание", "Помни меня", "Ярость духа"];
    private static readonly string[] KillerAddons = ["Редкое дополнение", "Необычное дополнение", "Случайное дополнение", "Без дополнения", "Дополнение на силу", "Дополнение на скорость", "Дополнение на ауру"];
    private static readonly string[] Survivors = ["Дуайт", "Мэг", "Клодетт", "Джейк", "Нея", "Дэвид", "Кейт", "Адам", "Юи", "Зарина", "Феликс", "Микаэла", "Витторио", "Сейбл"];
    private static readonly string[] SurvivorPerks = ["Одолженное время", "Крепкий орешек", "Спринтер", "Сам себе доктор", "Железная воля", "Окна возможностей", "Решающий удар", "Адреналин", "Мурашки по спине", "Лёгкий вес", "Устойчивость", "Связь", "Дежавю", "Проверка на прочность"];
    private static readonly string[] Items = ["Аптечка", "Фонарик", "Ящик с инструментами", "Карта", "Ключ", "Без предмета"];
    private static readonly string[] Offerings = ["Случайная карта", "Бонус крови", "Удача", "Туман", "Без подношения"];
}
