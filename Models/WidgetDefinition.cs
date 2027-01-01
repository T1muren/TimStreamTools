using TimStreamTools.Services;

namespace TimStreamTools.Models;

public sealed class WidgetDefinition
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Новый виджет";
    public string Kind { get; set; } = "Огненная табличка";
    public string Header { get; set; } = "TIM STREAM TOOLS";
    public string MainText { get; set; } = "НОВЫЙ ВИДЖЕТ";
    public string LibraryPreviewText => Kind == MatchCounterRenderer.Kind ? $"🏆  {CounterWins} : {CounterLosses}" : Kind == "Педали" ? "ПЕДАЛИ" : Kind == "Клавиатура" ? "⌨  КЛАВИАТУРА" : Kind == "Время" ? "◷  ЖИВОЕ ВРЕМЯ" : Kind == "Свой HTML-виджет" ? MainText : Kind.StartsWith("Рулетка DBD") ? "☠  DBD РУЛЕТКА" : Kind == "Рулетка зрителей" ? "★  РУЛЕТКА ЗАДАНИЙ" : Kind == "Рулетка игр" ? "🎮  РУЛЕТКА ИГР" : Kind == "Колесо фортуны" ? "🎡  КОЛЕСО УЧАСТНИКОВ" : MainText;
    public bool IsRoulette => Kind.StartsWith("Рулетка DBD", StringComparison.Ordinal) || Kind is "Рулетка зрителей" or "Рулетка игр" or "Колесо фортуны";
    public bool IsGroupedRoulette => Kind.StartsWith("Рулетка DBD", StringComparison.Ordinal) || Kind is "Рулетка зрителей" or "Рулетка игр";
    public bool IsGroupedInput => InputWidgetKinds.IsGrouped(Kind);
    public string NavigationName => IsGroupedRoulette ? "Рулетки" : IsGroupedInput ? "Индикатор нажатий" : Name;
    public string NavigationKind => IsGroupedRoulette ? "Убийца · Выживший · Задания · Игры" : IsGroupedInput ? "Геймпад · Педали · Клавиатура" : Kind;
    public string NavigationPreviewText => IsGroupedRoulette ? "☠  РУЛЕТКИ  🎮" : IsGroupedInput ? "🎮  НАЖАТИЯ  ⌨" : MainText;
    public string SubText { get; set; } = "Готов для OBS";
    public string AccentColor { get; set; } = "#ff7417";
    public string MusicBarStart { get; set; } = "#ff3b00";
    public string MusicBarEnd { get; set; } = "#ffd57a";
    public string MusicBarBackground { get; set; } = "#403630";
    public string MusicTimeColor { get; set; } = "#fff5e9";
    public string MusicGlowColor { get; set; } = "#ff7417";
    public bool MusicGlowFromCover { get; set; }
    public string MusicLayout { get; set; } = "Горизонтально";
    public string Animation { get; set; } = "Взрыв";
    public int Width { get; set; } = 900;
    public int Height { get; set; } = 260;
    public int Progress { get; set; } = 67;
    public int GoalCurrent { get; set; }
    public int GoalTarget { get; set; }
    public int GamepadPlayer { get; set; } = -1;
    public int GamepadDeadzone { get; set; } = 3;
    public bool GamepadHideDisconnected { get; set; } = true;
    public int PedalDevice { get; set; } = 1;
    public int PedalAxis { get; set; } = 1;
    public bool PedalSwap { get; set; }
    public string KeyboardLayout { get; set; } = "";
    public bool KeyboardButtonsOnly { get; set; }
    public bool ClockShowSeconds { get; set; } = true;
    public bool ClockShowDate { get; set; } = true;
    public bool Clock24Hour { get; set; } = true;
    public string ClockMode { get; set; } = "Часы";
    public int ClockTimerSeconds { get; set; } = 300;
    public int ClockBackgroundTransparency { get; set; } = 100;
    public int CounterWins { get; set; }
    public int CounterLosses { get; set; }
    public string CounterHistory { get; set; } = "";
    public string CounterWinsLabel { get; set; } = "";
    public string CounterLossesLabel { get; set; } = "";
    public string CustomHtmlEntry { get; set; } = "";
    public string CustomHtmlSourcePath { get; set; } = "";
    public string RouletteTriggerMode { get; set; } = "Только вручную";
    public string RouletteRewardTitle { get; set; } = "Крутить рулетку";
    public int RoulettePointCost { get; set; } = 1000;
    public int RouletteDonationMinimum { get; set; } = 100;
    public int RouletteShowSeconds { get; set; } = 12;
    public string RouletteItems { get; set; } = "Сыграть без перков\nВыбрать следующего персонажа\nСлучайное испытание\nПоменять билд\nПовторить матч";

    public override string ToString() => Name;

    public WidgetDefinition Clone()
    {
        return new WidgetDefinition
        {
            Name = Name + " — копия",
            Kind = Kind,
            Header = Header,
            MainText = MainText,
            SubText = SubText,
            AccentColor = AccentColor,
            MusicBarStart = MusicBarStart, MusicBarEnd = MusicBarEnd,
            MusicBarBackground = MusicBarBackground, MusicTimeColor = MusicTimeColor,
            MusicGlowColor = MusicGlowColor, MusicGlowFromCover = MusicGlowFromCover,
            MusicLayout = MusicLayout,
            Animation = Animation,
            Width = Width,
            Height = Height,
            Progress = Progress,
            GoalCurrent = GoalCurrent,
            GoalTarget = GoalTarget,
            GamepadPlayer = GamepadPlayer,
            GamepadDeadzone = GamepadDeadzone,
            GamepadHideDisconnected = GamepadHideDisconnected,
            PedalDevice = PedalDevice, PedalAxis = PedalAxis, PedalSwap = PedalSwap,
            KeyboardLayout = KeyboardLayout,
            KeyboardButtonsOnly = KeyboardButtonsOnly,
            ClockShowSeconds = ClockShowSeconds, ClockShowDate = ClockShowDate, Clock24Hour = Clock24Hour,
            ClockMode = ClockMode, ClockTimerSeconds = ClockTimerSeconds, ClockBackgroundTransparency = ClockBackgroundTransparency,
            CounterWins = CounterWins, CounterLosses = CounterLosses, CounterHistory = CounterHistory,
            CounterWinsLabel = CounterWinsLabel, CounterLossesLabel = CounterLossesLabel,
            CustomHtmlEntry = CustomHtmlEntry,
            CustomHtmlSourcePath = CustomHtmlSourcePath,
            RouletteTriggerMode = RouletteTriggerMode,
            RouletteRewardTitle = RouletteRewardTitle,
            RoulettePointCost = RoulettePointCost,
            RouletteDonationMinimum = RouletteDonationMinimum,
            RouletteShowSeconds = RouletteShowSeconds,
            RouletteItems = RouletteItems
        };
    }
}
