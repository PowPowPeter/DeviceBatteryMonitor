using System.Globalization;
using System.Windows;
using DeviceBatteryMonitor.Core.Models;
using DeviceBatteryMonitor.Core.Services;

namespace DeviceBatteryMonitor.App.Services;

/// <summary>
/// Динамическая локализация интерфейса и уведомлений (Русский, English, Deutsch) без перезапуска приложения.
/// </summary>
public sealed class LocalizationService
{
    private static readonly Dictionary<string, (string Ru, string En, string De)> Strings = new(StringComparer.Ordinal)
    {
        // App & Navigation (5 main sections)
        ["Nav_Dashboard"] = ("Главная", "Home", "Start"),
        ["Nav_Analytics"] = ("Статистика", "Statistics", "Statistik"),
        ["Nav_Widgets"] = ("Виджеты", "Widgets", "Widgets"),
        ["Nav_Diagnostics"] = ("Диагностика", "Diagnostics", "Diagnose"),
        ["Nav_Gaming"] = ("Gaming Mode", "Gaming Mode", "Gaming-Modus"),
        ["Nav_Settings"] = ("Настройки", "Settings", "Einstellungen"),
        ["Range_Day"] = ("За сутки", "24h", "24 Std."),
        ["Range_Week"] = ("За неделю", "7 days", "7 Tage"),
        ["Range_Month"] = ("За месяц", "30 days", "30 Tage"),
        ["Range_All"] = ("За всё время", "All time", "Gesamt"),
        ["Widgets_Title"] = ("Виджеты и Floating HUD", "Widgets & Floating HUD", "Widgets & Floating HUD"),
        ["Widgets_Subtitle"] = ("Настройте компактную панель заряда поверх окон и игр", "Customize the floating charge overlay for desktop and games", "Passe das kompakte Akku-Overlay über Fenstern und Spielen an"),
        ["Widgets_Scale"] = ("Размер / масштаб виджета", "Widget scale / size", "Widget-Größe"),
        ["Widgets_Devices"] = ("Устройства в Floating HUD", "Devices shown in HUD", "Geräte im HUD"),
        ["Diag_Title"] = ("Диагностика устройств", "Device Diagnostics", "Gerätediagnose"),
        ["Diag_Subtitle"] = ("VID/PID, HID-интерфейсы, драйверы, источники батареи и журнал ошибок", "VID/PID, HID interfaces, drivers, battery sources, and error log", "VID/PID, HID-Schnittstellen, Treiber, Akkuquellen und Fehlerprotokoll"),
        ["Diag_ExportReport"] = ("Экспорт отчёта", "Export report", "Bericht exportieren"),
        ["Diag_LogsTitle"] = ("Последние записи журнала", "Recent diagnostic log entries", "Letzte Protokolleinträge"),
        ["Diag_OpenLogs"] = ("Открыть журнал", "Open log", "Protokoll öffnen"),
        ["Diag_CopyLogs"] = ("Копировать", "Copy all", "Kopieren"),
        ["Diag_OpenFolder"] = ("Открыть папку", "Open folder", "Ordner öffnen"),
        ["Diag_LogsHint"] = ("Файл diagnostics.log — откройте в отдельном окне для просмотра и копирования", "diagnostics.log — open in a separate window to inspect and copy", "diagnostics.log — in separatem Fenster öffnen und kopieren"),
        ["Diag_DeepRush"] = ("Глубокая диагностика SmartBuy RUSH X14", "Deep SmartBuy RUSH X14 Diagnostics", "SmartBuy RUSH X14 Tiefendiagnose"),
        ["Set_Tab_Personalization"] = ("Персонализация", "Personalization", "Personalisierung"),
        ["Set_Tab_Notifications"] = ("Уведомления", "Notifications", "Benachrichtigungen"),
        ["Set_Tab_System"] = ("Система и профили", "System & Profiles", "System & Profile"),
        ["Set_Tab_Updates"] = ("Обновления", "Updates", "Updates"),
        ["Set_RoundingLabel"] = ("Скругление элементов", "Corner rounding", "Eckenrundung"),
        ["Set_AnimationsLabel"] = ("Плавные анимации интерфейса", "Smooth UI animations", "Flüssige Animationen"),
        ["Set_NotifyUnavailable"] = ("Недоступность данных о заряде", "Battery data unavailable", "Akkudaten nicht verfügbar"),
        ["Set_NotifyError"] = ("Ошибки подключения и питания", "Connection & power errors", "Verbindungs- & Stromfehler"),
        ["Insights_Title"] = ("СВОДКА", "INSIGHTS", "EINBLICKE"),
        ["Insights_Charging"] = ("устройств заряжается", "devices charging", "Geräte laden"),
        ["Show_Hidden"] = ("Показать скрытые", "Show hidden", "Ausgeblendete zeigen"),
        ["Footer_Shown"] = ("Показано:", "Shown:", "Angezeigt:"),
        ["Footer_Hidden"] = ("Скрыто:", "Hidden:", "Ausgeblendet:"),
        ["Art_Caption"] = ("Примерная иллюстрация типа устройства", "Representative device illustration", "Symbolische Gerätedarstellung"),
        ["Card_LowBadge"] = ("Низкий заряд", "Low battery", "Niedriger Akku"),
        ["Card_Manage"] = ("Подробнее ›", "Details ›", "Details ›"),
        ["Unit_Sec"] = ("с", "s", "s"),
        ["Tip_Minimize"] = ("Свернуть", "Minimize", "Minimieren"),
        ["Tip_Maximize"] = ("Развернуть", "Maximize", "Maximieren"),
        ["Tip_Close"] = ("Закрыть", "Close", "Schließen"),
        ["Tip_Collapse"] = ("Свернуть / развернуть панель", "Collapse / expand sidebar", "Seitenleiste ein-/ausklappen"),
        ["Tip_HideDevice"] = ("Скрыть / показать устройство", "Hide / show device", "Gerät aus-/einblenden"),
        ["Tip_CustomizeDevice"] = ("Настроить устройство", "Customize device", "Gerät anpassen"),
        ["Tray_CompactMode"] = ("Компактный режим", "Compact mode", "Kompaktmodus"),
        ["Hud_OverlayTooltip"] = ("Игровой оверлей (Floating HUD)", "Gaming overlay (Floating HUD)", "Gaming-Overlay (Floating HUD)"),
        ["Nav_Categories"] = ("КАТЕГОРИИ", "CATEGORIES", "KATEGORIEN"),
        ["Cat_AllDevices"] = ("Все устройства", "All devices", "Alle Geräte"),
        ["Cat_Mice"] = ("Мыши", "Mice", "Mäuse"),
        ["Cat_Keyboards"] = ("Клавиатуры", "Keyboards", "Tastaturen"),
        ["Cat_Headphones"] = ("Наушники", "Headphones", "Kopfhörer"),
        ["Cat_Gamepads"] = ("Геймпады", "Gamepads", "Gamepads"),
        ["Sidebar_Status"] = ("Статус мониторинга", "Monitoring status", "Überwachungsstatus"),
        ["Sidebar_AutoRefresh"] = ("Автообновление:", "Auto-refresh:", "Auto-Aktualisierung:"),
        ["Sidebar_Theme"] = ("Сменить тему", "Switch theme", "Design wechseln"),
        ["Sidebar_Hud"] = ("Floating HUD", "Floating HUD", "Floating HUD"),

        // Dashboard
        ["Dash_Title"] = ("Мои устройства", "My Devices", "Meine Geräte"),
        ["Dash_Subtitle"] = ("Реальный заряд беспроводных мышей, клавиатур, наушников и геймпадов", "Real battery levels for wireless mice, keyboards, headsets, and gamepads", "Echte Akkustände für kabellose Mäuse, Tastaturen, Headsets und Gamepads"),
        ["Btn_Refresh"] = ("Обновить", "Refresh", "Aktualisieren"),
        ["Kpi_Connected"] = ("ПОДКЛЮЧЕНО", "CONNECTED", "VERBUNDEN"),
        ["Kpi_WithData"] = ("С данными о заряде:", "With battery data:", "Mit Akkudaten:"),
        ["Kpi_Average"] = ("СРЕДНИЙ ЗАРЯД", "AVERAGE CHARGE", "DURCHSCHNITT"),
        ["Kpi_ExactPct"] = ("С точным %", "Reporting %", "Mit %-Angabe"),
        ["Kpi_Low"] = ("НИЗКИЙ ЗАРЯД", "LOW BATTERY", "NIEDRIGER AKKU"),
        ["Kpi_Min"] = ("Мин.:", "Min.:", "Min.:"),
        ["Filter_All"] = ("Все", "All", "Alle"),
        ["Filter_Connected"] = ("Подключённые", "Connected", "Verbunden"),
        ["Filter_Disconnected"] = ("Отключённые", "Disconnected", "Getrennt"),
        ["Filter_ResetCat"] = ("✕ Сбросить фильтр категории", "✕ Clear category filter", "✕ Kategoriefilter löschen"),
        ["Empty_Title"] = ("Устройства не найдены", "No devices found", "Keine Geräte gefunden"),
        ["Empty_Desc"] = ("Подключите Bluetooth-устройство или USB-приёмник и нажмите «Обновить».", "Connect a Bluetooth device or USB receiver and click Refresh.", "Verbinde ein Bluetooth-Gerät oder einen USB-Empfänger und klicke auf Aktualisieren."),
        ["Btn_RefreshList"] = ("Обновить список", "Refresh list", "Liste aktualisieren"),

        // Detail panel
        ["Detail_Connection"] = ("Подключение", "Connection", "Verbindung"),
        ["Detail_Source"] = ("Источник", "Source", "Quelle"),
        ["Detail_Manufacturer"] = ("Производитель", "Manufacturer", "Hersteller"),
        ["Detail_Updated"] = ("Обновлено", "Updated", "Aktualisiert"),
        ["Detail_Runtime"] = ("Оценка работы", "Est. runtime", "Restlaufzeit"),
        ["Detail_Details"] = ("Детали", "Details", "Details"),
        ["Detail_Id"] = ("ID", "ID", "ID"),
        ["Detail_PinTray"] = ("Закрепить в системном трее", "Pin to system tray", "An Taskleiste anheften"),
        ["Detail_UnpinTray"] = ("Убрать закрепление из трея", "Unpin from system tray", "Von Taskleiste lösen"),
        ["Detail_Edit"] = ("Изменить", "Edit", "Bearbeiten"),
        ["Detail_Forget"] = ("Забыть", "Forget", "Entfernen"),
        ["Detail_DiagnosticsRush"] = ("Диагностика SmartBuy RUSH X14", "SmartBuy RUSH X14 Diagnostics", "SmartBuy RUSH X14 Diagnose"),
        ["Detail_SelectPrompt"] = ("Выберите устройство слева, чтобы увидеть подробную информацию.", "Select a device on the left to inspect its details.", "Wähle links ein Gerät aus, um Details anzuzeigen."),
        ["Detail_MutedBadge"] = ("Без уведомлений", "Muted", "Stumm"),

        // Status & common
        ["Status_Connected"] = ("Подключено", "Connected", "Verbunden"),
        ["Status_Disconnected"] = ("Отключено", "Disconnected", "Getrennt"),
        ["Status_NoData"] = ("Нет данных", "No data", "Keine Daten"),
        ["Status_NoBatteryData"] = ("Нет данных о заряде", "No battery data", "Keine Akkudaten"),
        ["Status_Waiting"] = ("Ожидание данных...", "Waiting for data...", "Warte auf Daten..."),
        ["Btn_Save"] = ("Сохранить", "Save", "Speichern"),
        ["Btn_Cancel"] = ("Отмена", "Cancel", "Abbrechen"),
        ["Btn_Close"] = ("Закрыть", "Close", "Schließen"),
        ["Btn_Exit"] = ("Выход", "Exit", "Beenden"),

        // Analytics
        ["Analytics_Title"] = ("История и аналитика", "History & Analytics", "Verlauf & Analyse"),
        ["Analytics_Subtitle"] = ("Реальная динамика заряда, журнал подключений и оценка времени работы без выдуманных данных", "Real battery trends, connection history, and runtime estimates with zero fabricated data", "Echte Akkuverläufe, Verbindungsprotokoll und Laufzeitschätzung ohne fiktive Daten"),
        ["Analytics_Device"] = ("Устройство", "Device", "Gerät"),
        ["Analytics_ExportCsv"] = ("Экспорт CSV", "Export CSV", "CSV exportieren"),
        ["Analytics_ExportJson"] = ("Экспорт JSON", "Export JSON", "JSON exportieren"),
        ["Analytics_Points"] = ("Точек замера", "Battery samples", "Messpunkte"),
        ["Analytics_DrainRate"] = ("Скорость разряда", "Drain rate", "Entladerate"),
        ["Analytics_EstRuntime"] = ("Прогноз автономности", "Estimated runtime", "Restlaufzeit"),
        ["Analytics_ChartTitle"] = ("График изменения заряда", "Battery Charge History", "Akkuladeverlauf"),
        ["Analytics_NoChart"] = ("Недостаточно реальных замеров для построения графика. Приложение автоматически записывает изменения заряда во время работы.", "Not enough real samples to plot a chart yet. Changes are recorded automatically during use.", "Noch nicht genügend echte Messpunkte für ein Diagramm. Änderungen werden automatisch aufgezeichnet."),
        ["Analytics_EventsTitle"] = ("История подключений", "Connection History", "Verbindungsverlauf"),
        ["Analytics_NoEvents"] = ("События подключений пока не зафиксированы.", "No connection events recorded yet.", "Noch keine Verbindungsereignisse aufgezeichnet."),

        // Gaming Mode
        ["Gaming_Title"] = ("Gaming Mode", "Gaming Mode", "Gaming-Modus"),
        ["Gaming_Subtitle"] = ("Крупные индикаторы заряда и сниженный фоновый опрос устройств", "Large charge gauges and reduced background polling load", "Große Akkuanzeigen und reduzierte Hintergrundlast"),
        ["Gaming_Toggle"] = ("Активировать экономичный режим", "Enable low-overhead mode", "Energiesparmodus aktivieren"),
        ["Gaming_ActiveNote"] = ("Фоновые анимации графиков остановлены, интервал опроса увеличен.", "Background chart animations paused; polling interval extended.", "Diagrammanimationen pausiert, Abfrageintervall verlängert."),
        ["Gaming_OpenHud"] = ("Показать Floating HUD", "Show Floating HUD", "Floating HUD anzeigen"),
        ["Gaming_ExitMode"] = ("Вернуться к обзору", "Back to Dashboard", "Zurück zur Übersicht"),

        // HUD
        ["Hud_Title"] = ("Заряд устройств", "Device Battery", "Geräteakkus"),
        ["Hud_Empty"] = ("Нет подключённых устройств", "No connected devices", "Keine verbundenen Geräte"),
        ["Hud_MiniTooltip"] = ("Компактный мини-режим", "Compact mini mode", "Kompakter Minimodus"),
        ["Hud_PinTooltip"] = ("Поверх всех окон", "Always on top", "Immer im Vordergrund"),
        ["Hud_OpenMain"] = ("Открыть окно", "Open window", "Fenster öffnen"),

        // Tray
        ["Tray_Open"] = ("Открыть Device Battery Monitor", "Open Device Battery Monitor", "Device Battery Monitor öffnen"),
        ["Tray_Refresh"] = ("Обновить сейчас", "Refresh now", "Jetzt aktualisieren"),
        ["Tray_PinMenu"] = ("Устройство в трее", "Tray device", "Infobereich-Gerät"),
        ["Tray_AutoMin"] = ("Автоматически (минимальный заряд)", "Automatic (lowest charge)", "Automatisch (niedrigster Stand)"),
        ["Tray_Theme"] = ("Тема", "Theme", "Design"),
        ["Tray_Language"] = ("Язык", "Language", "Sprache"),
        ["Tray_Startup"] = ("Запускать с Windows", "Start with Windows", "Mit Windows starten"),
        ["Tray_Hud"] = ("Floating HUD", "Floating HUD", "Floating HUD"),
        ["Tray_Gaming"] = ("Gaming Mode", "Gaming Mode", "Gaming-Modus"),
        ["Tray_Analytics"] = ("История и аналитика", "History & Analytics", "Verlauf & Analyse"),

        // Settings headers & controls
        ["Set_Title"] = ("Настройки", "Settings", "Einstellungen"),
        ["Set_Subtitle"] = ("Оформление, локализация, карточки, Floating HUD, уведомления, резервные копии и обновления", "Appearance, language, cards, Floating HUD, alerts, backups, and updates", "Design, Sprache, Karten, Floating HUD, Benachrichtigungen, Backups und Updates"),
        ["Set_Appearance"] = ("Внешний вид и персонализация", "Appearance & Personalization", "Darstellung & Personalisierung"),
        ["Set_ThemeLabel"] = ("Тема оформления", "Color theme", "Farbdesign"),
        ["Set_AccentLabel"] = ("Акцентный цвет", "Accent color", "Akzentfarbe"),
        ["Set_LanguageLabel"] = ("Язык интерфейса", "Interface language", "Oberflächensprache"),
        ["Set_DensityLabel"] = ("Плотность карточек", "Card layout density", "Kartendichte"),
        ["Set_ShowBar"] = ("Показывать полосу заряда на карточках", "Show charge bar on cards", "Akkubalken auf Karten anzeigen"),
        ["Set_ShowSource"] = ("Показывать тип подключения и источник", "Show connection type on cards", "Verbindungstyp auf Karten anzeigen"),
        ["Set_ShowRuntime"] = ("Показывать прогноз автономности на карточках", "Show runtime estimate on cards", "Restlaufzeit auf Karten anzeigen"),
        ["Set_RefreshLabel"] = ("Интервал автообновления", "Auto-refresh interval", "Aktualisierungsintervall"),
        ["Set_GamingInterval"] = ("Интервал опроса в Gaming Mode", "Gaming Mode polling interval", "Gaming-Modus-Intervall"),

        ["Set_HudGroup"] = ("Floating HUD и виджет", "Floating HUD Widget", "Floating-HUD-Widget"),
        ["Set_HudEnable"] = ("Показывать Floating HUD поверх экрана", "Enable Floating HUD overlay", "Floating HUD aktivieren"),
        ["Set_HudMini"] = ("Компактный мини-режим", "Compact mini mode", "Kompakter Minimodus"),
        ["Set_HudTopmost"] = ("Закрепить поверх других окон", "Always on top", "Immer im Vordergrund"),
        ["Set_HudOpacity"] = ("Прозрачность HUD", "HUD opacity", "HUD-Deckkraft"),
        ["Set_HudHotkey"] = ("Горячая клавиша показа / скрытия", "Show/hide global hotkey", "Globale Tastenkombination"),

        ["Set_NotifyGroup"] = ("Уведомления", "Notifications", "Benachrichtigungen"),
        ["Set_NotifyWarn"] = ("Предупреждение о заряде (30%)", "Warning alert (30%)", "Warnung (30%)"),
        ["Set_NotifyLow"] = ("Низкий заряд (20%)", "Low battery alert (20%)", "Niedriger Akku (20%)"),
        ["Set_NotifyCrit"] = ("Критический уровень (10%)", "Critical alert (10%)", "Kritischer Stand (10%)"),
        ["Set_NotifyCustomToast"] = ("Красивые toast-уведомления с иконкой устройства", "Rich toast notifications with device icon", "Moderne Toast-Benachrichtigungen mit Gerätesymbol"),
        ["Set_NotifyThreshold"] = ("Глобальный порог низкого заряда", "Global low battery threshold", "Globaler Schwellenwert"),
        ["Set_NotifyFull"] = ("Уведомлять о полной зарядке (100%)", "Notify when fully charged (100%)", "Bei vollem Akku (100%) melden"),
        ["Set_NotifyConn"] = ("Уведомлять о подключении и отключении", "Notify on connect / disconnect", "Bei Verbindung / Trennung melden"),
        ["Set_NotifyTest"] = ("Отправить тестовое уведомление", "Send test notification", "Testbenachrichtigung senden"),
        ["Set_PowerSaver"] = ("Энергосберегающий режим (меньше фоновой нагрузки)", "Power Saver mode (lower background load)", "Energiesparmodus (weniger Last)"),
        ["Set_Profiles"] = ("Профили устройств", "Multi-device profiles", "Geräteprofile"),
        ["Set_ProfileSave"] = ("Сохранить текущий", "Save current", "Aktuelles speichern"),
        ["Set_ProfileNew"] = ("Новый профиль", "New profile", "Neues Profil"),
        ["Set_DownloadUpdate"] = ("Скачать обновление", "Download update", "Update laden"),
        ["Set_Rollback"] = ("Откатиться к пред. версии", "Rollback previous version", "Zurück zur vorherigen Version"),
        ["Detail_WinSettings"] = ("Настройки Windows", "Windows Settings", "Windows-Einstellungen"),
        ["Dash_Profile"] = ("Профиль:", "Profile:", "Profil:"),

        ["Set_SystemGroup"] = ("Система и управление приложением", "System & App Management", "System & Verwaltung"),
        ["Set_Startup"] = ("Запускать вместе с Windows", "Start with Windows", "Mit Windows starten"),
        ["Set_MinTray"] = ("Сворачивать в трей при закрытии окна", "Minimize to tray on close", "Beim Schließen in Tray minimieren"),
        ["Set_ShowNoBat"] = ("Показывать устройства без данных о заряде", "Show devices without battery data", "Geräte ohne Akkudaten anzeigen"),
        ["Set_ShowDisc"] = ("Показывать отключённые устройства во вкладке «Все»", "Show disconnected devices in All tab", "Getrennte Geräte unter Alle anzeigen"),
        ["Set_Portable"] = ("Portable Mode (хранить данные рядом с EXE)", "Portable Mode (store data next to EXE)", "Portabler Modus (Daten neben EXE)"),
        ["Set_BackupExport"] = ("Создать резервную копию", "Export backup", "Backup exportieren"),
        ["Set_BackupImport"] = ("Восстановить настройки", "Restore backup", "Backup wiederherstellen"),

        ["Set_UpdateGroup"] = ("Обновления и диагностика", "Updates & Diagnostics", "Updates & Diagnose"),
        ["Set_AutoUpdate"] = ("Автоматическая проверка", "Automatic update checks", "Automatische Update-Prüfung"),
        ["Set_UpdateFreq"] = ("Частота проверки", "Check frequency", "Prüfintervall"),
        ["Set_NotifyUpdates"] = ("Уведомлять о новых версиях", "Notify about new versions", "Über neue Versionen benachrichtigen"),
        ["Set_IncludePre"] = ("Получать Pre-release (тестовые версии)", "Include pre-release versions", "Vorabversionen (Pre-release) erhalten"),
        ["Set_CurrentVer"] = ("Текущая версия", "Current version", "Aktuelle Version"),
        ["Set_LatestVer"] = ("Последняя доступная версия", "Latest available version", "Neueste verfügbare Version"),
        ["Set_RepoConfig"] = ("GitHub-репозиторий (OWNER/REPO)", "GitHub repository (OWNER/REPO)", "GitHub-Repository (OWNER/REPO)"),
        ["Set_OpenUpdateWin"] = ("Посмотреть обновление", "View update", "Update anzeigen"),
        ["Set_UpdateHistory"] = ("История обновлений", "Update history", "Update-Verlauf"),
        ["Set_UpdateUrl"] = ("URL JSON-ленты обновлений (опционально)", "Update feed JSON URL (optional)", "Update-JSON-URL (optional)"),
        ["Set_CheckUpdatesBtn"] = ("Проверить обновления сейчас", "Check for updates now", "Jetzt nach Updates suchen"),
        ["Set_AboutTitle"] = ("О программе и данных", "About & Storage", "Über & Speicher"),
    };

    public AppLanguage CurrentLanguage { get; private set; } = AppLanguage.Ru;
    public event EventHandler<AppLanguage>? LanguageChanged;

    public void ApplyLanguage(AppLanguage lang)
    {
        CurrentLanguage = lang;
        var culture = lang switch
        {
            AppLanguage.En => new CultureInfo("en-US"),
            AppLanguage.De => new CultureInfo("de-DE"),
            _ => new CultureInfo("ru-RU")
        };
        Thread.CurrentThread.CurrentCulture = culture;
        Thread.CurrentThread.CurrentUICulture = culture;

        var app = Application.Current;
        if (app is not null)
        {
            foreach (var kv in Strings)
            {
                string val = Pick(kv.Value, lang);
                app.Resources["Loc_" + kv.Key] = val;
            }
        }

        LanguageChanged?.Invoke(this, lang);
    }

    public string Get(string key) =>
        Strings.TryGetValue(key, out var tuple) ? Pick(tuple, CurrentLanguage) : key;

    public (string Title, string Message) FormatAlert(AlertNotification alert)
    {
        string name = string.IsNullOrWhiteSpace(alert.DeviceName) ? alert.Title : alert.DeviceName;
        return alert.Kind switch
        {
            AlertKind.CriticalBattery => CurrentLanguage switch
            {
                AppLanguage.En => ($"Critical battery: {name}", alert.BatteryPercentage.HasValue ? $"Charge immediately ({alert.BatteryPercentage.Value}% remaining)!" : "Battery level is critical!"),
                AppLanguage.De => ($"Kritischer Akkustand: {name}", alert.BatteryPercentage.HasValue ? $"Sofort aufladen ({alert.BatteryPercentage.Value}% verbleibend)!" : "Der Akkustand ist kritisch!"),
                _ => ($"Критический заряд: {name}", alert.BatteryPercentage.HasValue ? $"Срочно зарядите устройство (осталось {alert.BatteryPercentage.Value}%)." : "Критический уровень заряда!")
            },
            AlertKind.WarningBattery => CurrentLanguage switch
            {
                AppLanguage.En => ($"Battery warning: {name}", alert.BatteryPercentage.HasValue ? $"Battery dropped to {alert.BatteryPercentage.Value}%." : "Battery is getting low."),
                AppLanguage.De => ($"Akkuwarnung: {name}", alert.BatteryPercentage.HasValue ? $"Akkustand auf {alert.BatteryPercentage.Value}% gefallen." : "Akku wird schwächer."),
                _ => ($"Предупреждение о заряде: {name}", alert.BatteryPercentage.HasValue ? $"Уровень заряда снизился до {alert.BatteryPercentage.Value}%." : "Заряд снижается.")
            },
            AlertKind.DataUnavailable => CurrentLanguage switch
            {
                AppLanguage.En => ($"Battery data unavailable: {name}", "Device does not report battery telemetry."),
                AppLanguage.De => ($"Akkudaten nicht verfügbar: {name}", "Gerät meldet keinen Akkustand."),
                _ => ($"Нет данных о заряде: {name}", "Устройство не передаёт уровень заряда.")
            },
            AlertKind.ConnectionError => CurrentLanguage switch
            {
                AppLanguage.En => ($"Device error: {name}", "Connection or charging error detected."),
                AppLanguage.De => ($"Gerätefehler: {name}", "Verbindungs- oder Ladefehler erkannt."),
                _ => ($"Ошибка устройства: {name}", "Обнаружена ошибка подключения или питания.")
            },
            AlertKind.LowBattery => CurrentLanguage switch
            {
                AppLanguage.En => ($"Low battery: {name}", alert.BatteryPercentage.HasValue ? $"Please charge your device ({alert.BatteryPercentage.Value}% remaining)." : "Battery level is low."),
                AppLanguage.De => ($"Niedriger Akkustand: {name}", alert.BatteryPercentage.HasValue ? $"Bitte lade dein Gerät auf ({alert.BatteryPercentage.Value}% verbleibend)." : "Der Akkustand ist niedrig."),
                _ => ($"Низкий заряд: {name}", alert.BatteryPercentage.HasValue ? $"Пожалуйста, зарядите устройство (осталось {alert.BatteryPercentage.Value}%)." : "Низкий уровень заряда.")
            },
            AlertKind.FullCharge => CurrentLanguage switch
            {
                AppLanguage.En => ($"Fully charged: {name}", "Battery charge is complete (100%)."),
                AppLanguage.De => ($"Vollständig geladen: {name}", "Der Akku ist vollständig geladen (100%)."),
                _ => ($"Устройство заряжено: {name}", "Батарея полностью заряжена (100%).")
            },
            AlertKind.Connected => CurrentLanguage switch
            {
                AppLanguage.En => (name, alert.BatteryPercentage.HasValue ? $"Device connected — {alert.BatteryPercentage.Value}% battery." : "Device connected."),
                AppLanguage.De => (name, alert.BatteryPercentage.HasValue ? $"Gerät verbunden — {alert.BatteryPercentage.Value}% Akku." : "Gerät verbunden."),
                _ => (name, alert.BatteryPercentage.HasValue ? $"Устройство подключено — заряд {alert.BatteryPercentage.Value}%." : "Устройство подключено.")
            },
            AlertKind.Disconnected => CurrentLanguage switch
            {
                AppLanguage.En => (name, "Device disconnected."),
                AppLanguage.De => (name, "Gerät getrennt."),
                _ => (name, "Устройство отключено.")
            },
            _ => (alert.Title, alert.Message)
        };
    }

    public string FormatRuntimeHours(double? hours)
    {
        if (!hours.HasValue || hours.Value <= 0)
            return "—";

        if (hours.Value < 1.0)
        {
            int mins = Math.Max(1, (int)Math.Round(hours.Value * 60));
            return CurrentLanguage switch
            {
                AppLanguage.En => $"~{mins} min",
                AppLanguage.De => $"~{mins} Min.",
                _ => $"~{mins} мин"
            };
        }

        if (hours.Value < 48.0)
        {
            int h = (int)Math.Round(hours.Value);
            return CurrentLanguage switch
            {
                AppLanguage.En => $"~{h} h",
                AppLanguage.De => $"~{h} Std.",
                _ => $"~{h} ч"
            };
        }

        double days = Math.Round(hours.Value / 24.0, 1);
        return CurrentLanguage switch
        {
            AppLanguage.En => $"~{days:0.#} d",
            AppLanguage.De => $"~{days:0.#} T.",
            _ => $"~{days:0.#} дн"
        };
    }

    public string FormatCategory(DeviceCategory cat) => (cat, CurrentLanguage) switch
    {
        (DeviceCategory.Mouse, AppLanguage.En) => "Mouse",
        (DeviceCategory.Mouse, AppLanguage.De) => "Maus",
        (DeviceCategory.Mouse, _) => "Мышь",
        (DeviceCategory.Keyboard, AppLanguage.En) => "Keyboard",
        (DeviceCategory.Keyboard, AppLanguage.De) => "Tastatur",
        (DeviceCategory.Keyboard, _) => "Клавиатура",
        (DeviceCategory.Headphones, AppLanguage.En) => "Headphones",
        (DeviceCategory.Headphones, AppLanguage.De) => "Kopfhörer",
        (DeviceCategory.Headphones, _) => "Наушники",
        (DeviceCategory.Earbuds, AppLanguage.En) => "Earbuds",
        (DeviceCategory.Earbuds, AppLanguage.De) => "Ohrhörer",
        (DeviceCategory.Earbuds, _) => "TWS-наушники",
        (DeviceCategory.Gamepad, _) => CurrentLanguage == AppLanguage.Ru ? "Геймпад" : "Gamepad",
        (DeviceCategory.Controller, AppLanguage.Ru) => "Контроллер",
        (DeviceCategory.Controller, _) => "Controller",
        (DeviceCategory.Speaker, AppLanguage.En) => "Speaker",
        (DeviceCategory.Speaker, AppLanguage.De) => "Lautsprecher",
        (DeviceCategory.Speaker, _) => "Колонка",
        (DeviceCategory.Stylus, AppLanguage.En) => "Stylus",
        (DeviceCategory.Stylus, AppLanguage.De) => "Stift",
        (DeviceCategory.Stylus, _) => "Стилус",
        (_, AppLanguage.En) => "Device",
        (_, AppLanguage.De) => "Gerät",
        _ => "Устройство"
    };

    public string FormatConnection(ConnectionKind kind) => (kind, CurrentLanguage) switch
    {
        (ConnectionKind.Bluetooth, _) => "Bluetooth",
        (ConnectionKind.BluetoothLe, _) => "Bluetooth LE",
        (ConnectionKind.UsbReceiver, AppLanguage.En) => "USB Receiver",
        (ConnectionKind.UsbReceiver, AppLanguage.De) => "USB-Empfänger",
        (ConnectionKind.UsbReceiver, _) => "USB-приёмник",
        (ConnectionKind.UsbWired, AppLanguage.En) => "USB Cable",
        (ConnectionKind.UsbWired, AppLanguage.De) => "USB-Kabel",
        (ConnectionKind.UsbWired, _) => "USB-кабель",
        (_, AppLanguage.En) => "Wireless",
        (_, AppLanguage.De) => "Kabellos",
        _ => "Беспроводное"
    };

    public string FormatRelativeTime(DateTimeOffset? utc)
    {
        if (!utc.HasValue)
            return "—";

        var local = utc.Value.ToLocalTime();
        var diff = DateTimeOffset.Now - local;

        if (diff.TotalSeconds < 45)
            return CurrentLanguage switch { AppLanguage.En => "just now", AppLanguage.De => "gerade eben", _ => "только что" };
        if (diff.TotalMinutes < 2)
            return CurrentLanguage switch { AppLanguage.En => "1 min ago", AppLanguage.De => "vor 1 Min.", _ => "1 мин назад" };
        if (diff.TotalMinutes < 60)
            return CurrentLanguage switch { AppLanguage.En => $"{(int)diff.TotalMinutes} min ago", AppLanguage.De => $"vor {(int)diff.TotalMinutes} Min.", _ => $"{(int)diff.TotalMinutes} мин назад" };
        if (diff.TotalHours < 24 && local.Date == DateTime.Today)
            return CurrentLanguage switch { AppLanguage.En => $"today {local:HH:mm}", AppLanguage.De => $"heute {local:HH:mm}", _ => $"сегодня в {local:HH:mm}" };
        if (diff.TotalDays < 2 && local.Date == DateTime.Today.AddDays(-1))
            return CurrentLanguage switch { AppLanguage.En => $"yesterday {local:HH:mm}", AppLanguage.De => $"gestern {local:HH:mm}", _ => $"вчера в {local:HH:mm}" };
        return local.ToString("dd.MM.yyyy");
    }

    private static string Pick((string Ru, string En, string De) pair, AppLanguage lang) => lang switch
    {
        AppLanguage.En => pair.En,
        AppLanguage.De => pair.De,
        _ => pair.Ru
    };
}
