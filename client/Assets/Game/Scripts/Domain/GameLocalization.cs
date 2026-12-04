using System;
using System.Collections.Generic;

/// <summary>One language selection for client UI and server supplied text.</summary>
public static class GameLocalization
{
    private static readonly Dictionary<string, string> English = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Инвентарь"] = "Inventory", ["Крафт"] = "Crafting", ["Скупщик"] = "Buyer",
        ["Магазин"] = "Shop", ["Необходимые предметы"] = "Required items",
        ["В инвентаре:"] = "In inventory:",
        ["Создать"] = "Craft", ["Нет доступных рецептов"] = "No recipes available",
        ["Чат (T)"] = "Chat (T)", ["Игроки онлайн\n"] = "Players online\n",
        ["Всего: "] = "Total: ", ["Игроки онлайн\nЗагружаем…"] = "Players online\nLoading…",
        ["Отправить"] = "Send", ["Сообщение…"] = "Message…", ["Игрок"] = "Player",
        ["Игрок "] = "Player ", ["Подключаемся к серверу…"] = "Connecting to server…",
        ["Готово"] = "Done", ["Получаем актуальный список серверов…"] = "Loading server list…",
        ["Загружаем список серверов…"] = "Loading server list…",
        ["Попробовать снова"] = "Try again",
        ["Не удалось получить список серверов"] = "Could not load the server list",
        ["Для этой версии пока нет доступных серверов"] = "No servers available for this version yet",
        ["Сервер недоступен"] = "Server unavailable",
        ["Сервер передал некорректный адрес"] = "Server provided an invalid address",
        ["Сервер отклонил действие"] = "Server rejected the action", ["Повторить"] = "Retry",
        ["Главное меню"] = "Main menu", ["Переподключение"] = "Reconnecting",
        ["Несовместимая версия"] = "Incompatible version", ["Доступ ограничен"] = "Access restricted",
        ["Ошибка входа"] = "Sign-in failed", ["Подключение не удалось"] = "Connection failed",
        ["Синхронизация"] = "Synchronizing", ["Проверка игры"] = "Checking game",
        ["Вход в мир"] = "Joining world", ["Подключение"] = "Connecting", ["Загрузка"] = "Loading",
        ["Исходник"] = "Input", ["Топливо"] = "Fuel", ["Результат"] = "Result",
        ["Вы погибли"] = "You died",
        ["Инвентарь выпал там, где вы погибли. Вернитесь за предметами после возрождения."] =
            "Your inventory dropped where you died. Return for your items after respawning.",
        ["Ожидаем подтверждение возрождения от сервера…"] = "Waiting for the server to confirm respawn…",
        ["Далее"] = "Next", ["В путь"] = "Let's go", ["Настройки"] = "Settings",
        ["Управление"] = "Controls", ["Мобильное управление"] = "Touch controls",
        ["Пропустить этап"] = "Skip step", ["Пропустить обучение"] = "Skip tutorial",
        ["Чувствительность"] = "Sensitivity", ["Громкость"] = "Volume",
        ["Дальность прорисовки"] = "Render distance",
        ["Полный экран"] = "Fullscreen", ["Серверы"] = "Servers",
        ["Версия клиента: "] = "Client version: ", ["Выберите сервер"] = "Choose a server",
        ["Обновить список"] = "Refresh list", ["Выберите режим игры"] = "Choose a game mode",
        ["ИГРАТЬ"] = "PLAY", ["Оффлайн"] = "Offline", ["Онлайн"] = "Online", ["Скины"] = "Skins",
        ["Аккаунт"] = "Account", ["Сменить ник"] = "Change nickname",
        ["Ник: 3–16 букв, цифр или _"] = "Nickname: 3–16 letters, digits or _",
        ["Загружаем аккаунт…"] = "Loading account…", ["Сохраняем ник…"] = "Saving nickname…",
        ["Ваш ник: "] = "Your nickname: ", ["Этот ник уже занят"] = "This nickname is taken",
        ["Некорректный ник"] = "Invalid nickname", ["Не удалось сменить ник"] = "Could not change nickname",
        ["Не удалось загрузить аккаунт"] = "Could not load account",
        ["Донат"] = "Donations", ["Кнопка"] = "Button", ["Нет доступных элементов"] = "No items available",
        ["Ломать\n/ атаковать"] = "Break\n/ attack", ["Поставить\n/ открыть"] = "Place\n/ open",
        ["Прыжок"] = "Jump", ["Online-режим недоступен"] = "Online mode is unavailable",
        ["Не удалось создать игровую сессию"] = "Could not create a game session",
        ["Игра остановлена"] = "Game stopped", ["Не удалось подключиться к серверу"] = "Could not connect to server",
        ["Входим в мир…"] = "Joining world…", ["Проверяем содержимое игры…"] = "Checking game content…",
        ["Версия игры не совпадает с версией сервера"] = "Game version does not match the server",
        ["Сервер требует более новую версию игры"] = "Server requires a newer game version",
        ["Синхронизируем мир и инвентарь…"] = "Synchronizing world and inventory…",
        ["Не удалось подтвердить вход. Попробуйте снова."] = "Could not verify sign-in. Try again.",
        ["Доступ к серверу ограничен"] = "Server access is restricted",
        ["Список рецептов сервера некорректен"] = "Server recipe list is invalid",
        ["Загружаем игру…"] = "Loading game…", ["Переподключаемся к серверу…"] = "Reconnecting to server…",
        ["Локальный сервер"] = "Local server", ["Сервер для локальной разработки"] = "Server for local development",
        ["Локальный Docker"] = "Local Docker", ["Локальный мир с аккаунтами"] = "Local world with accounts",
        ["Заброшенная шахта"] = "Abandoned mine", ["Уровень: "] = "Level: ",
        ["Обновление: "] = "Refreshes in: ", ["Сундук"] = "Chest", ["Печь"] = "Furnace",
        ["Торговля"] = "Trading", ["Твёрдый блок"] = "Solid block", ["Плита"] = "Slab",
        ["Ступени"] = "Stairs", ["Вода"] = "Water", ["Лава"] = "Lava",
        ["Растение"] = "Plant", ["Прозрачный блок"] = "Transparent block", ["Дверь"] = "Door",
        ["Трава"] = "Grass", ["Предмет"] = "Item", ["Инструмент"] = "Tool",
        ["Броня"] = "Armor", ["Оружие"] = "Weapon", ["Расходуемый предмет"] = "Consumable",
        ["Магия"] = "Magic", ["Блок"] = "Block", ["Дальнобойное оружие"] = "Ranged weapon",
        ["Полезный предмет"] = "Utility item", ["Руна"] = "Rune", ["Другое"] = "Other",
        ["Текущая цель · "] = "Current goal · ",
        ["Осмотритесь мышью и двигайтесь клавишами WASD. Пробел — прыжок."] =
            "Look around with the mouse and move with WASD. Press Space to jump.",
        ["У вас уже есть каменная кирка, меч и еда. Зажмите левую кнопку мыши, чтобы добывать уголь, железо, золото и алмазы."] =
            "You already have a stone pickaxe, a sword and food. Hold the left mouse button to mine coal, iron, gold and diamonds.",
        ["Продайте добычу через кнопку «Скупщик» и накопите 500 монет."] =
            "Sell your finds to the Buyer and save up 500 coins.",
        ["Купите Region Core в магазине, отойдите от Спавна и установите его в центре будущей базы."] =
            "Buy a Region Core in the Shop, leave Spawn and place it at the center of your future base.",
        ["Поставьте сундук внутри защищённого региона и храните там ценные ресурсы. Железное снаряжение и динамит доступны в магазине."] =
            "Place a chest inside the protected region and keep valuables there. Iron equipment and dynamite are available in the Shop.",
        ["Следите за событиями Метеорита: осколок нужно донести до торговца на Спавне. При смерти он выпадает, а экипировка сохраняется."] =
            "Watch for Meteor events: bring a shard to the trader at Spawn. It drops on death, while equipped gear stays with you.",
        ["Чужие базы можно рейдить динамитом. Core выдерживает несколько попаданий, а во время Breach защита временно отключается."] =
            "You can raid other bases with dynamite. The Core survives several hits; during a breach, protection is temporarily disabled.",
        ["Время до обновления:"] = "Time until refresh:", ["Редкость:"] = "Rarity:",
        ["Обычная"] = "Common", ["Стартовая шахта"] = "Starter Mine", ["Игры"] = "Games",
        ["Выберите игру"] = "Choose a game", ["выбрана"] = "selected", ["Назад"] = "Back",
        ["Автошахта"] = "Auto mine", ["До обновления:"] = "Until refresh:",
        ["Случайный телепорт"] = "Random teleport"
    };
    private static Func<string> languageProvider = () => "ru";
    private static Action<string> languageSetter;
    public static string Language => Normalize(languageProvider?.Invoke());
    public static event Action Changed;
    public static IEnumerable<KeyValuePair<string, string>> BuiltInEntries => English;

    /// <summary>Connects the domain-facing text helpers to the runtime localization package.</summary>
    public static void Attach(Func<string> selectedLanguage, Action<string> selectLanguage)
    {
        languageProvider = selectedLanguage ?? (() => "ru");
        languageSetter = selectLanguage;
    }

    public static void NotifyLocaleChanged() => Changed?.Invoke();

    public static void SetLanguage(string platformLanguage)
    {
        languageSetter?.Invoke(Normalize(platformLanguage));
    }

    public static string Select(string russian, string english) =>
        (Language == "ru" ? First(russian, english) : First(english, russian)) ?? string.Empty;

    private static string Normalize(string languageCode) =>
        !string.IsNullOrWhiteSpace(languageCode) &&
        languageCode.StartsWith("ru", StringComparison.OrdinalIgnoreCase) ? "ru" : "en";

    private static string First(string preferred, string fallback) =>
        !string.IsNullOrWhiteSpace(preferred) ? preferred : fallback;

    public static string EnglishFor(string russian) =>
        English.TryGetValue(russian ?? "", out string en) ? en : russian;

    public static bool HasEnglishTranslation(string russian) => English.ContainsKey(russian ?? "");

    public static string Text(string russian) => Select(russian, EnglishFor(russian));

    public static string ItemName(string russian, string english) =>
        Select(russian, Humanize(english));

    public static string Category(string english)
    {
        string russian;
        switch (english)
        {
            case "Solid": russian = "Твёрдый блок"; break;
            case "Slab": russian = "Плита"; break;
            case "Stairs": russian = "Ступени"; break;
            case "Water": russian = "Вода"; break;
            case "Lava": russian = "Лава"; break;
            case "Plant": russian = "Растение"; break;
            case "Transparent": russian = "Прозрачный блок"; break;
            case "Door": russian = "Дверь"; break;
            case "Grass": russian = "Трава"; break;
            case "Generic": russian = "Предмет"; break;
            case "Tool": russian = "Инструмент"; break;
            case "Armor": russian = "Броня"; break;
            case "Weapon": russian = "Оружие"; break;
            case "Consumable": russian = "Расходуемый предмет"; break;
            case "Magic": russian = "Магия"; break;
            case "Block": russian = "Блок"; break;
            case "Ranged": russian = "Дальнобойное оружие"; break;
            case "Utility": russian = "Полезный предмет"; break;
            case "Rune": russian = "Руна"; break;
            case "Other": russian = "Другое"; break;
            default: russian = english; break;
        }
        return Select(russian, english);
    }

    private static string Humanize(string name)
    {
        if (string.IsNullOrEmpty(name)) return name;
        return System.Text.RegularExpressions.Regex.Replace(name.Replace('_', ' '), "(?<=[a-z])(?=[A-Z])", " ");
    }

}

public sealed class LocalizedValue
{
    private readonly string russian;
    private readonly string english;
    public string Text => GameLocalization.Select(russian, english);

    public LocalizedValue(string legacy, string ru, string en)
    {
        russian = string.IsNullOrWhiteSpace(ru) ? legacy : ru;
        english = string.IsNullOrWhiteSpace(en) ? legacy : en;
    }
}
