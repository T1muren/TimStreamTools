using TimStreamTools.Models;
using TimStreamTools.Services;

namespace TimStreamTools;

public sealed class LibraryTileItem
{
    public WidgetDefinition? Widget { get; init; }
    public bool IsRouletteGroup { get; init; }
    public bool IsInputGroup { get; init; }
    public bool IsAddTile => Widget is null && !IsRouletteGroup && !IsInputGroup;
    public string Name => IsRouletteGroup ? "Рулетки" : IsInputGroup ? "Индикатор нажатий" : Widget?.Name ?? "Добавить виджет";
    public string Kind => IsRouletteGroup ? "Убийца · Выживший · Задания · Игры" : IsInputGroup ? "Геймпад · Педали · Клавиатура" : Widget?.Kind ?? "Создать новый или импортировать HTML";
    public string LibraryPreviewText => IsRouletteGroup ? "☠  РУЛЕТКИ  🎮" : IsInputGroup ? "🎮  НАЖАТИЯ  ⌨" : Widget?.LibraryPreviewText ?? "＋";
    public int Width { get => IsRouletteGroup ? 1920 : IsInputGroup ? 1000 : Widget?.Width ?? 0; set { } }
    public int Height { get => IsRouletteGroup ? 390 : IsInputGroup ? 520 : Widget?.Height ?? 0; set { } }
}
