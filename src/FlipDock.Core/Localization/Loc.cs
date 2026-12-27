using System.ComponentModel;
using System.Globalization;
using FlipDock.Core.Settings;

namespace FlipDock.Core.Localization;

/// <summary>
/// Lightweight runtime localization. Ukrainian source strings double as keys;
/// switching the language raises PropertyChanged so XAML bindings update live.
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    public static Loc Instance { get; } = new();

    private static AppLanguage _current = AppLanguage.Ukrainian;
    private int _version;

    public event PropertyChangedEventHandler? PropertyChanged;

    public int Version => _version;

    public static AppLanguage Current => _current;

    public static CultureInfo Culture => _current == AppLanguage.English
        ? CultureInfo.GetCultureInfo("en-US")
        : CultureInfo.GetCultureInfo("uk-UA");

    public static void SetLanguage(AppLanguage language)
    {
        if (_current == language)
        {
            return;
        }

        _current = language;
        Instance._version++;
        Instance.PropertyChanged?.Invoke(Instance, new PropertyChangedEventArgs(nameof(Version)));
    }

    public static string T(string ukrainian, params object?[] args) =>
        Translate(_current, ukrainian, args);

    public static string Translate(AppLanguage language, string ukrainian, params object?[] args)
    {
        var text = language == AppLanguage.English && English.TryGetValue(ukrainian, out var translated)
            ? translated
            : ukrainian;
        return args.Length == 0 ? text : string.Format(language == AppLanguage.English ? CultureInfo.GetCultureInfo("en-US") : CultureInfo.GetCultureInfo("uk-UA"), text, args);
    }

    private static readonly Dictionary<string, string> English = new(StringComparer.Ordinal)
    {
        ["FlipDock — Налаштування"] = "FlipDock — Settings",
        ["FlipDock 1.1.0 · WPF · .NET 10 · датчики: LibreHardwareMonitorLib (MPL-2.0)"] =
            "FlipDock 1.1.0 · WPF · .NET 10 · sensors: LibreHardwareMonitorLib (MPL-2.0)",
        ["Додаткова панель"] = "Additional panel",
        ["Панель"] = "Additional panel",
        ["панель з двома сторонами"] = "panel with two faces",
        ["Сторони й програми"] = "Faces & apps",
        ["Загальні"] = "General",
        ["Висота панелі"] = "Panel height",
        ["{0} пікс."] = "{0} px",
        ["Стиль верхньої панелі"] = "Top panel style",
        ["Анімація перетягування іконок"] = "Icon drag animation",
        ["Анімація запуску програм (як на macOS)"] = "App launch animation (like macOS)",
        ["Капсула (іконки й віджети разом)"] = "Capsule (apps and widgets together)",
        ["Окремі плитки"] = "Individual tiles",
        ["Ховати панель, коли застосунок відкрито на весь екран або вікно розгорнуто"] = "Hide panel when an app is full screen or a window is maximized",
        ["Автоприховування верхньої панелі: панель ховається й не займає місця на екрані, а з’являється, коли навести курсор на верхній край екрана (як автоприховування панелі завдань Windows). На робочому столі панель показується автоматично. Коли відкрито застосунок на весь екран або вікно розгорнуто на весь екран кнопкою розгортання, панель не з’являється навіть з автоприховуванням; після закриття такого вікна вона знову показується на робочому столі."] =
            "Top-panel auto-hide: the panel hides and does not reserve screen space, and appears when the cursor reaches the top edge of the screen (like the native Windows taskbar auto-hide). On the desktop the panel appears automatically. While an app is full screen or a window is maximized with the maximize button, the panel never appears even with auto-hide; after such a window is closed, the panel comes back on the desktop.",
        ["Гаряча клавіша для перегортання"] = "Hotkey to flip",
        ["Клацніть і натисніть комбінацію, наприклад Ctrl+Alt+F"] = "Click and press a combination, e.g. Ctrl+Alt+F",
        ["Клацніть у поле й натисніть комбінацію з Ctrl, Alt, Shift або Win. Якщо комбінацію вже зайнято, попередня лишиться робочою."] =
            "Click the field and press a combination with Ctrl, Alt, Shift or Win. If the combination is already taken, the previous one stays active.",
        ["Тема"] = "Theme",
        ["Системна"] = "System",
        ["Темна"] = "Dark",
        ["Світла"] = "Light",
        ["Панель закріплена зверху основного монітора й резервує місце, як рідна панель завдань. Двічі клацніть по порожньому фону панелі або натисніть гарячу клавішу, щоб перегорнути її на іншу сторону. Рідна панель завдань лишається знизу: «Пуск», трей і мова — там."] =
            "The panel is docked to the top of the primary monitor and reserves space like the native taskbar. Double-click the empty panel background or press the hotkey to flip it to the other face. The native Windows taskbar stays at the bottom: Start, tray and language are there.",
        ["Сторона"] = "Face",
        ["Назва"] = "Title",
        ["Закріплені програми"] = "Pinned apps",
        ["Огляд…"] = "Browse…",
        ["Додати .exe або ярлик .lnk з диска"] = "Add an .exe or .lnk shortcut from disk",
        ["Прибрати"] = "Remove",
        ["Вище"] = "Up",
        ["Вище (ближче до програм)"] = "Up (closer to apps)",
        ["Нижче"] = "Down",
        ["Віджети"] = "Widgets",
        ["Годинник, дата і календар"] = "Clock, date and calendar",
        ["+ Годинник"] = "+ Clock",
        ["ЦП, ГП, температури, FPS, пінг"] = "CPU, GPU, temperatures, FPS, ping",
        ["+ Система"] = "+ System",
        ["Оберти кулерів ПК (об/хв)"] = "PC fan speeds (RPM)",
        ["+ Кулери"] = "+ Fans",
        ["Каталог програм"] = "App catalog",
        ["Фільтр за назвою"] = "Filter by name",
        ["Закріпити на цій стороні"] = "Pin to this face",
        ["Завантаження каталогу…"] = "Loading catalog…",
        ["Мова інтерфейсу"] = "Interface language",
        ["Українська"] = "Ukrainian",
        ["Запускати FlipDock під час входу в Windows"] = "Launch FlipDock at Windows sign-in",
        ["Файл налаштувань"] = "Settings file",
        ["Відкрити теку даних"] = "Open data folder",
        ["Журнал"] = "Log",
        ["Відкрити журнал"] = "Open log",
        ["Зберегти"] = "Save",
        ["Закрити"] = "Close",
        ["Тут поки порожньо — перетягніть програму чи ярлик на панель, або правий клік → «Налаштування…»"] =
            "Nothing here yet — drag an app or shortcut onto the panel, or right-click → “Settings…”",
        ["Пн"] = "Mo",
        ["Вт"] = "Tu",
        ["Ср"] = "We",
        ["Чт"] = "Th",
        ["Пт"] = "Fr",
        ["Сб"] = "Sa",
        ["Нд"] = "Su",
        ["Попередній місяць"] = "Previous month",
        ["Наступний місяць"] = "Next month",
        ["Клацніть, щоб відкрити календар"] = "Click to open the calendar",

        // Context menus, tray, settings and messages
        ["Перегорнути панель"] = "Flip panel",
        ["Сховати панель"] = "Hide panel",
        ["Показати панель"] = "Show panel",
        ["Автоприховування верхньої панелі"] = "Top-panel auto-hide",
        ["Увімкнути автоприховування верхньої панелі"] = "Enable top-panel auto-hide",
        ["Вимкнути автоприховування верхньої панелі"] = "Disable top-panel auto-hide",
        ["Налаштування…"] = "Settings…",
        ["Вихід"] = "Exit",
        ["Автозапуск"] = "Autostart",
        ["Перезапустити від імені адміністратора…"] = "Restart as administrator…",
        ["FlipDock — панель"] = "FlipDock — panel",
        ["Відкріпити зі сторони {0}"] = "Unpin from face {0}",
        ["Закріпити також на стороні {0}"] = "Also pin to face {0}",
        ["Відкрити новий екземпляр"] = "Open a new instance",
        ["Закріпити на стороні {0} («{1}»)"] = "Pin to face {0} (“{1}”)",
        ["Закрити вікна"] = "Close windows",
        ["Закрити вікно"] = "Close window",
        ["Завершити програму"] = "Terminate app",
        ["Закрити всі вікна ({0})"] = "Close all windows ({0})",
        ["{0} ({1} вікна)"] = "{0} ({1} windows)",
        ["Відпустіть, щоб закріпити на стороні «{0}»"] = "Drop to pin on face “{0}”",
        ["Не вдалося закріпити: {0}. Підходять .exe, .lnk, .bat, .cmd, .msc, .cpl, .appref-ms."] =
            "Could not pin: {0}. Supported: .exe, .lnk, .bat, .cmd, .msc, .cpl, .appref-ms.",
        ["Не вдалося зберегти налаштування: {0}"] = "Failed to save settings: {0}",
        ["Сканування меню «Пуск» і застосунків Store…"] = "Scanning the Start menu and Store apps…",
        ["Не вдалося завантажити каталог: {0}"] = "Failed to load catalog: {0}",
        ["Сторона {0} — {1}"] = "Face {0} — {1}",
        ["Сторона {0}"] = "Face {0}",
        ["Сторона 1"] = "Face 1",
        ["Сторона 2"] = "Face 2",
        ["Потрібен щонайменше один модифікатор: Ctrl, Alt, Shift або Win."] =
            "At least one modifier is required: Ctrl, Alt, Shift or Win.",
        ["Цю клавішу не можна використати в гарячій комбінації."] =
            "This key cannot be used in a hotkey combination.",
        ["Виберіть програму або ярлик"] = "Choose an app or shortcut",
        ["Програми та ярлики|*.exe;*.lnk;*.bat;*.cmd;*.msc;*.cpl;*.appref-ms|Усі файли|*.*"] =
            "Apps and shortcuts|*.exe;*.lnk;*.bat;*.cmd;*.msc;*.cpl;*.appref-ms|All files|*.*",
        ["Цей файл не схожий на програму (.exe, .lnk, .bat, .cmd…)."] =
            "This file does not look like an app (.exe, .lnk, .bat, .cmd…).",
        ["«{0}» уже закріплено на цій стороні."] = "“{0}” is already pinned on this face.",
        ["У каталозі: {0} програм. Двічі клацніть, щоб закріпити."] =
            "In catalog: {0} apps. Double-click to pin.",
        ["Знайдено: {0} із {1}."] = "Found: {0} of {1}.",
        ["Не вдалося застосувати налаштування: {0}"] = "Failed to apply settings: {0}",
        ["Некоректна гаряча комбінація."] = "Invalid hotkey combination.",
        ["Потрібна основна клавіша після модифікаторів."] = "A main key is required after the modifiers.",
        ["Комбінація не може бути порожньою."] = "The combination cannot be empty.",
        ["Порожній елемент у комбінації."] = "Empty element in the combination.",
        ["Невідомий модифікатор: {0}."] = "Unknown modifier: {0}.",
        ["Невідома клавіша: {0}."] = "Unknown key: {0}.",
        ["Елемент не має назви або цілі запуску."] = "Item has no name or launch target.",
        ["«{0}» не має цілі запуску."] = "“{0}” has no launch target.",
        ["«{0}» має некоректний шлях."] = "“{0}” has an invalid path.",
        ["«{0}»: ціль не знайдено — {1}"] = "“{0}”: target not found — {1}",
        ["Не вдалося запустити «{0}»: {1}"] = "Failed to launch “{0}”: {1}",
        ["Комбінацію {0} уже використовує інша програма."] =
            "The combination {0} is already in use by another app.",
        ["Не вдалося зареєструвати {0} (код {1})."] = "Failed to register {0} (code {1}).",
        ["Не вдалося отримати вікно для гарячої клавіші."] = "Failed to get the hotkey window.",
        ["Не вдалося визначити шлях до FlipDock.exe."] = "Failed to determine the path to FlipDock.exe.",
        ["Не вдалося відкрити ключ автозапуску."] = "Failed to open the autostart registry key.",
        ["Не вдалося отримати вікно панелі."] = "Failed to get the panel window.",
        ["Не вдалося зарезервувати місце на екрані (AppBar). Панель працює як звичайне вікно поверх інших."] =
            "Failed to reserve screen space (AppBar). The panel is running as a regular topmost window.",
        ["Сталася помилка. Подробиці в журналі app.log."] = "An error occurred. See app.log for details.",
        ["Не вдалося застосувати тему: {0}"] = "Failed to apply theme: {0}",
        ["Недійсна гаряча клавіша «{0}»: {1} Застосовано {2}."] =
            "Invalid hotkey “{0}”: {1} Applied {2}.",
        ["Не вдалося зареєструвати гарячу клавішу."] = "Failed to register the hotkey.",
        [" (ще попереджень: {0})"] = " ({0} more warnings)",
        ["Не вдалося запустити від імені адміністратора: {0}"] =
            "Failed to start as administrator: {0}",
        ["Автоприховування увімкнено: наведіть курсор на верхній край екрана, щоб показати панель."] =
            "Auto-hide enabled: hover the top edge of the screen to show the panel.",
        ["Автоприховування вимкнено: панель знову закріплена зверху."] =
            "Auto-hide disabled: the panel is pinned to the top again.",
        ["Автозапуск увімкнено."] = "Autostart enabled.",
        ["Автозапуск вимкнено."] = "Autostart disabled.",
        ["Не вдалося змінити автозапуск: {0}"] = "Failed to change autostart: {0}",
        ["Налаштування збережено, але тему не застосовано: {0}"] =
            "Settings saved, but the theme could not be applied: {0}",
        ["Служби налаштувань недоступні."] = "Settings services are unavailable.",
        ["Не вдалося застосувати налаштування"] = "Failed to apply settings",
        ["Не вдалося прочитати settings.json ({0}). Застосовано типові налаштування."] =
            "Could not read settings.json ({0}). Default settings were applied.",
        ["Файл settings.json пошкоджено ({0}). Його перенесено в {1}, застосовано типові налаштування."] =
            "settings.json is corrupted ({0}). It was moved to {1} and default settings were applied.",
        ["файл порожній"] = "file is empty",
        ["непідтримувана версія {0}"] = "unsupported version {0}",
        ["помилка читання: {0}"] = "read error: {0}",
        ["Помилка перевірки повноекранного режиму"] = "Fullscreen check error",

        // Widgets and sensors
        ["Без назви"] = "Untitled",
        ["Годинник і календар"] = "Clock & calendar",
        ["Система (ЦП, ГП, FPS, пінг)"] = "System (CPU, GPU, FPS, ping)",
        ["Кулери ПК (об/хв)"] = "PC Fans (RPM)",
        ["ГП"] = "GPU",
        ["ГП —"] = "GPU —",
        ["ГП {0:0}% {1}"] = "GPU {0:0}% {1}",
        ["ЦП {0:0}% {1}   {2}"] = "CPU {0:0}% {1}   {2}",
        ["FPS {0} · Пінг {1}"] = "FPS {0} · Ping {1}",
        ["Пінг {0}: {1}"] = "Ping {0}: {1}",
        ["{0} мс"] = "{0} ms",
        ["частота оновлення екрана"] = "display refresh rate",
        ["ЦП: {0:0}% · {1}"] = "CPU: {0:0}% · {1}",
        ["ГП: {0} · {1:0}% · {2}"] = "GPU: {0} · {1:0}% · {2}",
        ["температура —"] = "temperature —",
        ["RAM: {0:0.0}/{1:0.0} ГБ"] = "RAM: {0:0.0}/{1:0.0} GB",
        [" · Батарея: {0}%"] = " · Battery: {0}%",
        [" (заряджання)"] = " (charging)",
        ["FPS: {0:0} — RTSS (активна гра)"] = "FPS: {0:0} — RTSS (active game)",
        ["FPS: {0:0} — {1}; реальний FPS гри показується, коли запущено RTSS / MSI Afterburner"] =
            "FPS: {0:0} — {1}; real game FPS is shown when RTSS / MSI Afterburner is running",
        ["Температура ЦП і кулери материнської плати: перезапустіть FlipDock від імені адміністратора (трей → «Перезапустити від імені адміністратора…»)."] =
            "CPU temperature and motherboard fans: restart FlipDock as administrator (tray → “Restart as administrator…”).",
        ["Кулери —"] = "Fans —",
        ["немає даних"] = "no data",
        ["Оберти кулерів не знайдено. Якщо вентилятори підключені до материнської плати, перезапустіть FlipDock від імені адміністратора (трей → «Перезапустити від імені адміністратора…»), щоб драйвер датчиків їх побачив."] =
            "No fan speeds found. If fans are connected to the motherboard, restart FlipDock as administrator (tray → “Restart as administrator…”) so the sensor driver can detect them.",
        ["Оберти кулерів (об/хв):\n"] = "Fan speeds (RPM):\n",
        ["Кулери материнської плати (ЦП/корпус) недоступні без прав адміністратора: трей → «Перезапустити від імені адміністратора…»."] =
            "Motherboard fans (CPU/case) are unavailable without administrator rights: tray → “Restart as administrator…”.",
    };
}
