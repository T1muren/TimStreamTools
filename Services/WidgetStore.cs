using System.IO;
using System.Text.Json;
using TimStreamTools.Models;

namespace TimStreamTools.Services;

public sealed class WidgetStore
{
    // Temporarily unavailable. Saved definitions remain in widgets.json so
    // restoring the feature does not discard a user's goal settings.
    public static bool IsKindAvailable(string kind) => kind != "Полоса цели"
        && kind != "Субтитры микрофона"
        ;
    private readonly string _folder;
    private readonly string _file;
    private readonly string _customFolder;
    private readonly JsonSerializerOptions _json = new() { WriteIndented = true };
    private readonly object _gate = new();
    private readonly InstallOptions _installOptions = InstallOptions.Load();
    private List<WidgetDefinition> _widgets = [];

    public WidgetStore()
    {
        _folder = AppDataPaths.DataDirectory;
        _file = Path.Combine(_folder, "widgets.json");
        _customFolder = Path.Combine(_folder, "custom-widgets");
        Directory.CreateDirectory(_folder);
        Directory.CreateDirectory(_customFolder);
        Load();
        var musicImport = Path.Combine(_folder, "music-imported.v1");
        var musicWidgets = _widgets.Where(w => MusicRenderer.IsMusicKind(w.Kind)).ToList();
        if (_installOptions.MusicWidget && musicWidgets.Count == 0)
        {
            Save(new WidgetDefinition { Id = "yandex-music", Name = "Музыка", Kind = MusicRenderer.Kind, MainText = "♫  СЕЙЧАС ИГРАЕТ", Header = "Сейчас играет", SubText = "Автоматически из приложения", Width = 1400, Height = 360, Animation = "Въезд" });
            musicWidgets = _widgets.Where(w => MusicRenderer.IsMusicKind(w.Kind)).ToList();
        }
        var musicMerge = Path.Combine(_folder, "music-combined.v1");
        if (!File.Exists(musicMerge) && musicWidgets.Count > 0)
        {
            var stable = musicWidgets.FirstOrDefault(w => w.Kind == MusicRenderer.Kind) ?? musicWidgets[0];
            var preferred = musicWidgets.FirstOrDefault(w => w.Kind == MusicRenderer.SpotifyKind) ?? stable;
            if (musicWidgets.Count > 1)
                File.WriteAllText(Path.Combine(_folder, "music-widgets-before-combine.json"), JsonSerializer.Serialize(musicWidgets, _json));
            var primary = CloneForRead(preferred);
            primary.Id = stable.Id;
            primary.Name = "Музыка";
            var insertAt = _widgets.FindIndex(w => w.Id == stable.Id);
            _widgets.RemoveAll(w => MusicRenderer.IsMusicKind(w.Kind));
            _widgets.Insert(Math.Max(0, insertAt), primary);
            Persist();
            File.WriteAllText(musicMerge, "Music widgets combined. Previous definitions were backed up before merging.");
        }
        if (!File.Exists(musicImport))
        {
            File.WriteAllText(musicImport, "Imported music overlay, original files unchanged.");
        }
        var gamepadImport = Path.Combine(_folder, "gamepad-imported.v1");
        if (!File.Exists(gamepadImport))
        {
            if (_installOptions.InputWidgets && !_widgets.Any(w => w.Kind == GamepadRenderer.Kind))
                Save(new WidgetDefinition { Id = "gamepad", Name = "Геймпад", Kind = GamepadRenderer.Kind, MainText = "ОГНЕННЫЙ ГЕЙМПАД", Width = 800, Height = 520 });
            File.WriteAllText(gamepadImport, "Local Xbox overlay added. OBS unchanged.");
        }
        var pedalImport = Path.Combine(_folder, "pedals-imported.v1");
        var precisionMigration = Path.Combine(_folder, "gamepad-precision.v1");
        if (!File.Exists(precisionMigration))
        {
            var gamepad = _widgets.FirstOrDefault(w => w.Id == "gamepad" && w.Kind == GamepadRenderer.Kind);
            if (gamepad?.GamepadDeadzone == 12) { gamepad.GamepadDeadzone = 3; Persist(); }
            File.WriteAllText(precisionMigration, "Gamepad deadzone reduced; custom values preserved.");
        }
        if (!File.Exists(pedalImport))
        {
            if (_installOptions.InputWidgets && !_widgets.Any(w => w.Kind == PedalRenderer.Kind))
                Save(new WidgetDefinition { Id = "pedals", Name = "Педали", Kind = PedalRenderer.Kind, MainText = "ЛЕВАЯ", SubText = "ПРАВАЯ", Width = 600, Height = 440, GamepadDeadzone = 5 });
            File.WriteAllText(pedalImport, "Read-only pedal overlay added.");
        }
        var keyboardImport = Path.Combine(_folder, "keyboard-imported.v1");
        if (!File.Exists(keyboardImport))
        {
            if (_installOptions.InputWidgets && !_widgets.Any(w => w.Kind == KeyboardRenderer.Kind))
                Save(new WidgetDefinition
                {
                    Id = "keyboard", Name = "Клавиатура", Kind = KeyboardRenderer.Kind,
                    MainText = "⌨  КЛАВИАТУРА", SubText = "Настраиваемые клавиши",
                    Width = 1000, Height = 420, KeyboardLayout = KeyboardLayout.Serialize(KeyboardLayout.Defaults())
                });
            File.WriteAllText(keyboardImport, "Editable keyboard overlay added.");
        }
        var keyboard = _widgets.FirstOrDefault(w => w.Kind == KeyboardRenderer.Kind);
        if (keyboard is not null && string.IsNullOrWhiteSpace(keyboard.KeyboardLayout))
        {
            keyboard.KeyboardLayout = KeyboardLayout.Serialize(KeyboardLayout.Defaults());
            Persist();
        }
        var clockImport = Path.Combine(_folder, "clock-imported.v1");
        if (!File.Exists(clockImport))
        {
            if (_installOptions.ClockWidget && !_widgets.Any(w => w.Kind == ClockRenderer.Kind))
                Save(new WidgetDefinition { Id = "clock", Name = "Время", Kind = ClockRenderer.Kind, Header = "МЕСТНОЕ ВРЕМЯ", MainText = "◷  ЖИВОЕ ВРЕМЯ", SubText = "Часы и дата", Width = 700, Height = 260, Animation = "Плавно" });
            File.WriteAllText(clockImport, "Local live clock widget added.");
        }
        var rouletteImport = Path.Combine(_folder, "roulettes-imported.v1");
        if (!File.Exists(rouletteImport))
        {
            if (_installOptions.DbdRoulettes && !_widgets.Any(w => w.Kind == RouletteKinds.Killer))
                Save(new WidgetDefinition { Id = "dbd-killer-roulette", Name = "DBD — рулетка убийцы", Kind = RouletteKinds.Killer, Header = "РУЛЕТКА УБИЙЦЫ", MainText = "Убийца + навыки + дополнения", SubText = "Нижний оверлей", Width = 1920, Height = 390, RouletteRewardTitle = "Рулетка убийцы", RoulettePointCost = 2500, RouletteDonationMinimum = 200 });
            if (_installOptions.DbdRoulettes && !_widgets.Any(w => w.Kind == RouletteKinds.Survivor))
                Save(new WidgetDefinition { Id = "dbd-survivor-roulette", Name = "DBD — рулетка выжившего", Kind = RouletteKinds.Survivor, Header = "РУЛЕТКА ВЫЖИВШЕГО", MainText = "Выживший + навыки + предмет", SubText = "Нижний оверлей", Width = 1920, Height = 390, RouletteRewardTitle = "Рулетка выжившего", RoulettePointCost = 2000, RouletteDonationMinimum = 150 });
            if (_installOptions.AudienceRoulettes && !_widgets.Any(w => w.Kind == RouletteKinds.Viewer))
                Save(new WidgetDefinition { Id = "viewer-roulette", Name = "Рулетка заданий", Kind = RouletteKinds.Viewer, Header = "РУЛЕТКА ЗАДАНИЙ", MainText = "Случайное задание", SubText = "Редактируемый список", Width = 1920, Height = 390, RouletteRewardTitle = "Получить задание", RoulettePointCost = 1000, RouletteDonationMinimum = 100 });
            File.WriteAllText(rouletteImport, "Three roulette profiles added; one shared transparent OBS overlay.");
        }
        var viewerTasksMigration = Path.Combine(_folder, "viewer-roulette-tasks-name.v1");
        if (!File.Exists(viewerTasksMigration))
        {
            var viewer = _widgets.FirstOrDefault(w => w.Kind == RouletteKinds.Viewer);
            if (viewer is not null)
            {
                var changed = false;
                if (viewer.Name == "Рулетка зрителей") { viewer.Name = "Рулетка заданий"; changed = true; }
                if (viewer.Header == "РУЛЕТКА ЗРИТЕЛЕЙ") { viewer.Header = "РУЛЕТКА ЗАДАНИЙ"; changed = true; }
                if (viewer.MainText == "Баллы канала или донат") { viewer.MainText = "Случайное задание"; changed = true; }
                if (viewer.SubText == "Настраиваемые результаты") { viewer.SubText = "Редактируемый список"; changed = true; }
                if (viewer.RouletteRewardTitle == "Крутить рулетку") { viewer.RouletteRewardTitle = "Получить задание"; changed = true; }
                if (changed) Persist();
            }
            File.WriteAllText(viewerTasksMigration, "Viewer roulette renamed to task roulette; custom names preserved.");
        }
        var gameRouletteImport = Path.Combine(_folder, "game-roulette-imported.v1");
        if (!File.Exists(gameRouletteImport))
        {
            if (_installOptions.AudienceRoulettes && !_widgets.Any(w => w.Kind == RouletteKinds.Games))
                Save(new WidgetDefinition
                {
                    Id = "game-roulette", Name = "Рулетка игр для зрителей", Kind = RouletteKinds.Games,
                    Header = "ИГРОВАЯ РУЛЕТКА", MainText = "Приз — игра на выбранную сумму", SubText = "Редактируемые лимиты подарка",
                    Width = 1920, Height = 390, RouletteTriggerMode = "Только вручную",
                    RouletteRewardTitle = "Рулетка игр", RoulettePointCost = 1500, RouletteDonationMinimum = 150,
                    RouletteItems = "Любая игра до 500 ₽\nЛюбая игра до 1 000 ₽\nЛюбая игра до 1 500 ₽\nЛюбая игра до 3 000 ₽\nЛюбая игра до 5 000 ₽"
                });
            File.WriteAllText(gameRouletteImport, "Editable game roulette added to the shared transparent OBS overlay.");
        }
        var gameRouletteSixThousand = Path.Combine(_folder, "game-roulette-6000-prize.v1");
        if (!File.Exists(gameRouletteSixThousand))
        {
            var games = _widgets.FirstOrDefault(w => w.Kind == RouletteKinds.Games);
            if (games is not null)
            {
                var items = games.RouletteItems.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
                if (!items.Any(x => System.Text.RegularExpressions.Regex.IsMatch(x, @"6\s*000")))
                {
                    items.Add("Любая игра до 6 000 ₽");
                    games.RouletteItems = string.Join(Environment.NewLine, items);
                    Persist();
                }
            }
            File.WriteAllText(gameRouletteSixThousand, "Added a 6000 RUB game prize with a reduced five percent draw chance.");
        }
        var fortuneWheelImport = Path.Combine(_folder, "fortune-wheel-imported.v1");
        if (!File.Exists(fortuneWheelImport))
        {
            if (_installOptions.AudienceRoulettes && !_widgets.Any(w => w.Kind == RouletteKinds.Fortune))
                Save(new WidgetDefinition
                {
                    Id = "fortune-wheel", Name = "Колесо участников", Kind = RouletteKinds.Fortune,
                    Header = "КОЛЕСО УЧАСТНИКОВ", MainText = "Колесо на выбывание", SubText = "Отдельный большой источник OBS",
                    Width = 900, Height = 900, RouletteTriggerMode = "Только вручную",
                    RouletteRewardTitle = "Колесо участников", RoulettePointCost = 1000, RouletteDonationMinimum = 100,
                    RouletteItems = "Участник 1\nУчастник 2\nУчастник 3\nУчастник 4\nУчастник 5\nУчастник 6"
                });
            File.WriteAllText(fortuneWheelImport, "Editable animated fortune wheel added to the shared OBS overlay.");
        }
        var fortuneWheelLarge = Path.Combine(_folder, "fortune-wheel-large-standalone.v1");
        if (!File.Exists(fortuneWheelLarge))
        {
            var wheel = _widgets.FirstOrDefault(w => w.Kind == RouletteKinds.Fortune);
            if (wheel is not null && wheel.Width == 1920 && wheel.Height == 390)
            {
                wheel.Width = 900;
                wheel.Height = 900;
                wheel.SubText = "Отдельный большой источник OBS";
                Persist();
            }
            File.WriteAllText(fortuneWheelLarge, "Fortune wheel moved to its own 900x900 OBS source.");
        }
        var fortuneWheelParticipants = Path.Combine(_folder, "fortune-wheel-participants.v1");
        if (!File.Exists(fortuneWheelParticipants))
        {
            var wheel = _widgets.FirstOrDefault(w => w.Kind == RouletteKinds.Fortune);
            if (wheel is not null)
            {
                var oldDefaults = wheel.RouletteItems.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (oldDefaults.Length > 0 && oldDefaults.All(x => x.StartsWith("Игра до ", StringComparison.OrdinalIgnoreCase) || x == "Повторная прокрутка"))
                    wheel.RouletteItems = "Участник 1\nУчастник 2\nУчастник 3\nУчастник 4\nУчастник 5\nУчастник 6";
                if (wheel.Name == "Колесо фортуны") wheel.Name = "Колесо участников";
                if (wheel.Header == "КОЛЕСО ФОРТУНЫ") wheel.Header = "КОЛЕСО УЧАСТНИКОВ";
                wheel.MainText = "Колесо на выбывание";
                wheel.SubText = "Отдельный большой источник OBS";
                wheel.RouletteRewardTitle = "Колесо участников";
                Persist();
            }
            File.WriteAllText(fortuneWheelParticipants, "Fortune wheel converted to a PointAuc-style participant elimination wheel.");
        }
        var creditsLinkMigration = Path.Combine(_folder, "credits-html-linked.v1");
        if (!File.Exists(creditsLinkMigration))
            File.WriteAllText(creditsLinkMigration, "Machine-specific credits links are not created on clean installations.");
    }

    public IReadOnlyList<WidgetDefinition> All
    {
        get { lock (_gate) return _widgets.Where(x => IsKindAvailable(x.Kind)).Select(CloneForRead).ToList(); }
    }

    public WidgetDefinition? Find(string id)
    {
        lock (_gate)
        {
            var item = _widgets.FirstOrDefault(x => x.Id == id);
            return item is null || !IsKindAvailable(item.Kind) ? null : CloneForRead(item);
        }
    }

    public void Save(WidgetDefinition widget)
    {
        lock (_gate)
        {
            var index = _widgets.FindIndex(x => x.Id == widget.Id);
            if (index >= 0) _widgets[index] = CloneForRead(widget);
            else _widgets.Add(CloneForRead(widget));
            Persist();
        }
    }

    public void RestoreDefinitions(List<WidgetDefinition> widgets)
    {
        lock (_gate)
        {
            var previous = _widgets;
            _widgets = widgets.Select(CloneForRead).ToList();
            try { Persist(); }
            catch { _widgets = previous; throw; }
        }
    }

    public void Delete(string id)
    {
        lock (_gate)
        {
            var existing = _widgets.FirstOrDefault(x => x.Id == id);
            var custom = existing?.Kind == CustomHtmlRenderer.Kind && string.IsNullOrWhiteSpace(existing.CustomHtmlSourcePath);
            _widgets.RemoveAll(x => x.Id == id);
            Persist();
            if (custom)
            {
                var folder = CustomWidgetFolder(id);
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }
    }

    public WidgetDefinition ImportCustomHtml(string htmlPath)
    {
        var sourceFile = Path.GetFullPath(htmlPath);
        if (!File.Exists(sourceFile) || !new[] { ".html", ".htm" }.Contains(Path.GetExtension(sourceFile), StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException("Выберите главный файл .html или .htm.");

        var sourceFolder = Path.GetDirectoryName(sourceFile)!;
        var widget = new WidgetDefinition
        {
            Name = Path.GetFileNameWithoutExtension(sourceFile), Kind = CustomHtmlRenderer.Kind,
            Header = "СВОЙ HTML", MainText = "СВОЙ HTML", SubText = Path.GetFileName(sourceFolder),
            Width = 1920, Height = 1080, Animation = "Без анимации",
            CustomHtmlEntry = Path.GetFileName(sourceFile)
        };
        CopyCustomFolder(sourceFolder, widget.Id);
        try { Save(widget); }
        catch
        {
            var target = CustomWidgetFolder(widget.Id);
            if (Directory.Exists(target)) Directory.Delete(target, true);
            throw;
        }
        return widget;
    }

    public void DuplicateCustomFiles(string sourceId, string targetId)
    {
        var linked = Find(sourceId);
        if (!string.IsNullOrWhiteSpace(linked?.CustomHtmlSourcePath)) return;
        var source = CustomWidgetFolder(sourceId);
        if (!Directory.Exists(source)) throw new DirectoryNotFoundException("Файлы HTML-виджета не найдены.");
        CopyCustomFolder(source, targetId);
    }

    public string? ResolveCustomFile(string id, string relativePath)
    {
        var widget = Find(id);
        if (widget is null) return null;
        var rootFolder = string.IsNullOrWhiteSpace(widget.CustomHtmlSourcePath)
            ? CustomWidgetFolder(id)
            : Path.GetDirectoryName(Path.GetFullPath(widget.CustomHtmlSourcePath))!;
        var root = Path.GetFullPath(rootFolder) + Path.DirectorySeparatorChar;
        var candidate = Path.GetFullPath(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        return candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(candidate) ? candidate : null;
    }

    private string CustomWidgetFolder(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || Path.GetFileName(id) != id)
            throw new InvalidDataException("Некорректный ID HTML-виджета.");
        return Path.Combine(_customFolder, id);
    }

    private void CopyCustomFolder(string sourceFolder, string targetId)
    {
        var source = Path.GetFullPath(sourceFolder);
        var target = CustomWidgetFolder(targetId);
        if (Directory.Exists(target)) throw new IOException("Папка HTML-виджета уже существует.");

        var files = new List<(string Source, string Relative)>();
        var pending = new Stack<string>();
        pending.Push(source);
        long total = 0;
        while (pending.Count > 0)
        {
            var folder = pending.Pop();
            foreach (var directory in Directory.EnumerateDirectories(folder))
            {
                var info = new DirectoryInfo(directory);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0 || new[] { ".git", "bin", "obj" }.Contains(info.Name, StringComparer.OrdinalIgnoreCase)) continue;
                pending.Push(directory);
            }
            foreach (var file in Directory.EnumerateFiles(folder))
            {
                var info = new FileInfo(file);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                total += info.Length;
                if (files.Count >= 10000 || total > 300L * 1024 * 1024)
                    throw new InvalidDataException("Папка слишком большая. Оставьте в ней только готовый HTML-виджет и его ресурсы (до 300 МБ).");
                files.Add((file, Path.GetRelativePath(source, file)));
            }
        }

        Directory.CreateDirectory(target);
        try
        {
            foreach (var file in files)
            {
                var destination = Path.Combine(target, file.Relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(file.Source, destination, true);
            }
        }
        catch
        {
            if (Directory.Exists(target)) Directory.Delete(target, true);
            throw;
        }
    }

    private void Load()
    {
        if (File.Exists(_file))
        {
            _widgets = JsonSerializer.Deserialize<List<WidgetDefinition>>(File.ReadAllText(_file), _json)
                ?? throw new InvalidDataException("Не удалось прочитать библиотеку виджетов. Файл сохранён без изменений.");
            if (MigrateStandaloneGoals()) Persist();
            return;
        }

        if (_widgets.Count == 0)
        {
            _widgets = _installOptions.BasicWidgets
                ?
            [
                new WidgetDefinition
                {
                    Name = "Огненная табличка",
                    Header = "НОВОЕ СОБЫТИЕ",
                    MainText = "TIMUREN",
                    SubText = "Добро пожаловать в кузницу",
                    Kind = "Огненная табличка",
                    Animation = "Взрыв"
                },
                new WidgetDefinition
                {
                    Name = "Цель по фолловерам",
                    Header = "ТЕКУЩАЯ ЦЕЛЬ",
                    MainText = "ЦЕЛЬ ПО ФОЛЛОВЕРАМ",
                    SubText = "777 / 800",
                    Kind = "Полоса цели",
                    Animation = "Въезд",
                    Progress = 97,
                    GoalCurrent = 777,
                    GoalTarget = 800,
                    Height = 210
                }
            ]
                : [];
            Persist();
        }
    }

    private bool MigrateStandaloneGoals()
    {
        var changed = false;
        foreach (var widget in _widgets.Where(x => x.Kind == "Полоса цели" && x.GoalTarget <= 0))
        {
            var parts = (widget.SubText ?? "").Split('/', StringSplitOptions.TrimEntries);
            if (parts.Length == 2 && int.TryParse(parts[0], out var current) && current >= 0 &&
                int.TryParse(parts[1], out var target) && target > 0)
            {
                widget.GoalCurrent = current;
                widget.GoalTarget = target;
            }
            else
            {
                widget.GoalCurrent = Math.Clamp(widget.Progress, 0, 100);
                widget.GoalTarget = 100;
                widget.SubText = $"{widget.GoalCurrent} / {widget.GoalTarget}";
            }
            changed = true;
        }
        return changed;
    }

    private void Persist()
    {
        var temporary = _file + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(_widgets, _json));
        File.Move(temporary, _file, true);
    }

    private static WidgetDefinition CloneForRead(WidgetDefinition source) => new()
    {
        Id = source.Id,
        Name = source.Name,
        Kind = source.Kind,
        Header = source.Header,
        MainText = source.MainText,
        SubText = source.SubText,
        AccentColor = source.AccentColor,
        MusicBarStart = source.MusicBarStart, MusicBarEnd = source.MusicBarEnd,
        MusicBarBackground = source.MusicBarBackground, MusicTimeColor = source.MusicTimeColor,
        MusicGlowColor = source.MusicGlowColor, MusicGlowFromCover = source.MusicGlowFromCover,
        MusicLayout = source.MusicLayout,
        Animation = source.Animation,
        Width = source.Width,
        Height = source.Height,
        Progress = source.Progress,
        GoalCurrent = source.GoalCurrent,
        GoalTarget = source.GoalTarget,
        GamepadPlayer = source.GamepadPlayer,
        GamepadDeadzone = source.GamepadDeadzone,
        GamepadHideDisconnected = source.GamepadHideDisconnected,
        PedalDevice = source.PedalDevice, PedalAxis = source.PedalAxis, PedalSwap = source.PedalSwap,
        KeyboardLayout = source.KeyboardLayout,
        ClockShowSeconds = source.ClockShowSeconds, ClockShowDate = source.ClockShowDate, Clock24Hour = source.Clock24Hour,
        ClockMode = source.ClockMode, ClockTimerSeconds = source.ClockTimerSeconds, ClockBackgroundTransparency = source.ClockBackgroundTransparency,
        CounterWins = source.CounterWins, CounterLosses = source.CounterLosses, CounterHistory = source.CounterHistory,
        CounterWinsLabel = source.CounterWinsLabel, CounterLossesLabel = source.CounterLossesLabel,
        CustomHtmlEntry = source.CustomHtmlEntry,
        CustomHtmlSourcePath = source.CustomHtmlSourcePath,
        RouletteTriggerMode = source.RouletteTriggerMode,
        RouletteRewardTitle = source.RouletteRewardTitle,
        RoulettePointCost = source.RoulettePointCost,
        RouletteDonationMinimum = source.RouletteDonationMinimum,
        RouletteShowSeconds = source.RouletteShowSeconds,
        RouletteItems = source.RouletteItems
    };
}
