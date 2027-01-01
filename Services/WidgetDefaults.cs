using TimStreamTools.Models;

namespace TimStreamTools.Services;

public static class WidgetDefaults
{
    public static WidgetDefinition CreateFor(WidgetDefinition existing)
    {
        var widget = new WidgetDefinition { Id = existing.Id, Name = existing.Name, Kind = existing.Kind };
        switch (existing.Kind)
        {
            case "Огненная табличка":
                widget.Header = "НОВОЕ СОБЫТИЕ"; widget.MainText = "TIMUREN";
                widget.SubText = "Добро пожаловать в кузницу"; widget.Animation = "Взрыв";
                break;
            case "Полоса цели":
                widget.Header = "ТЕКУЩАЯ ЦЕЛЬ"; widget.MainText = "ЦЕЛЬ ПО ФОЛЛОВЕРАМ";
                widget.SubText = "777 / 800"; widget.Animation = "Въезд"; widget.Progress = 97;
                widget.GoalCurrent = 777; widget.GoalTarget = 800; widget.Height = 210;
                break;
            case "Компактный статус":
                widget.Header = "СТАТУС"; widget.MainText = "В ЭФИРЕ"; widget.SubText = "Стрим начался";
                widget.Height = 160; widget.Animation = "Пульсация";
                break;
            case MusicRenderer.Kind:
                widget.Header = "Сейчас играет"; widget.MainText = "♫  СЕЙЧАС ИГРАЕТ";
                widget.SubText = "Автоматически из приложения"; widget.Width = 1400; widget.Height = 360; widget.Animation = "Въезд";
                break;
            case MusicRenderer.SpotifyKind:
                widget.Header = "Сейчас играет"; widget.MainText = "♫  SPOTIFY";
                widget.SubText = "Автоматически из Spotify"; widget.AccentColor = "#1DB954";
                widget.MusicBarStart = "#1DB954"; widget.MusicBarEnd = "#1ED760"; widget.MusicBarBackground = "#24372B";
                widget.Width = 1400; widget.Height = 360; widget.Animation = "Въезд";
                break;
            case GamepadRenderer.Kind:
                widget.MainText = "ОГНЕННЫЙ ГЕЙМПАД"; widget.Width = 800; widget.Height = 520;
                break;
            case PedalRenderer.Kind:
                widget.MainText = "ЛЕВАЯ"; widget.SubText = "ПРАВАЯ"; widget.Width = 600; widget.Height = 440; widget.GamepadDeadzone = 5;
                break;
            case KeyboardRenderer.Kind:
                widget.MainText = "⌨  КЛАВИАТУРА"; widget.SubText = "Настраиваемые клавиши";
                widget.Width = 1000; widget.Height = 420; widget.KeyboardLayout = KeyboardLayout.Serialize(KeyboardLayout.Defaults());
                widget.KeyboardButtonsOnly = false;
                break;
            case ClockRenderer.Kind:
                widget.Header = "МЕСТНОЕ ВРЕМЯ"; widget.MainText = "◷  ЖИВОЕ ВРЕМЯ";
                widget.SubText = "Часы, таймер и секундомер"; widget.Width = 700; widget.Height = 260; widget.Animation = "Плавно";
                break;
            case MatchCounterRenderer.Kind:
                widget.Header = "СЧЁТ СЕССИИ"; widget.MainText = "ПОБЕДЫ / ПОРАЖЕНИЯ";
                widget.SubText = "Результаты текущего стрима"; widget.Width = 760; widget.Height = 300; widget.Animation = "Пульсация";
                widget.CounterWinsLabel = "ПОБЕДЫ"; widget.CounterLossesLabel = "ПОРАЖЕНИЯ";
                break;
            case RouletteKinds.Killer:
                ConfigureRoulette(widget, "РУЛЕТКА УБИЙЦЫ", "Убийца + навыки + дополнения", "Рулетка убийцы", 2500, 200);
                break;
            case RouletteKinds.Survivor:
                ConfigureRoulette(widget, "РУЛЕТКА ВЫЖИВШЕГО", "Выживший + навыки + предмет", "Рулетка выжившего", 2000, 150);
                break;
            case RouletteKinds.Viewer:
                ConfigureRoulette(widget, "РУЛЕТКА ЗАДАНИЙ", "Случайное задание", "Получить задание", 1000, 100);
                widget.SubText = "Редактируемый список";
                widget.RouletteItems = "Сыграть без перков\nВыбрать следующего персонажа\nСлучайное испытание\nПоменять билд\nПовторить матч";
                break;
            case RouletteKinds.Games:
                ConfigureRoulette(widget, "ИГРОВАЯ РУЛЕТКА", "Приз — игра на выбранную сумму", "Рулетка игр", 1500, 150);
                widget.SubText = "Редактируемые лимиты подарка"; widget.RouletteTriggerMode = "Только вручную";
                widget.RouletteItems = "Любая игра до 500 ₽\nЛюбая игра до 1 000 ₽\nЛюбая игра до 1 500 ₽\nЛюбая игра до 3 000 ₽\nЛюбая игра до 5 000 ₽\nЛюбая игра до 6 000 ₽";
                break;
            case RouletteKinds.Fortune:
                widget.Header = "КОЛЕСО УЧАСТНИКОВ"; widget.MainText = "Колесо на выбывание";
                widget.SubText = "Отдельный большой источник OBS"; widget.Width = 900; widget.Height = 900;
                widget.RouletteTriggerMode = "Только вручную"; widget.RouletteRewardTitle = "Колесо участников";
                widget.RouletteItems = "Участник 1\nУчастник 2\nУчастник 3\nУчастник 4\nУчастник 5\nУчастник 6";
                break;
            case CustomHtmlRenderer.Kind:
                widget.Header = existing.Header; widget.MainText = existing.MainText; widget.SubText = existing.SubText;
                widget.Width = existing.Width; widget.Height = existing.Height; widget.Animation = "Без анимации";
                widget.CustomHtmlEntry = existing.CustomHtmlEntry; widget.CustomHtmlSourcePath = existing.CustomHtmlSourcePath;
                break;
        }
        return widget;
    }

    private static void ConfigureRoulette(WidgetDefinition widget, string header, string main, string reward, int points, int donation)
    {
        widget.Header = header; widget.MainText = main; widget.SubText = "Нижний оверлей";
        widget.Width = 1920; widget.Height = 390; widget.RouletteRewardTitle = reward;
        widget.RoulettePointCost = points; widget.RouletteDonationMinimum = donation;
    }
}
